using Naqel.Files;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// A storage on a server that takes a file only from its start to its end, and all of it again where that broke off, as one
/// over WebDAV, kept in a folder for the test, which can be slow or gone, break an upload off, and not read from anywhere.
/// </summary>
public sealed class SequentialStorage(string root) : IStorage, IStorageDelete, IStorageFolders
{
    private readonly FileStorage _folder = new(root);
    private long _written;
    private long _read;
    private int _uploads;

    /// <summary>Whether the server doesn't answer.</summary>
    public volatile bool Gone;

    /// <summary>How many bytes it reads at once while it's slow.</summary>
    public const int ReadsAtOnce = 16 * 1024;

    /// <summary>How many bytes it takes in a second, for each upload; 0 for as many as come.</summary>
    public volatile int BytesPerSecond;

    /// <summary>Whether a file can be read from anywhere in it.</summary>
    public bool SupportsRanges { get; init; } = true;

    /// <summary>Whether an upload breaks off, given its path and how much of it is there.</summary>
    public Func<string, long, bool>? BreaksOff { get; set; }

    /// <summary>How many bytes were written, those written again too.</summary>
    public long Written => Interlocked.Read(ref _written);

    /// <summary>How many bytes were read of what's saved.</summary>
    public long Read => Interlocked.Read(ref _read);

    /// <summary>How many uploads were begun.</summary>
    public int Uploads => Volatile.Read(ref _uploads);

    public StorageCapabilities Capabilities => _folder.Capabilities;

    public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken)
    {
        Ask(cancellationToken);
        return _folder.GetAsync(path, cancellationToken);
    }

    public IAsyncEnumerable<StorageItem> ListAsync(string folderPath, bool recursive, CancellationToken cancellationToken)
    {
        Ask(cancellationToken);
        return _folder.ListAsync(folderPath, recursive, cancellationToken);
    }

    public ITransferSource OpenRead(StorageItem file) => new Source(this, _folder.OpenRead(file));

    public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => new Target(this, path, _folder.OpenWrite(path, mode, info));

    public Task DeleteAsync(StorageItem item, CancellationToken cancellationToken)
    {
        Ask(cancellationToken);
        return _folder.DeleteAsync(item, cancellationToken);
    }

    public Task<StorageItem> CreateFolderAsync(string path, CancellationToken cancellationToken) => _folder.CreateFolderAsync(path, cancellationToken);

    public Task<bool> DeleteEmptyFolderAsync(string path, CancellationToken cancellationToken) => _folder.DeleteEmptyFolderAsync(path, cancellationToken);

    private void Ask(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Gone)
        {
            throw NoAnswer();
        }
    }

    private static TransferException NoAnswer() => new("The server doesn't answer", TransferErrorKind.Network, isTransient: true);

    private sealed class Source(SequentialStorage storage, ITransferSource source) : ITransferSource
    {
        public async Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken)
        {
            storage.Ask(cancellationToken);
            return await source.GetInfoAsync(cancellationToken) with { SupportsRanges = storage.SupportsRanges };
        }

        public async Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken)
        {
            storage.Ask(cancellationToken);
            Interlocked.Add(ref storage._read, request.Range.Length ?? 0);
            return await source.OpenReadAsync(request, cancellationToken);
        }
    }

    private sealed class Target(SequentialStorage storage, string path, ITransferTarget target) : ITransferTarget
    {
        // As WebDAV's
        public TargetCapabilities Capabilities { get; } = new() { RequiresLength = true, Verifiable = true };

        public async Task<ITargetSession> OpenAsync(TargetOpenRequest request, CancellationToken cancellationToken)
        {
            storage.Ask(cancellationToken);
            Interlocked.Increment(ref storage._uploads);
            return new Session(storage, path, await target.OpenAsync(new TargetOpenRequest(request.Source, resumeToken: null, request.BufferSize), cancellationToken));
        }
    }

    private sealed class Session(SequentialStorage storage, string path, ITargetSession session) : ITargetSession, IVerifiableSession
    {
        public string? ResumeToken => null;

        public string? Location => "remote://" + Metadata[StorageMetadata.Path];

        public IReadOnlyDictionary<string, string> Metadata => session.Metadata;

        public Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken) =>
            session.WritePartAsync(range, new Upload(storage, path, content), cancellationToken);

        public Task CompleteAsync(CancellationToken cancellationToken)
        {
            storage.Ask(cancellationToken);
            return session.CompleteAsync(cancellationToken);
        }

        public Task AbortAsync(CancellationToken cancellationToken) => session.AbortAsync(cancellationToken);

        public Task<Stream> OpenReadAsync(ByteRange range, CancellationToken cancellationToken) => ((IVerifiableSession)session).OpenReadAsync(range, cancellationToken);

        public ValueTask DisposeAsync() => session.DisposeAsync();
    }

    // What's uploaded, as the server takes it
    private sealed class Upload(SequentialStorage storage, string path, Stream content) : Stream
    {
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            storage.Ask(cancellationToken);
            if (storage.BreaksOff?.Invoke(path, _position) == true)
            {
                throw new TransferException("The connection broke off", TransferErrorKind.Network, isTransient: true, side: TransferSide.Target);
            }
            var rate = storage.BytesPerSecond;
            var count = await content.ReadAsync(rate > 0 ? buffer[..Math.Min(buffer.Length, ReadsAtOnce)] : buffer, cancellationToken);
            if (rate > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds((double)count / rate), cancellationToken);
            }
            _position += count;
            Interlocked.Add(ref storage._written, count);
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
