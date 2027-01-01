using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Storage;

namespace Naqel.Sftp;

/// <summary>
/// A folder on an SSH server as a storage, through SFTP: listed, read in resumable byte ranges, written in parallel
/// parts into a partial file renamed when it's whole, and deleted and moved on the server.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>One connection serves every request, as SFTP lets requests share it; it opens on the first, checking the
/// server's host key against <see cref="SftpOptions.HostKeyFingerprint"/>, opens again after it broke, and closes after
/// <see cref="SftpOptions.IdleTimeout"/> with nothing to do.</item>
/// <item>Paths keep their case, as the server does; an item's <see cref="StorageItem.Version"/> is its length and the
/// time it last changed. Links are followed.</item>
/// <item>A file being written has a name of its own until it's whole (<see cref="StorageFileNames"/>), and isn't listed.</item>
/// <item><see cref="WriteMode.Fail"/> and <see cref="WriteMode.KeepBoth"/> look before they write and again before the
/// partial file takes the file's name, so a file made meanwhile fails the write or makes it take the next free name.</item>
/// </list>
/// </remarks>
public sealed class SftpStorage : IStorage, IStorageDelete, IStorageMove, IStorageFolders, IStorageRandomAccess, IStorageDetails, IDisposable
{
    private readonly Func<SftpOptions, Action<string>, CancellationToken, Task<ISftpConnection>> _connect;
    private readonly SemaphoreSlim _connecting = new(1, 1);
    private readonly object _lock = new();
    private readonly string _folder;
    private ISftpConnection? _connection;
    private Timer? _idle;
    private int _leases;
    private long _lastUsed;
    private bool _disposed;
    private volatile string? _hostKeyFingerprint;

    /// <summary>
    /// The folder <see cref="SftpOptions.Folder"/> on the server <paramref name="options"/> name as a storage. Nothing
    /// connects until it's asked something.
    /// </summary>
    /// <exception cref="ArgumentException">The port isn't one, or neither a password nor a private key is given</exception>
    public SftpStorage(SftpOptions options)
        : this(options, SshNetConnection.ConnectAsync)
    {
    }

    internal SftpStorage(SftpOptions options, Func<SftpOptions, Action<string>, CancellationToken, Task<ISftpConnection>> connect)
    {
        Options = options ?? throw new ArgumentNullException(nameof(options));
        _connect = connect ?? throw new ArgumentNullException(nameof(connect));
        if (options.Port is < 1 or > 65535)
        {
            throw new ArgumentException($"{options.Port} isn't a port", nameof(options));
        }
        if (string.IsNullOrEmpty(options.Password) && string.IsNullOrEmpty(options.PrivateKey))
        {
            throw new ArgumentException("Give a password or a private key to sign in with", nameof(options));
        }
        var folder = options.Folder.Trim();
        _folder = folder.Length > 1 ? folder.TrimEnd('/') : folder;
        if (_folder.Length == 0 && folder.Length > 0)
        {
            _folder = "/";
        }
    }

    /// <summary>
    /// Where the folder is, and how to sign in.
    /// </summary>
    public SftpOptions Options { get; }

    /// <summary>
    /// The SHA-256 fingerprint of the host key the server had when it was last connected to, such as
    /// <c>SHA256:uNiVztksCsDhcc0u9e8BujQXVUpKZIDTMczCvj3tD2s</c>, or <c>null</c> before that: to keep it as
    /// <see cref="SftpOptions.HostKeyFingerprint"/> where none was given.
    /// </summary>
    public string? HostKeyFingerprint => _hostKeyFingerprint;

    /// <summary>
    /// Asks a server for its host key without signing in, so its fingerprint can be confirmed before a password goes there,
    /// and given as <see cref="SftpOptions.HostKeyFingerprint"/>.
    /// </summary>
    /// <returns>The fingerprint, such as <c>SHA256:uNiVztk…</c></returns>
    /// <exception cref="TransferException">The server can't be reached, or isn't an SSH server</exception>
    public static Task<string> ReadHostKeyAsync(SftpOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        return SshNetConnection.ReadHostKeyAsync(options, cancellationToken);
    }

