using System.Diagnostics;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// A torrent's file as it comes, from its start to its end, out of the buffer (<see cref="PieceBuffer"/>), each piece compared
/// with the torrent's hash before it goes on.
/// </summary>
/// <remarks>
/// While the next piece is on its way, a little of what's there already is kept back and goes on bit by bit, as a server takes
/// an upload that stops for a minute for dead.
/// </remarks>
/// <param name="buffer">What has the pieces</param>
/// <param name="layout">What the pieces are made of</param>
/// <param name="place">The file's place in the torrent</param>
/// <param name="options">How much it keeps back, and how fast that goes on</param>
internal sealed class BufferedFile(PieceBuffer buffer, TorrentLayout layout, int place, TorrentRunOptions options) : ITransferSource
{
    // One the buffer has no room for can be read only once, as what was read of it makes room for the rest
    private readonly bool _keeps = buffer.Keeps(place);

    /// <summary>How much has to be there before the file starts: all of it, or what's kept back.</summary>
    public static long ReserveOf(TorrentRunOptions options, PieceBuffer buffer, TorrentLayout layout) =>
        Math.Min(options.Reserve, (long)buffer.Slots * layout.PieceLength / 4);

    /// <summary>The piece that wasn't in the buffer as it came, if one wasn't, so it has to come again.</summary>
    public int? Spoiled { get; private set; }

    /// <inheritdoc />
    public Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new SourceInfo { Length = layout.LengthOf(place), IsRepeatable = _keeps, MayPause = true });

    /// <inheritdoc />
    public async Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken) =>
        new(new Content(this), await GetInfoAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>Waits until a piece is in the buffer.</summary>
    public static async Task WaitForAsync(PieceBuffer buffer, int piece, CancellationToken cancellationToken)
    {
        while (true)
        {
            var changed = buffer.Changed;
            if (buffer.Has(piece))
            {
                return;
            }
            buffer.Await(piece);
            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class Content(BufferedFile file) : Stream
    {
        private readonly long _length = file.Layout.LengthOf(file.Place);
        private readonly long _reserve = ReserveOf(file.Options, file.Buffer, file.Layout);
        private long _position;
        private long _movedOn = Stopwatch.GetTimestamp();
        private int _piece = -1;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => _length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position >= _length || buffer.Length == 0)
            {
                return 0;
            }
            var most = await WaitAsync(buffer.Length, cancellationToken).ConfigureAwait(false);
            var (piece, within) = file.Layout.PieceAt(file.Place, _position);
            if (piece != _piece)
            {
                if (!file._keeps)
                {
                    file.Buffer.MoveOn(piece);
                }
                if (!await file.Buffer.IsRightAsync(piece, cancellationToken).ConfigureAwait(false))
                {
                    throw file.SpoiledAt(piece);
                }
                _piece = piece;
            }
            var count = (int)Math.Min(Math.Min(most, _length - _position), file.Layout.PieceLength - within);
            if (!await file.Buffer.TryReadAsync(piece, within, buffer[..count], cancellationToken).ConfigureAwait(false))
            {
                throw file.SpoiledAt(piece);
            }
            _position += count;
            _movedOn = Stopwatch.GetTimestamp();
            return count;
        }

        // How much may go on now
        private async Task<long> WaitAsync(int most, CancellationToken cancellationToken)
        {
            while (true)
            {
                var changed = file.Buffer.Changed;
                var (ready, missing) = file.Buffer.ReadyFrom(file.Place, _position, _reserve + most);
                if (missing is not { } piece)
                {
                    return Math.Min(ready, most);
                }
                if (ready > _reserve)
                {
                    return Math.Min(ready - _reserve, most);
                }
                file.Buffer.Await(piece);
                var left = file.Options.ReserveInterval - Stopwatch.GetElapsedTime(_movedOn);
                if (left <= TimeSpan.Zero && ready > 0)
                {
                    return Math.Min(Math.Min(ready, file.Options.ReserveStep), most);
                }
                await changed.WaitAsync(left > TimeSpan.Zero ? left : Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private PieceBuffer Buffer => buffer;

    private TorrentLayout Layout => layout;

    private int Place => place;

    private TorrentRunOptions Options => options;

    private TransferException SpoiledAt(int piece)
    {
        Spoiled = piece;
        return new TransferException($"Piece {piece} of the torrent isn't in the buffer anymore as it came", TransferErrorKind.Integrity, side: TransferSide.Engine);
    }
}
