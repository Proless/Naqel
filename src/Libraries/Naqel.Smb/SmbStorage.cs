using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Files;
using Naqel.Storage;

namespace Naqel.Smb;

/// <summary>
/// A folder in a share on an SMB server, such as a NAS or a Windows computer, as a storage, without mounting it: listed,
/// read in resumable byte ranges, written in parallel parts into a partial file renamed when it's whole, and deleted and
/// moved on the server, which also copies a file from any of its shares. It speaks SMB 2 and 3, never the insecure SMB 1.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Each request, and each part being read or written, has a connection to itself, as requests can't share one:
/// one that's open and free, or else a new one; the files opened to be read and written anywhere (<see cref="OpenAsync"/>)
/// share a few, however many they are. A connection closes after <see cref="SmbOptions.IdleTimeout"/> with
/// nothing to do, and one that broke isn't used again.</item>
/// <item>With SMB 3.1.1 every request is signed, so nobody in between can change it; with an older version, only where
/// the server asks for it. Content is encrypted where the server or the share asks for it. Which it is can't be told, so
/// over a network that isn't trusted, use a VPN or SFTP.</item>
/// <item>Paths match whatever their case, and items have the case they have on the server. Characters a server refuses in
/// names, such as <c>:</c> and <c>?</c>, become <c>_</c>.</item>
/// <item>An item's <see cref="StorageItem.Version"/> is its length and the time it last changed.</item>
/// <item>A file being written has a name of its own until it's whole (<see cref="StorageFileNames"/>), and isn't listed.</item>
/// <item><see cref="WriteMode.Fail"/> and <see cref="WriteMode.KeepBoth"/> look before they write, and the partial file
/// takes the file's name only where there's none, so a file made meanwhile fails the write or makes it take the next free
/// name.</item>
/// </list>
/// </remarks>
public sealed class SmbStorage : IStorage, IStorageDelete, IStorageMove, IStorageFolders, IStorageRandomAccess, IStorageDetails, IDisposable
{
    // Refused in names; a backslash would even be a folder
    private static readonly char[] Refused = ['\\', ':', '*', '?', '"', '<', '>', '|'];

    private readonly Func<SmbOptions, CancellationToken, Task<ISmbConnection>> _connect;
    private readonly object _lock = new();
    private readonly List<(ISmbConnection Connection, long Since)> _free = [];
    private readonly string _folder;
    private readonly SmbFileConnections _files;
    private Timer? _idle;
    private bool _disposed;
    private bool? _canFlush;

    /// <summary>
    /// The folder <see cref="SmbOptions.Folder"/> of the share <paramref name="options"/> name as a storage. Nothing
    /// connects until it's asked something.
    /// </summary>
    /// <exception cref="ArgumentException">The port isn't one, or the folder isn't one in the share</exception>
    public SmbStorage(SmbOptions options)
        : this(options, SmbLibraryConnection.ConnectAsync)
    {
    }

    internal SmbStorage(SmbOptions options, Func<SmbOptions, CancellationToken, Task<ISmbConnection>> connect)
    {
        Options = options ?? throw new ArgumentNullException(nameof(options));
        _connect = connect ?? throw new ArgumentNullException(nameof(connect));
        if (options.Port is < 1 or > 65535)
        {
            throw new ArgumentException($"{options.Port} isn't a port", nameof(options));
        }
        _folder = options.FolderPath();
        _files = new SmbFileConnections(this);
    }

    /// <summary>
    /// Where the folder is, and who signs in.
    /// </summary>
    public SmbOptions Options { get; }

    /// <inheritdoc />
    public StorageCapabilities Capabilities { get; } = new() { IgnoresCase = true, KeepsModified = true };

