using Naqel.Files;
using Naqel.Storage;

namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// A storage on a server whose files can be written anywhere in them, as one over SMB or SFTP, kept in a folder for the
/// test, which can be gone, lose what it wasn't told to keep, and spoil what it's written.
/// </summary>
public sealed class RemoteStorage(string root) : IStorage, IStorageDelete, IStorageFolders, IStorageRandomAccess
{
    private readonly FileStorage _folder = new(root);
    private readonly Lock _lock = new();
    private readonly List<(string Path, long Position, byte[] Before)> _unflushed = [];
    private int _open;
    private int _largestWrite;
    private int _writes;
    private long _written;

    /// <summary>Whether the server doesn't answer.</summary>
    public volatile bool Gone;

    /// <summary>Hears of each thing asked of the server, with its path, and may throw.</summary>
    public Action<string, string>? Asked { get; set; }

    /// <summary>Changes what's written, as a bad disk does, given its path and position.</summary>
    public Func<string, long, byte[], byte[]>? Spoil { get; set; }

    /// <summary>How long a write takes.</summary>
    public TimeSpan WriteTime { get; set; }

    /// <summary>How many files are open.</summary>
    public int Open => Volatile.Read(ref _open);

    /// <summary>How many writes there were.</summary>
    public int Writes => Volatile.Read(ref _writes);

    /// <summary>How many bytes were written, those written again too.</summary>
    public long Written => Interlocked.Read(ref _written);

    /// <summary>The most bytes written at once.</summary>
    public int LargestWrite => Volatile.Read(ref _largestWrite);

    /// <summary>The server's power fails: what was written and not flushed is as it was before.</summary>
    public void LosePower()
    {
        lock (_lock)
        {
            foreach (var (path, position, before) in Enumerable.Reverse(_unflushed))
            {
                var full = _folder.LocalPathOf(path);
                if (File.Exists(full))
                {
                    using var file = File.OpenHandle(full, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    RandomAccess.Write(file, before, position);
                }
            }
            _unflushed.Clear();
        }
    }

    public StorageCapabilities Capabilities => _folder.Capabilities;

    public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken)
    {
        Ask("get", path, cancellationToken);
        return _folder.GetAsync(path, cancellationToken);
    }

    public IAsyncEnumerable<StorageItem> ListAsync(string folderPath, bool recursive, CancellationToken cancellationToken)
    {
        Ask("list", folderPath, cancellationToken);
        return _folder.ListAsync(folderPath, recursive, cancellationToken);
    }

    public ITransferSource OpenRead(StorageItem file) => _folder.OpenRead(file);

    public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => new Target(this, path, _folder.OpenWrite(path, mode, info));

    public Task DeleteAsync(StorageItem item, CancellationToken cancellationToken)
    {
        Ask("delete", item.Path, cancellationToken);
        return _folder.DeleteAsync(item, cancellationToken);
    }

    public Task<StorageItem> CreateFolderAsync(string path, CancellationToken cancellationToken) => _folder.CreateFolderAsync(path, cancellationToken);

    public Task<bool> DeleteEmptyFolderAsync(string path, CancellationToken cancellationToken) => _folder.DeleteEmptyFolderAsync(path, cancellationToken);

    public async Task<IStorageFile> OpenAsync(string path, bool write, CancellationToken cancellationToken)
    {
        Ask("open", path, cancellationToken);
        var file = await _folder.OpenAsync(path, write, cancellationToken);
        Interlocked.Increment(ref _open);
        return new RemoteFile(this, path, file);
    }

    private void Ask(string what, string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Gone)
        {
            throw new TransferException("The server doesn't answer", TransferErrorKind.Network, isTransient: true);
        }
        Asked?.Invoke(what, path);
    }

    private sealed class RemoteFile(RemoteStorage storage, string path, IStorageFile file) : IStorageFile
    {
        private bool _closed;

        public Task<int> ReadAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            storage.Ask("read", path, cancellationToken);
            return file.ReadAsync(position, buffer, cancellationToken);
        }

        public async Task WriteAsync(long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        {
            storage.Ask("write", path, cancellationToken);
            await Task.Delay(storage.WriteTime, cancellationToken);
            var before = new byte[content.Length];
            await file.ReadAsync(position, before, cancellationToken);
            lock (storage._lock)
            {
                storage._unflushed.Add((path, position, before));
                storage._largestWrite = Math.Max(storage._largestWrite, content.Length);
                storage._writes++;
                storage._written += content.Length;
            }
            await file.WriteAsync(position, storage.Spoil?.Invoke(path, position, content.ToArray()) ?? content, cancellationToken);
        }

        public async Task FlushAsync(CancellationToken cancellationToken)
        {
            storage.Ask("flush", path, cancellationToken);
            await file.FlushAsync(cancellationToken);
            lock (storage._lock)
            {
                storage._unflushed.RemoveAll(write => write.Path == path);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (!_closed)
            {
                _closed = true;
                Interlocked.Decrement(ref storage._open);
                await file.DisposeAsync();
            }
        }
    }

    // As a server's: what it's resumed with is a path in the storage, not one of this computer
    private sealed class Target(RemoteStorage storage, string path, ITransferTarget target) : ITransferTarget
    {
        // A file it made without hearing of that, which it deletes as it's asked again, as those of the libraries do
        private string? _left;

        public TargetCapabilities Capabilities { get; } = target.Capabilities with { Verifiable = false };

        public async Task<ITargetSession> OpenAsync(TargetOpenRequest request, CancellationToken cancellationToken)
        {
            storage.Ask("create", request.ResumeToken ?? path, cancellationToken);
            var token = request.ResumeToken is { } partial ? storage._folder.LocalPathOf(partial) : null;
            if (_left != null)
            {
                File.Delete(_left);
            }
            var session = new Session(storage, await target.OpenAsync(new TargetOpenRequest(request.Source, token, request.BufferSize), cancellationToken));
            if (token == null)
            {
                _left = storage._folder.LocalPathOf(session.ResumeToken!);
                storage.Ask("created", path, cancellationToken);
                _left = null;
            }
            return session;
        }
    }

    private sealed class Session(RemoteStorage storage, ITargetSession session) : ITargetSession
    {
        public string? ResumeToken => Path.GetRelativePath(storage._folder.LocalPathOf(""), session.ResumeToken!).Replace('\\', '/');

        public string? Location => "remote://" + Metadata[StorageMetadata.Path];

        public IReadOnlyDictionary<string, string> Metadata => session.Metadata;

        public Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken) => session.WritePartAsync(range, content, cancellationToken);

        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            storage.Ask("complete", ResumeToken!, cancellationToken);
            await session.CompleteAsync(cancellationToken);
            storage.Asked?.Invoke("completed", Metadata[StorageMetadata.Path]);
        }

        public Task AbortAsync(CancellationToken cancellationToken) => session.AbortAsync(cancellationToken);

        public ValueTask DisposeAsync() => session.DisposeAsync();
    }
}
