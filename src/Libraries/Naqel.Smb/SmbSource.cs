using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Smb;

/// <summary>
/// Reads a file of an <see cref="SmbStorage"/>, from any offset, so a read can continue and be split into parts.
/// </summary>
internal sealed class SmbSource(SmbStorage storage, string path, string name) : ITransferSource
{
    public SmbStorage Storage => storage;

    public string Path => path;

    public async Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken)
    {
        using var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
        return Describe(await FindAsync(lease.Connection, cancellationToken).ConfigureAwait(false));
    }

    public async Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var info = Describe(await FindAsync(lease.Connection, cancellationToken).ConfigureAwait(false));
            if (request.IfVersion != null && request.IfVersion != info.Version)
            {
                throw new TransferException("The file changed", TransferErrorKind.SourceChanged, side: TransferSide.Source);
            }
            var file = await lease.Connection.OpenAsync(storage.FullPath(path), SmbOpenMode.Read, cancellationToken).ConfigureAwait(false);
            return new SourceRead(new FileContent(file, request.Range.Start, request.Range.Length, lease), info);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private async Task<SmbEntry> FindAsync(ISmbConnection connection, CancellationToken cancellationToken) =>
        await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false) is { IsFolder: false } entry
            ? entry
            : throw new TransferException($"There's no file '{path}' in {storage.Describe()}", TransferErrorKind.NotFound, side: TransferSide.Source);

    private SourceInfo Describe(SmbEntry entry) => new()
    {
        Length = entry.Size,
        SupportsRanges = true,
        IsRepeatable = true,
        Identity = storage.Describe().TrimEnd('/') + "/" + path,
        Version = SmbStorage.VersionOf(entry),
        Name = name,
        LastModified = entry.Modified
    };

    /// <summary>
    /// A file's content from an offset on, up to a length if one is given, asked for in big pieces, as each costs a round
    /// trip; it gives the connection back once it's disposed and the file is closed.
    /// </summary>
    private sealed class FileContent(ISmbFile file, long offset, long? length, SmbStorage.Lease lease) : Stream
    {
        private const int PieceSize = 1024 * 1024;

        private long _left = length ?? long.MaxValue;
        private ReadOnlyMemory<byte> _piece;
        private int _disposed;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Stream.ValidateBufferArguments(buffer, offset, count);
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

#if NETSTANDARD2_0
        // netstandard2.0's Stream has no Memory overloads; the array overloads call this one
        public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
#else
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
#endif
        {
            if (_piece.Length == 0 && _left > 0 && buffer.Length > 0)
            {
                var piece = await file.ReadAsync(offset, (int)Math.Min(PieceSize, _left), cancellationToken).ConfigureAwait(false);
                offset += piece.Length;
                _left = piece.Length == 0 ? 0 : _left - piece.Length;
                _piece = piece;
            }
            var read = Math.Min(buffer.Length, _piece.Length);
            _piece.Slice(0, read).CopyTo(buffer);
            _piece = _piece.Slice(read);
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _ = CloseAsync();
            }
            base.Dispose(disposing);
        }

        // Without keeping who disposes it waiting for the server
        private async Task CloseAsync()
        {
            await file.CloseAsync().ConfigureAwait(false);
            lease.Dispose();
        }
    }
}
