using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using SMBLibrary;
using SMBLibrary.Client;
using FileAttributes = SMBLibrary.FileAttributes;

namespace Naqel.Smb;

/// <summary>
/// A connection to a share through SMBLibrary, its errors told as <see cref="TransferException"/>s.
/// </summary>
/// <remarks>
/// SMBLibrary's client blocks while the server answers, and mixes up requests made at once, which writes wrong content.
/// So each connection has a thread of its own that makes its requests one after another, and keeps none of the thread
/// pool's waiting. A request cancelled has a moment to end; otherwise the connection is given up, as its answer could
/// still come. SMBLibrary also waits out the whole time for an answer where the server hung up properly, as one does that
/// stops, so that's looked for here.
/// </remarks>
internal sealed class SmbLibraryConnection : ISmbConnection
{
    // Requests end within milliseconds, so waiting for one that's cancelled nearly always saves the connection
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);

    // How often a request that takes longer looks whether the server is still there
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(500);

    private const ShareAccess Shared = ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete;
    private const AccessMask ReadAttributes = (AccessMask)FileAccessMask.FILE_READ_ATTRIBUTES;

    private readonly BlockingCollection<Action> _requests = new();
    private readonly Client _client;
    private readonly TimeSpan _timeout;
    private SMB2FileStore? _share;
    private string _shareName = "";
    // The server's other shares that something was copied from
    private readonly Dictionary<string, SMB2FileStore> _others = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _connected;
    private volatile bool _broken;

    private SmbLibraryConnection(TimeSpan timeout)
    {
        _timeout = timeout;
        _client = new Client((int)Math.Min(timeout.TotalMilliseconds, int.MaxValue));
        new Thread(MakeRequests) { IsBackground = true, Name = "Naqel SMB" }.Start();
    }

    public bool IsConnected => !_broken && _client.IsConnected;

    /// <summary>
    /// Connects to the server <paramref name="options"/> name, signs in and opens the share.
    /// </summary>
    public static async Task<ISmbConnection> ConnectAsync(SmbOptions options, CancellationToken cancellationToken)
    {
        var address = await ReachAsync(options, cancellationToken).ConfigureAwait(false);
        var connection = new SmbLibraryConnection(options.Timeout);
        try
        {
            await connection.RunAsync($"{options.Host}:{options.Port}", () =>
            {
                connection.SignIn(options, address);
                return true;
            }, cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    // SMBLibrary connects for as long as the system tries, which is minutes, and doesn't say why it couldn't. So whether
    // the server is there is found out first, in the time given
    private static async Task<IPAddress> ReachAsync(SmbOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var where = $"{options.Host}:{options.Port}";
        TcpClient? probe = null;
        var reaching = ConnectProbeAsync();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            if (await Task.WhenAny(reaching, Task.Delay(options.Timeout, stop.Token)).ConfigureAwait(false) != reaching)
            {
                _ = reaching.ContinueWith(late => _ = late.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                cancellationToken.ThrowIfCancellationRequested();
                throw SmbErrors.Of(NTStatus.STATUS_IO_TIMEOUT, where);
            }
            return await reaching.ConfigureAwait(false);
        }
        catch (SocketException ex)
        {
            throw new TransferException($"Couldn't connect to {where}: {ex.Message}", TransferErrorKind.Network, isTransient: true, innerException: ex);
        }
        finally
        {
            stop.Cancel();
            probe?.Dispose();
        }

        async Task<IPAddress> ConnectProbeAsync()
        {
            var addresses = await Dns.GetHostAddressesAsync(options.Host, cancellationToken).ConfigureAwait(false);
            // The one SMBLibrary takes for a name
            var address = addresses.FirstOrDefault(each => each.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault()
                ?? throw new SocketException((int)SocketError.HostNotFound);
            probe = new TcpClient(address.AddressFamily);
            await probe.ConnectAsync(address, options.Port, cancellationToken).ConfigureAwait(false);
            return address;
        }
    }

    private void SignIn(SmbOptions options, IPAddress address)
    {
        var clock = Stopwatch.StartNew();
        if (!_client.Connect(options, address))
        {
            // It doesn't say why. A server that's starting may hang up as well as one that speaks only SMB 1, so trying again can help
            throw clock.Elapsed >= options.Timeout
                ? SmbErrors.Of(NTStatus.STATUS_IO_TIMEOUT, $"{options.Host}:{options.Port}")
                : new TransferException($"{options.Host}:{options.Port} didn't agree to speak SMB 2 or 3", TransferErrorKind.Protocol, isTransient: true);
        }
        _connected = true;
        Check(_client.Login(options.Domain.Trim(), options.User, options.Password), options.Host);
        _share = ConnectShare(options.Share, options.Host);
        _shareName = options.Share;
    }

    private SMB2FileStore ConnectShare(string name, string host)
    {
        var share = _client.TreeConnect(name, out var status);
        if (status == NTStatus.STATUS_BAD_NETWORK_NAME)
        {
            throw new TransferException($"There's no share '{name}' on {host}", TransferErrorKind.NotFound);
        }
        Check(status, $"//{host}/{name}");
        return (SMB2FileStore)share;
    }

    public Task<SmbEntry?> GetAsync(string path, CancellationToken cancellationToken) => RunAsync(path, () =>
    {
        if (path.Length == 0)
        {
            Close(Open("", ReadAttributes, CreateDisposition.FILE_OPEN, CreateOptions.FILE_DIRECTORY_FILE));
            return (SmbEntry?)new SmbEntry("", true, 0, default);
        }
        // Asked of its folder, which knows the name's case, and says everything at once
        var slash = path.LastIndexOf('/');
        return TryQuery(slash < 0 ? "" : path.Substring(0, slash), path.Substring(slash + 1), out var found) is var status && status == NTStatus.STATUS_SUCCESS
            ? found.FirstOrDefault()
            : SmbErrors.IsNotThere(status) ? null : throw Failure(status, path);
    }, cancellationToken);

    public Task<IReadOnlyList<SmbEntry>> ListAsync(string path, CancellationToken cancellationToken) => RunAsync(path, () =>
    {
        Check(TryQuery(path, "*", out var found), path);
        return (IReadOnlyList<SmbEntry>)found;
    }, cancellationToken);

    private NTStatus TryQuery(string folder, string pattern, out List<SmbEntry> found)
    {
        found = [];
        var status = TryOpen(folder, (AccessMask)DirectoryAccessMask.FILE_LIST_DIRECTORY | ReadAttributes, CreateDisposition.FILE_OPEN, CreateOptions.FILE_DIRECTORY_FILE, out var handle);
        if (status != NTStatus.STATUS_SUCCESS)
        {
            return status;
        }
        try
        {
            status = Share.QueryDirectory(out var entries, handle, pattern, FileInformationClass.FileDirectoryInformation);
            found.AddRange(entries.OfType<FileDirectoryInformation>().Where(entry => entry.FileName is not ("." or "..")).Select(EntryOf));
            return status == NTStatus.STATUS_NO_MORE_FILES ? NTStatus.STATUS_SUCCESS : status;
        }
        finally
        {
            Close(handle);
        }
    }

    public Task<ISmbFile> OpenAsync(string path, SmbOpenMode mode, CancellationToken cancellationToken) => RunAsync(path, () =>
    {
        var access = ReadAttributes;
        if (mode is SmbOpenMode.Read or SmbOpenMode.ReadWrite)
        {
            access |= (AccessMask)FileAccessMask.FILE_READ_DATA;
        }
        if (mode != SmbOpenMode.Read)
        {
            access |= (AccessMask)(FileAccessMask.FILE_WRITE_DATA | FileAccessMask.FILE_WRITE_ATTRIBUTES);
        }
        var handle = Open(path, access, mode == SmbOpenMode.Create ? CreateDisposition.FILE_CREATE : CreateDisposition.FILE_OPEN, CreateOptions.FILE_NON_DIRECTORY_FILE);
        if (mode == SmbOpenMode.Create)
        {
            // Parts are written far into the file before what's in front of them, which Windows would first fill with
            // zeros on the disk, for minutes in a big one. Where the server can't, it's only slower
            Share.DeviceIOControl(handle, (uint)IoControlCode.FSCTL_SET_SPARSE, [], out _, 0);
        }
        return (ISmbFile)new OpenFile(this, Share, path, handle);
    }, cancellationToken, file => file.CloseAsync());

    public Task<ISmbFile> OpenInShareAsync(string share, string path, CancellationToken cancellationToken) => RunAsync(path, () =>
    {
        var store = Share;
        if (!string.Equals(share, _shareName, StringComparison.OrdinalIgnoreCase) && !_others.TryGetValue(share, out store!))
        {
            _others[share] = store = ConnectShare(share, "the server");
        }
        Check(store.CreateFile(out var handle, out _, ServerPath(path), ReadAttributes | (AccessMask)FileAccessMask.FILE_READ_DATA, FileAttributes.Normal, Shared,
            CreateDisposition.FILE_OPEN, CreateOptions.FILE_NON_DIRECTORY_FILE, null), path);
        return (ISmbFile)new OpenFile(this, store, path, handle);
    }, cancellationToken, file => file.CloseAsync());

    public Task<(long Available, long Total)?> GetSpaceAsync(string path, CancellationToken cancellationToken) => RunAsync(path, () =>
    {
        var handle = Open(path, ReadAttributes, CreateDisposition.FILE_OPEN, CreateOptions.FILE_DIRECTORY_FILE);
        try
        {
            var status = Share.GetFileSystemInformation(out var information, handle, FileSystemInformationClass.FileFsFullSizeInformation);
            if (SmbErrors.EndsConnection(status))
            {
                throw Failure(status, path);
            }
            if (status != NTStatus.STATUS_SUCCESS || information is not FileFsFullSizeInformation size)
            {
                return null;
            }
            var unit = (long)size.SectorsPerAllocationUnit * size.BytesPerSector;
            return ((long Available, long Total)?)(size.CallerAvailableAllocationUnits * unit, size.TotalAllocationUnits * unit);
        }
        finally
        {
            Close(handle);
        }
    }, cancellationToken);

    public Task CreateFolderAsync(string path, CancellationToken cancellationToken) => RunAsync(path, () =>
    {
        Close(Open(path, ReadAttributes, CreateDisposition.FILE_OPEN_IF, CreateOptions.FILE_DIRECTORY_FILE));
        return true;
    }, cancellationToken);

    public Task DeleteAsync(string path, SmbEntry entry, CancellationToken cancellationToken) => RunAsync(path, () =>
    {
        // The link itself, never what it leads to
        var options = (entry.IsFolder ? CreateOptions.FILE_DIRECTORY_FILE : CreateOptions.FILE_NON_DIRECTORY_FILE) |
            (entry.IsLink ? CreateOptions.FILE_OPEN_REPARSE_POINT : 0);
        Change(path, options, new FileDispositionInformation { DeletePending = true }, path);
        return true;
    }, cancellationToken);

    public Task RenameAsync(string from, string to, bool replace, CancellationToken cancellationToken) => RunAsync(from, () =>
    {
        Change(from, 0, new FileRenameInformationType2 { ReplaceIfExists = replace, FileName = ServerPath(to) }, to);
        return true;
    }, cancellationToken);

    private void Change(string path, CreateOptions options, FileInformation information, string what)
    {
        var handle = Open(path, AccessMask.DELETE | ReadAttributes, CreateDisposition.FILE_OPEN, options);
        try
        {
            Check(Share.SetFileInformation(handle, information), what);
        }
        finally
        {
            Close(handle);
        }
    }

    private object Open(string path, AccessMask access, CreateDisposition disposition, CreateOptions options)
    {
        Check(TryOpen(path, access, disposition, options, out var handle), path);
        return handle;
    }

    private NTStatus TryOpen(string path, AccessMask access, CreateDisposition disposition, CreateOptions options, out object handle)
    {
        var attributes = (options & CreateOptions.FILE_DIRECTORY_FILE) != 0 ? FileAttributes.Directory : FileAttributes.Normal;
        return Share.CreateFile(out handle, out _, ServerPath(path), access, attributes, Shared, disposition, options, null);
    }

    // What a request did stands whether or not its handle could be closed; the server closes a broken connection's
    private void Close(object handle, SMB2FileStore? store = null)
    {
        if (IsConnected && SmbErrors.EndsConnection((store ?? Share).CloseFile(handle)))
        {
            _broken = true;
        }
    }

    private SMB2FileStore Share => _share ?? throw new InvalidOperationException("The share isn't open");

    private static string ServerPath(string path) => path.Replace('/', '\\');

    private static SmbEntry EntryOf(FileDirectoryInformation entry) => new(
        entry.FileName,
        (entry.FileAttributes & FileAttributes.Directory) != 0,
        entry.EndOfFile,
        new DateTimeOffset(DateTime.SpecifyKind(entry.LastWriteTime, DateTimeKind.Utc)),
        (entry.FileAttributes & FileAttributes.ReparsePoint) != 0);

    private void Check(NTStatus status, string what)
    {
        if (status != NTStatus.STATUS_SUCCESS)
        {
            throw Failure(status, what);
        }
    }

    private TransferException Failure(NTStatus status, string what)
    {
        _broken |= SmbErrors.EndsConnection(status);
        return SmbErrors.Of(status, what);
    }

    // Has the connection's thread make a request, and waits for it; what a request given up made after all is let go
    private async Task<T> RunAsync<T>(string what, Func<T> request, CancellationToken cancellationToken, Action<T>? letGo = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try
            {
                var result = request();
                if (!done.TrySetResult(result))
                {
                    letGo?.Invoke(result);
                }
            }
            catch (TransferException ex)
            {
                done.TrySetException(ex);
            }
            catch (Exception ex)
            {
                // SMBLibrary throws plain exceptions once its connection is gone
                _broken = true;
                done.TrySetException(new TransferException($"The connection to the server failed ({what}): {ex.Message}", TransferErrorKind.Network, isTransient: true, innerException: ex));
            }
        });

        var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(() => cancelled.TrySetResult(true));
        var gone = false;
        while (!done.Task.IsCompleted && await Task.WhenAny(done.Task, cancelled.Task, Task.Delay(Look, CancellationToken.None)).ConfigureAwait(false) != done.Task)
        {
            if (cancelled.Task.IsCompleted)
            {
                if (await Task.WhenAny(done.Task, Task.Delay(Grace, CancellationToken.None)).ConfigureAwait(false) != done.Task && done.TrySetCanceled(cancellationToken))
                {
                    Dispose();
                }
                break;
            }
            // Only the second time, as the answer may have come just before
            if (gone && done.TrySetException(Failure(NTStatus.STATUS_NETWORK_NAME_DELETED, what)))
            {
                Dispose();
            }
            gone = HungUp;
        }
        return await done.Task.ConfigureAwait(false);
    }

    private bool HungUp => _connected && !_client.IsConnected;

    private void Post(Action request)
    {
        try
        {
            _requests.Add(request);
        }
        catch (InvalidOperationException ex)
        {
            throw new TransferException("The connection to the server is closed", TransferErrorKind.Network, isTransient: true, innerException: ex);
        }
    }

    private void MakeRequests()
    {
        foreach (var request in _requests.GetConsumingEnumerable())
        {
            request();
        }
        // It may have connected only after it was given up
        Disconnect();
    }

    /// <summary>
    /// Closes the connection at once, also while a request waits for its answer, which then fails. The server ends the
    /// session and closes its files with it.
    /// </summary>
    public void Dispose()
    {
        _broken = true;
        _requests.CompleteAdding();
        Disconnect();
    }

    private void Disconnect()
    {
        try
        {
            _client.Disconnect();
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // It was gone already
        }
    }

    /// <summary>
    /// SMBLibrary's client, which takes another port than 445 only from a class made from it. With SMB 3.1.1, which
    /// signs every request, also where the server doesn't ask for it.
    /// </summary>
    private sealed class Client(int timeout) : SMB2Client(timeout, enableSMB311Support: true, resolveDfsNamespace: false)
    {
        // By its name where it can be, as some servers know their shares only by it
        public bool Connect(SmbOptions options, IPAddress address) => options.Port == DirectTCPPort
            ? Connect(options.Host, SMBTransportType.DirectTCPTransport)
            : Connect(address, SMBTransportType.DirectTCPTransport, options.Port);
    }

    private sealed class OpenFile(SmbLibraryConnection connection, SMB2FileStore share, string path, object handle) : ISmbFile
    {
        // Every server takes as much in one request, in as large pieces ([MS-SMB2] 3.3.3)
        private const int MostPieces = 16;
        private const int PieceSize = 1024 * 1024;
        private const int KeySize = 24;

        private byte[]? _key;

        public Task<int> CopyAsync(ISmbFile from, long offset, int count, CancellationToken cancellationToken) => connection.RunAsync(path, () =>
        {
            if (((OpenFile)from).Key() is not { } key)
            {
                return 0;
            }
            count = Math.Min(count, MostPieces * PieceSize);
            var pieces = (count + PieceSize - 1) / PieceSize;
            // SRV_COPYCHUNK_COPY: the source's key, how many pieces, and where each is from, goes and how long it is
            var request = new byte[KeySize + 8 + pieces * 24];
            key.CopyTo(request, 0);
            BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(KeySize), pieces);
            for (var piece = 0; piece < pieces; piece++)
            {
                var at = request.AsSpan(KeySize + 8 + piece * 24);
                var start = piece * PieceSize;
                BinaryPrimitives.WriteInt64LittleEndian(at, offset + start);
                BinaryPrimitives.WriteInt64LittleEndian(at.Slice(8), offset + start);
                BinaryPrimitives.WriteInt32LittleEndian(at.Slice(16), Math.Min(PieceSize, count - start));
            }
            // Its answer says how many pieces it wrote, how much of one it couldn't, and how much altogether
            return Ask(share, IoControlCode.FSCTL_SRV_COPYCHUNK_WRITE, handle, request, 12) is { } answer ? BinaryPrimitives.ReadInt32LittleEndian(answer.AsSpan(8)) : 0;
        }, cancellationToken);

        // What the server knows the file by when it's to copy from it
        private byte[]? Key() => _key ??= Ask(share, IoControlCode.FSCTL_SRV_REQUEST_RESUME_KEY, handle, [], KeySize + 4 + 4)?.AsSpan(0, KeySize).ToArray();

        // Null when the server refuses, over a connection that goes on
        private byte[]? Ask(SMB2FileStore store, IoControlCode what, object about, byte[] request, int least)
        {
            var clock = Stopwatch.StartNew();
            var status = store.DeviceIOControl(about, (uint)what, request, out var answer, Math.Max(least, 64));
            if (status == NTStatus.STATUS_SUCCESS)
            {
                return answer != null && answer.Length >= least - 4 ? answer : null;
            }
            if (SmbErrors.EndsConnection(status) && !(status == NTStatus.STATUS_IO_TIMEOUT && WasRefused(clock)))
            {
                throw connection.Failure(status, path);
            }
            return null;
        }

        // SMBLibrary calls a refusal a timeout too, but one comes before the time is up, on a connection that goes on
        private bool WasRefused(Stopwatch clock) => clock.Elapsed < TimeSpan.FromTicks(connection._timeout.Ticks / 2) && connection._client.IsConnected;

        public Task<byte[]> ReadAsync(long offset, int count, CancellationToken cancellationToken) => connection.RunAsync(path, () =>
        {
            var status = share.ReadFile(out var data, handle, offset, (int)Math.Min(count, connection._client.MaxReadSize));
            if (status == NTStatus.STATUS_END_OF_FILE)
            {
                return [];
            }
            connection.Check(status, path);
            return data;
        }, cancellationToken);

        public Task WriteAsync(long offset, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        {
            // Copied before the caller can use its buffer again, which it may while a request given up still runs
            var bytes = content.ToArray();
            return connection.RunAsync(path, () =>
            {
                var done = 0;
                while (done < bytes.Length)
                {
                    var most = (int)Math.Min(bytes.Length - done, connection._client.MaxWriteSize);
                    var next = most == bytes.Length ? bytes : bytes.AsSpan(done, most).ToArray();
                    connection.Check(share.WriteFile(out var written, handle, offset + done, next), path);
                    if (written <= 0)
                    {
                        throw new TransferException($"The server wrote nothing into '{path}'", TransferErrorKind.Protocol);
                    }
                    done += written;
                }
                return true;
            }, cancellationToken);
        }

        public Task<bool> FlushAsync(CancellationToken cancellationToken) => connection.RunAsync(path, () =>
        {
            var clock = Stopwatch.StartNew();
            var status = share.FlushFileBuffers(handle);
            if (status == NTStatus.STATUS_IO_TIMEOUT && WasRefused(clock))
            {
                return false;
            }
            connection.Check(status, path);
            return true;
        }, cancellationToken);

        public Task<long> GetLengthAsync(CancellationToken cancellationToken) => connection.RunAsync(path, () =>
        {
            connection.Check(share.GetFileInformation(out var information, handle, FileInformationClass.FileStandardInformation), path);
            return information is FileStandardInformation standard
                ? standard.EndOfFile
                : throw new TransferException($"The server didn't say how long '{path}' is", TransferErrorKind.Protocol);
        }, cancellationToken);

        public Task SetLengthAsync(long length, CancellationToken cancellationToken) => connection.RunAsync(path, () =>
        {
            connection.Check(share.SetFileInformation(handle, new FileEndOfFileInformation { EndOfFile = length }), path);
            return true;
        }, cancellationToken);

        public Task SetModifiedAsync(DateTimeOffset modified, CancellationToken cancellationToken) => connection.RunAsync(path, () =>
        {
            connection.Check(share.SetFileInformation(handle, new FileBasicInformation { LastWriteTime = new SetFileTime(modified.UtcDateTime) }), path);
            return true;
        }, cancellationToken);

        public async Task CloseAsync()
        {
            try
            {
                await connection.RunAsync(path, () =>
                {
                    connection.Close(handle, share);
                    return true;
                }, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TransferException)
            {
                // The connection is gone, and the file closed with it
            }
        }
    }
}