    /// <summary>
    /// Connects, unless a connection is open already: signs in and opens the share.
    /// </summary>
    /// <exception cref="TransferException">The server couldn't be reached or doesn't speak SMB 2 or 3, refused to let the
    /// user in, or has no such share</exception>
    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken)
    {
        var segments = RelativePath.Split(path);
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
        // Folder by folder, for the case each has
        var found = "";
        var entry = await lease.Connection.GetAsync(FullPath(""), cancellationToken).ConfigureAwait(false);
        foreach (var segment in segments)
        {
            if (entry is not { IsFolder: true })
            {
                return null;
            }
            entry = await lease.Connection.GetAsync(FullPath(RelativePath.Combine(found, segment)), cancellationToken).ConfigureAwait(false);
            if (entry == null || !IsName(entry.Name))
            {
                return null;
            }
            found = RelativePath.Combine(found, entry.Name);
        }
        return entry == null ? null : ItemOf(found, entry);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The share and the folder in it, and the room for the user on the disk it's on, or would be on once it's made.
    /// </remarks>
    public async Task<StorageDetails> GetDetailsAsync(CancellationToken cancellationToken)
    {
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
        // The folder, or the nearest folder above it that's there
        var folder = _folder;
        while (folder.Length > 0 && await lease.Connection.GetAsync(folder, cancellationToken).ConfigureAwait(false) is not { IsFolder: true })
        {
            folder = Parent(folder);
        }
        var space = await lease.Connection.GetSpaceAsync(folder, cancellationToken).ConfigureAwait(false);
        return new StorageDetails
        {
            Path = "/" + _folder,
            Backend = Server(),
            BackendType = "SMB",
            Available = space?.Available,
            Total = space?.Total
        };
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (await GetAsync(folder, cancellationToken).ConfigureAwait(false) is not { IsFolder: true } top)
        {
            throw new TransferException($"There's no folder '{folder}' in {Describe()}", TransferErrorKind.NotFound, side: TransferSide.Source);
        }

        // Depth first, in name order, as a folder storage lists: a folder comes right before what's in it. No connection
        // is held while an item is handled
        var pending = new Stack<StorageItem>();
        await PushChildrenAsync(pending, top.Path, cancellationToken).ConfigureAwait(false);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = pending.Pop();
            yield return item;
            if (item.IsFolder && recursive)
            {
                await PushChildrenAsync(pending, item.Path, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task PushChildrenAsync(Stack<StorageItem> pending, string folder, CancellationToken cancellationToken)
    {
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
        var entries = await lease.Connection.ListAsync(FullPath(folder), cancellationToken).ConfigureAwait(false);
        var children = entries
            .Where(entry => entry.IsFolder || !StorageFileNames.IsPartial(entry.Name))
            .Where(entry => IsName(entry.Name))
            .OrderByDescending(entry => entry.Name, StringComparer.Ordinal);
        // Last to first, so the first comes out first
        foreach (var entry in children)
        {
            pending.Push(ItemOf(RelativePath.Combine(folder, entry.Name), entry));
        }
    }

    /// <inheritdoc />
    public ITransferSource OpenRead(StorageItem file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return new SmbSource(this, file.Path, file.Name);
    }

    /// <inheritdoc />
    public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info)
    {
        var safe = SafePath(path);
        if (safe.Length == 0)
        {
            throw new ArgumentException("A file needs a path", nameof(path));
        }
        return new SmbTarget(this, safe, mode);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Its reads and writes run at once over up to six connections, which all files opened this way share. After a connection
    /// broke, the next request makes a new one, and <see cref="IStorageFile.FlushAsync"/> fails where the server may have lost
    /// what it took over the one before.
    /// </remarks>
    public async Task<IStorageFile> OpenAsync(string path, bool write, CancellationToken cancellationToken)
    {
        // As it is there, or else under a name a server takes, as it was made
        var found = await GetAsync(path, cancellationToken).ConfigureAwait(false) != null ? path : SafePath(path);
        if (write)
        {
            using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
            await LearnToFlushAsync(lease.Connection, found, cancellationToken).ConfigureAwait(false);
        }
        var file = new SmbStorageFile(this, _files, found, write);
        await file.OpenAsync(cancellationToken).ConfigureAwait(false);
        return file;
    }

    /// <inheritdoc />
    public async Task DeleteAsync(StorageItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Path.Length == 0)
        {
            throw new TransferException("The storage's own folder can't be deleted", TransferErrorKind.Unsupported, side: TransferSide.Target);
        }
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
        var full = FullPath(item.Path);
        // One that's gone already is deleted too
        if (await lease.Connection.GetAsync(full, cancellationToken).ConfigureAwait(false) is { } entry)
        {
            await DeleteAsync(lease.Connection, full, entry, cancellationToken).ConfigureAwait(false);
        }
    }

    // With everything in it, as SMB deletes only empty folders, but never what's behind a link
    private static async Task DeleteAsync(ISmbConnection connection, string full, SmbEntry entry, CancellationToken cancellationToken)
    {
        if (entry is { IsFolder: true, IsLink: false })
        {
            foreach (var child in await connection.ListAsync(full, cancellationToken).ConfigureAwait(false))
            {
                if (IsName(child.Name))
                {
                    await DeleteAsync(connection, full + "/" + child.Name, child, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        await connection.DeleteAsync(full, entry, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<StorageItem> MoveAsync(StorageItem item, string path, CancellationToken cancellationToken) => MoveAsync(this, item, path, cancellationToken);

    /// <inheritdoc />
    /// <remarks>A server renames only within a share.</remarks>
    public async Task<StorageItem?> TryMoveFromAsync(IStorage from, StorageItem item, string path, CancellationToken cancellationToken)
    {
        if (from is not SmbStorage other || !SharesServerWith(other) || !string.Equals(Options.Share, other.Options.Share, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        try
        {
            return await MoveAsync(other, item, path, cancellationToken).ConfigureAwait(false);
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.Unsupported && item.Path.Length > 0 && path.Length > 0)
        {
            // Such as a disk mounted in a folder of the share
            return null;
        }
    }

    private async Task<StorageItem> MoveAsync(SmbStorage from, StorageItem item, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var to = SafePath(path);
        if (item.Path.Length == 0 || to.Length == 0)
        {
            throw new TransferException("The storage's own folder can't be moved", TransferErrorKind.Unsupported, side: TransferSide.Target);
        }
        using (var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false))
        // After the connection, as a transfer does, so neither waits for what the other has
        using (await PathLock.AcquireAsync(Describe(), to, cancellationToken).ConfigureAwait(false))
        {
            if (await lease.Connection.GetAsync(FullPath(to), cancellationToken).ConfigureAwait(false) != null)
            {
                throw AlreadyExists(to);
            }
            await MakeFoldersAsync(lease.Connection, Parent(to), cancellationToken).ConfigureAwait(false);
            // Never over what's there, also when it came just now
            await lease.Connection.RenameAsync(from.FullPath(item.Path), FullPath(to), replace: false, cancellationToken).ConfigureAwait(false);
        }
        return await GetAsync(to, cancellationToken).ConfigureAwait(false)
            ?? throw new TransferException($"The server reported moving '{item.Path}' to '{to}', but it wasn't found", TransferErrorKind.Protocol, side: TransferSide.Target);
    }

    /// <inheritdoc />
    public async Task<StorageItem> CreateFolderAsync(string path, CancellationToken cancellationToken)
    {
        var folder = SafePath(path);
        using (var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false))
        {
            if (folder.Length == 0 || await lease.Connection.GetAsync(FullPath(folder), cancellationToken).ConfigureAwait(false) != null)
            {
                throw AlreadyExists(folder);
            }
            await MakeFoldersAsync(lease.Connection, folder, cancellationToken).ConfigureAwait(false);
        }
        return await GetAsync(folder, cancellationToken).ConfigureAwait(false)
            ?? throw new TransferException($"The server reported creating '{folder}', but it wasn't found", TransferErrorKind.Protocol, side: TransferSide.Target);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteEmptyFolderAsync(string path, CancellationToken cancellationToken)
    {
        if (RelativePath.Split(path).Count == 0)
        {
            return false;
        }
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
        var full = FullPath(path);
        var entry = await lease.Connection.GetAsync(full, cancellationToken).ConfigureAwait(false);
        if (entry == null)
        {
            // As it was made, under a name every system takes
            full = FullPath(SafePath(path));
            entry = await lease.Connection.GetAsync(full, cancellationToken).ConfigureAwait(false);
        }
        if (entry is not { IsFolder: true, IsLink: false })
        {
            return entry == null;
        }
        if ((await lease.Connection.ListAsync(full, cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return false;
        }
        // The server deletes only an empty one, should something have come into it just now
        await lease.Connection.DeleteAsync(full, entry, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Closes the connections with nothing to do, and the others once they're done; the storage can't be used after.
    /// </summary>
    public void Dispose()
    {
        List<(ISmbConnection Connection, long Since)> free;
        lock (_lock)
        {
            _disposed = true;
            free = [.. _free];
            _free.Clear();
            _idle?.Dispose();
            _idle = null;
        }
        free.ForEach(each => each.Connection.Dispose());
    }

    // Asked once, with a file that has nothing to lose, as later a refusal means that something may be lost
    internal async Task LearnToFlushAsync(ISmbConnection connection, string path, CancellationToken cancellationToken)
    {
        if (CanFlush != null)
        {
            return;
        }
        var file = await connection.OpenAsync(FullPath(path), SmbOpenMode.Write, cancellationToken).ConfigureAwait(false);
        try
        {
            CanFlush = await file.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await file.CloseAsync().ConfigureAwait(false);
        }
    }

    // The folders on the way to a file, the storage's own too, from the first missing one
    internal async Task MakeFoldersAsync(ISmbConnection connection, string folder, CancellationToken cancellationToken)
    {
        var full = FullPath(folder);
        if (await connection.GetAsync(full, cancellationToken).ConfigureAwait(false) is { IsFolder: true })
        {
            return;
        }
        var path = "";
        foreach (var segment in RelativePath.Split(full))
        {
            path = RelativePath.Combine(path, segment);
            switch (await connection.GetAsync(path, cancellationToken).ConfigureAwait(false))
            {
                case null:
                    await connection.CreateFolderAsync(path, cancellationToken).ConfigureAwait(false);
                    break;
                case { IsFolder: false }:
                    throw new TransferException($"There's a file '{path}' where a folder should be", TransferErrorKind.AlreadyExists, side: TransferSide.Target);
            }
        }
    }

    // A connection for one request after another, or a part: the one used last, or a new one
    internal async Task<Lease> LeaseAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            ISmbConnection? free = null;
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_free.Count > 0)
                {
                    free = _free[_free.Count - 1].Connection;
                    _free.RemoveAt(_free.Count - 1);
                }
            }
            if (free == null)
            {
                return new Lease(this, await _connect(Options, cancellationToken).ConfigureAwait(false));
            }
            if (free.IsConnected)
            {
                return new Lease(this, free);
            }
            free.Dispose();
        }
    }

    private void Release(ISmbConnection connection)
    {
        lock (_lock)
        {
            if (!_disposed && connection.IsConnected)
            {
                _free.Add((connection, Stopwatch.GetTimestamp()));
                var period = TimeSpan.FromTicks(Math.Max(TimeSpan.TicksPerSecond / 10, Options.IdleTimeout.Ticks / 2));
                _idle ??= new Timer(_ => CloseIdle(), null, period, period);
                return;
            }
        }
        connection.Dispose();
    }

    private void CloseIdle()
    {
        List<(ISmbConnection Connection, long Since)> idle;
        lock (_lock)
        {
            var now = Stopwatch.GetTimestamp();
            idle = _free.FindAll(each => (now - each.Since) / (double)Stopwatch.Frequency >= Options.IdleTimeout.TotalSeconds);
            _free.RemoveAll(idle.Contains);
            if (_free.Count == 0)
            {
                _idle?.Dispose();
                _idle = null;
            }
        }
        idle.ForEach(each => each.Connection.Dispose());
    }

    /// <summary>
    /// How often a file is flushed while it's written.
    /// </summary>
    internal TimeSpan FlushInterval { get; init; } = DurableWrites.DefaultInterval;

    /// <summary>
    /// Whether the server puts files on its disk when asked to, once it was asked.
    /// </summary>
    internal bool? CanFlush
    {
        get
        {
            lock (_lock)
            {
                return _canFlush;
            }
        }
        set
        {
            lock (_lock)
            {
                _canFlush = value;
            }
        }
    }

    /// <summary>
    /// The path in the share of <paramref name="path"/> in the storage.
    /// </summary>
    internal string FullPath(string path)
    {
        // Checked as a relative path before anything is replaced
        RelativePath.Split(path);
        return RelativePath.Combine(_folder, new string([.. path.Select(c => Refused.Contains(c) ? '_' : c)]));
    }

    /// <summary>
    /// Whether the server of another storage is this one's and signed in to as the same user, so it may copy between them.
    /// </summary>
    internal bool SharesServerWith(SmbStorage other) =>
        string.Equals(Options.Host, other.Options.Host, StringComparison.OrdinalIgnoreCase) && Options.Port == other.Options.Port &&
        string.Equals(Options.User, other.Options.User, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Options.Domain.Trim(), other.Options.Domain.Trim(), StringComparison.OrdinalIgnoreCase);

    internal string Describe() => $"smb:{Server()}/{_folder}";

    internal static string VersionOf(SmbEntry entry) =>
        FormattableString.Invariant($"{entry.Size}:{entry.Modified.UtcTicks}");

    internal static string Parent(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? "" : path.Substring(0, slash);
    }

    internal static string NameOf(string path) => path.Substring(path.LastIndexOf('/') + 1);

    internal static TransferException AlreadyExists(string path) =>
        new($"There's something at '{path}' already", TransferErrorKind.AlreadyExists, side: TransferSide.Target);

    private string Server() => Options.Port == 445
        ? $"//{Options.Host}/{Options.Share}"
        : $"//{Options.Host}:{Options.Port.ToString(CultureInfo.InvariantCulture)}/{Options.Share}";

    // What a server sends is a name only where it can't lead anywhere else
    private static bool IsName(string name) => name.Length > 0 && RelativePath.IsValid(name) && name.IndexOf('/') < 0 && name.IndexOf('\\') < 0;

    private static StorageItem ItemOf(string path, SmbEntry entry) => new(path, NameOf(path), entry.IsFolder)
    {
        Size = entry.IsFolder ? null : entry.Size,
        Modified = path.Length == 0 ? null : entry.Modified,
        Version = entry.IsFolder ? null : VersionOf(entry)
    };

    // What's written gets names every system takes, as in a folder storage
    private static string SafePath(string path) => string.Join("/", RelativePath.Split(path).Select(segment => FileNames.ToSafeName(segment) ?? "_"));

    /// <summary>
    /// A connection held for some requests or a part, given back when disposed.
    /// </summary>
    internal sealed class Lease(SmbStorage storage, ISmbConnection connection) : IDisposable
    {
        private int _released;

        public ISmbConnection Connection { get; } = connection;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                storage.Release(Connection);
            }
        }
    }
}