    /// <inheritdoc />
    public StorageCapabilities Capabilities { get; } = new() { KeepsModified = true };

    /// <summary>
    /// Connects, unless it is already: checks the server's host key and signs in.
    /// </summary>
    /// <exception cref="TransferException">The server couldn't be reached, its host key isn't the one expected, or it
    /// refused to let the user in</exception>
    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken)
    {
        var full = FullPath(path);
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
        var entry = await lease.Connection.GetAsync(full, cancellationToken).ConfigureAwait(false);
        return entry == null ? null : ItemOf(path, entry);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The folder on the server, and the room on the disk it's on, or would be on once it's made, where the server can
    /// say, as OpenSSH's <c>statvfs</c> does.
    /// </remarks>
    public async Task<StorageDetails> GetDetailsAsync(CancellationToken cancellationToken)
    {
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
        // The folder, or the nearest folder above it that's there
        var folder = FullPath("");
        while (folder is not ("." or "/") && await lease.Connection.GetAsync(folder, cancellationToken).ConfigureAwait(false) is not { IsFolder: true })
        {
            // Up to the root, or the user's home folder for a folder within it
            folder = Parent(folder) is { Length: > 0 } parent ? parent : folder.StartsWith('/') ? "/" : ".";
        }
        var space = await lease.Connection.GetSpaceAsync(folder, cancellationToken).ConfigureAwait(false);
        return new StorageDetails
        {
            // One that isn't from the root is in the user's home folder
            Path = _folder.Length == 0 || _folder == "." ? "~" : _folder.StartsWith('/') ? _folder : "~/" + _folder,
            Backend = $"{Options.Host}:{Options.Port.ToString(CultureInfo.InvariantCulture)}",
            BackendType = "SFTP",
            Available = space?.Available,
            Total = space?.Total
        };
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var full = FullPath(folder);
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
        if (await lease.Connection.GetAsync(full, cancellationToken).ConfigureAwait(false) is not { IsFolder: true })
        {
            throw new TransferException($"There's no folder '{folder}' in {Describe()}", TransferErrorKind.NotFound, side: TransferSide.Source);
        }

        // Depth first, in name order, as a folder storage lists: a folder comes right before what's in it
        var pending = new Stack<StorageItem>();
        await PushChildrenAsync(lease.Connection, pending, folder, cancellationToken).ConfigureAwait(false);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = pending.Pop();
            yield return item;
            if (item.IsFolder && recursive)
            {
                await PushChildrenAsync(lease.Connection, pending, item.Path, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task PushChildrenAsync(ISftpConnection connection, Stack<StorageItem> pending, string folder, CancellationToken cancellationToken)
    {
        var entries = await connection.ListAsync(FullPath(folder), cancellationToken).ConfigureAwait(false);
        var children = entries
            .Where(entry => entry.IsFolder || !StorageFileNames.IsPartial(entry.Name))
            .Where(entry => RelativePath.IsValid(entry.Name) && entry.Name.IndexOf('/') < 0)
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .Select(entry => ItemOf(RelativePath.Combine(folder, entry.Name), entry))
            .ToList();
        for (var i = children.Count - 1; i >= 0; i--)
        {
            pending.Push(children[i]);
        }
    }

    /// <inheritdoc />
    public ITransferSource OpenRead(StorageItem file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return new SftpSource(this, SafePath(file.Path), file.Name);
    }

    /// <inheritdoc />
    public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info)
    {
        var safe = SafePath(path);
        if (safe.Length == 0)
        {
            throw new ArgumentException("A file needs a path", nameof(path));
        }
        return new SftpTarget(this, safe, mode);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Its reads and writes run at once, over the storage's connection. SFTP can't have the server put a file on its disk, so
    /// <see cref="IStorageFile.FlushAsync"/> only fails where the connection broke since something was written, as the
    /// server may have lost it.
    /// </remarks>
    public async Task<IStorageFile> OpenAsync(string path, bool write, CancellationToken cancellationToken)
    {
        var file = new SftpStorageFile(this, SafePath(path), write);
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
        if (await FindOwnAsync(lease.Connection, full, cancellationToken).ConfigureAwait(false) is { } own)
        {
            await DeleteAsync(lease.Connection, full, own, cancellationToken).ConfigureAwait(false);
        }
    }

    // What's at a path itself, a link rather than what it leads to, which only the list of the folder it's in says
    internal static async Task<SftpOwnEntry?> FindOwnAsync(ISftpConnection connection, string full, CancellationToken cancellationToken)
    {
        var parent = Parent(full) is { Length: > 0 } folder ? folder : full.StartsWith('/') ? "/" : ".";
        try
        {
            var entries = await connection.ListOwnAsync(parent, cancellationToken).ConfigureAwait(false);
            return entries.FirstOrDefault(entry => entry.Name == NameOf(full));
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.NotFound)
        {
            return null;
        }
    }

    // A file, a link, or a folder and everything in it, as SFTP deletes only empty folders, but never what's behind a link
    private static async Task DeleteAsync(ISftpConnection connection, string full, SftpOwnEntry own, CancellationToken cancellationToken)
    {
        if (own.IsFolder)
        {
            foreach (var entry in await connection.ListOwnAsync(full, cancellationToken).ConfigureAwait(false))
            {
                await DeleteAsync(connection, full + "/" + entry.Name, entry, cancellationToken).ConfigureAwait(false);
            }
        }
        await own.DeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<StorageItem> MoveAsync(StorageItem item, string path, CancellationToken cancellationToken) => MoveAsync(this, item, path, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// The server renames only on one disk, and says no more than that it failed where it doesn't, so what's still where it
    /// was then is taken for that.
    /// </remarks>
    public async Task<StorageItem?> TryMoveFromAsync(IStorage from, StorageItem item, string path, CancellationToken cancellationToken)
    {
        if (from is not SftpStorage other || !SharesServerWith(other))
        {
            return null;
        }
        try
        {
            return await MoveAsync(other, item, path, cancellationToken).ConfigureAwait(false);
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.Protocol)
        {
            if (await other.GetAsync(item.Path, cancellationToken).ConfigureAwait(false) != null)
            {
                return null;
            }
            throw;
        }
    }

    // Whether another is of the same server, signed in to as the same user
    private bool SharesServerWith(SftpStorage other) =>
        string.Equals(Options.Host, other.Options.Host, StringComparison.OrdinalIgnoreCase) && Options.Port == other.Options.Port && Options.User == other.Options.User;

    private async Task<StorageItem> MoveAsync(SftpStorage from, StorageItem item, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var to = SafePath(path);
        if (item.Path.Length == 0 || to.Length == 0)
        {
            throw new TransferException("The storage's own folder can't be moved", TransferErrorKind.Unsupported, side: TransferSide.Target);
        }
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
        // After the connection, as a transfer does, so neither waits for what the other has
        using var held = await PathLock.AcquireAsync(Describe(), to, cancellationToken).ConfigureAwait(false);
        // Never over what's there, as a folder storage doesn't either
        if (await lease.Connection.GetAsync(FullPath(to), cancellationToken).ConfigureAwait(false) != null)
        {
            throw new TransferException($"There's something at '{to}' already", TransferErrorKind.AlreadyExists, side: TransferSide.Target);
        }
        await MakeFoldersAsync(lease.Connection, Parent(to), cancellationToken).ConfigureAwait(false);
        await lease.Connection.MoveAsync(from.FullPath(item.Path), FullPath(to), cancellationToken).ConfigureAwait(false);
        if (await lease.Connection.GetAsync(FullPath(to), cancellationToken).ConfigureAwait(false) is { } moved)
        {
            return ItemOf(to, moved);
        }
        // A link that says where it leads from its own folder may lead nowhere from another, and is there all the same
        return await FindOwnAsync(lease.Connection, FullPath(to), cancellationToken).ConfigureAwait(false) != null
            ? item with { Path = to, Name = NameOf(to) }
            : throw new TransferException($"The server reported moving '{item.Path}' to '{to}', but it wasn't found", TransferErrorKind.Protocol, side: TransferSide.Target);
    }

    /// <inheritdoc />
    public async Task<StorageItem> CreateFolderAsync(string path, CancellationToken cancellationToken)
    {
        var folder = SafePath(path);
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
        if (folder.Length == 0 || await lease.Connection.GetAsync(FullPath(folder), cancellationToken).ConfigureAwait(false) != null)
        {
            throw new TransferException($"There's something at '{folder}' already", TransferErrorKind.AlreadyExists, side: TransferSide.Target);
        }
        await MakeFoldersAsync(lease.Connection, folder, cancellationToken).ConfigureAwait(false);
        return ItemOf(folder, await lease.Connection.GetAsync(FullPath(folder), cancellationToken).ConfigureAwait(false)
            ?? throw new TransferException($"The server reported creating '{folder}', but it wasn't found", TransferErrorKind.Protocol, side: TransferSide.Target));
    }

    /// <inheritdoc />
    public async Task<bool> DeleteEmptyFolderAsync(string path, CancellationToken cancellationToken)
    {
        var folder = SafePath(path);
        if (folder.Length == 0)
        {
            return false;
        }
        using var lease = await LeaseAsync(cancellationToken).ConfigureAwait(false);
        var full = FullPath(folder);
        switch (await lease.Connection.GetAsync(full, cancellationToken).ConfigureAwait(false))
        {
            case null:
                return true;
            case { IsFolder: false }:
                return false;
        }
        // A link to a folder isn't one, however empty the folder it leads to
        if (await FindOwnAsync(lease.Connection, full, cancellationToken).ConfigureAwait(false) is { IsFolder: false })
        {
            return false;
        }
        if ((await lease.Connection.ListAsync(full, cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return false;
        }
        // The server deletes only an empty one, should something have come into it just now
        await lease.Connection.DeleteFolderAsync(full, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Closes the connection; the storage can't be used after.
    /// </summary>
    public void Dispose()
    {
        ISftpConnection? connection;
        lock (_lock)
        {
            _disposed = true;
            connection = _connection;
            _connection = null;
            _idle?.Dispose();
            _idle = null;
        }
        connection?.Dispose();
    }

    // The folders on the way to a file, the storage's own too, made from the first missing one
    internal async Task MakeFoldersAsync(ISftpConnection connection, string folder, CancellationToken cancellationToken)
    {
        var full = FullPath(folder);
        if (await connection.GetAsync(full, cancellationToken).ConfigureAwait(false) is { IsFolder: true })
        {
            return;
        }
        string? path = full.StartsWith('/') ? "" : null;
        foreach (var segment in full.Split(['/'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }
            path = path == null ? segment : path + "/" + segment;
            switch (await connection.GetAsync(path, cancellationToken).ConfigureAwait(false))
            {
                case null:
                    try
                    {
                        await connection.CreateFolderAsync(path, cancellationToken).ConfigureAwait(false);
                    }
                    catch (TransferException ex) when (ex.Kind is TransferErrorKind.Protocol or TransferErrorKind.AlreadyExists)
                    {
                        // Another transfer may have made it meanwhile, for which SFTP has no error of its own
                        if (await connection.GetAsync(path, cancellationToken).ConfigureAwait(false) is not { IsFolder: true })
                        {
                            throw;
                        }
                    }
                    break;
                case { IsFolder: false }:
                    throw new TransferException($"There's a file '{path}' where a folder should be", TransferErrorKind.AlreadyExists, side: TransferSide.Target);
            }
        }
    }

    // The connection, opened when it isn't, for one request or a stream; the connection closes once none holds it for
    // the idle timeout
    internal async Task<Lease> LeaseAsync(CancellationToken cancellationToken)
    {
        await _connecting.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ISftpConnection? broken = null;
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_connection is { IsConnected: false })
                {
                    broken = _connection;
                    _connection = null;
                }
            }
            broken?.Dispose();
            if (_connection == null)
            {
                var connection = await _connect(Options, fingerprint => _hostKeyFingerprint = fingerprint, cancellationToken).ConfigureAwait(false);
                lock (_lock)
                {
                    if (_disposed)
                    {
                        connection.Dispose();
                        throw new ObjectDisposedException(nameof(SftpStorage));
                    }
                    _connection = connection;
                    var period = TimeSpan.FromTicks(Math.Max(TimeSpan.TicksPerSecond, Options.IdleTimeout.Ticks / 2));
                    _idle ??= new Timer(_ => CloseIfIdle(), null, period, period);
                }
            }
            lock (_lock)
            {
                _leases++;
                return new Lease(this, _connection!);
            }
        }
        finally
        {
            _connecting.Release();
        }
    }

    private void Release()
    {
        lock (_lock)
        {
            _leases--;
            _lastUsed = Stopwatch.GetTimestamp();
        }
    }

    private void CloseIfIdle()
    {
        if (!_connecting.Wait(0))
        {
            return;
        }
        ISftpConnection? idle = null;
        try
        {
            lock (_lock)
            {
                var since = TimeSpan.FromSeconds((Stopwatch.GetTimestamp() - _lastUsed) / (double)Stopwatch.Frequency);
                if (_leases == 0 && _connection != null && since >= Options.IdleTimeout)
                {
                    idle = _connection;
                    _connection = null;
                    _idle?.Dispose();
                    _idle = null;
                }
            }
            idle?.Dispose();
        }
        finally
        {
            _connecting.Release();
        }
    }

    /// <summary>
    /// The path on the server of <paramref name="path"/> in the storage.
    /// </summary>
    internal string FullPath(string path)
    {
        var segments = RelativePath.Split(path);
        if (_folder.Length == 0)
        {
            return segments.Count == 0 ? "." : path;
        }
        if (_folder == "/")
        {
            return "/" + path;
        }
        return segments.Count == 0 ? _folder : _folder + "/" + path;
    }

    internal string Describe() => $"sftp://{Options.User}@{Options.Host}:{Options.Port.ToString(CultureInfo.InvariantCulture)}/{_folder.TrimStart('/')}";

    internal static string VersionOf(SftpEntry entry) =>
        FormattableString.Invariant($"{entry.Size}:{entry.Modified.UtcTicks}");

    internal static string Parent(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? "" : path.Substring(0, slash);
    }

    internal static string NameOf(string path) => path.Substring(path.LastIndexOf('/') + 1);

    private static StorageItem ItemOf(string path, SftpEntry entry) => new(path, path.Length == 0 ? "" : NameOf(path), entry.IsFolder)
    {
        Size = entry.IsFolder ? null : entry.Size,
        Modified = entry.Modified,
        Version = entry.IsFolder ? null : VersionOf(entry)
    };

    // Checked as a relative path; a name the server can't keep is its to refuse
    private static string SafePath(string path) => string.Join("/", RelativePath.Split(path));

    /// <summary>
    /// The connection held for a request or a stream, given back when disposed.
    /// </summary>
    internal sealed class Lease(SftpStorage storage, ISftpConnection connection) : IDisposable
    {
        private int _released;

        public ISftpConnection Connection { get; } = connection;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                storage.Release();
            }
        }
    }
}
