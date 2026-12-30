using MonoTorrent;
using MonoTorrent.PiecePicking;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// Asks the peers for none of a torrent's pieces, while only what a magnet link stands for is learned: MonoTorrent would
/// download them as soon as it knows, until it's stopped, and they'd be asked for again.
/// </summary>
internal sealed class NoPieces : IPieceRequester
{
    /// <inheritdoc />
    public bool InEndgameMode => false;

    /// <inheritdoc />
    public void Initialise(IPieceRequesterData torrentData, IMessageEnqueuer enqueuer, ReadOnlySpan<ReadOnlyBitField> ignorableBitfields)
    {
    }

    /// <inheritdoc />
    public void AddRequests(ReadOnlySpan<(IRequester Peer, ReadOnlyBitField Available)> peers)
    {
    }

    /// <inheritdoc />
    public void AddRequests(IRequester peer, ReadOnlyBitField available, ReadOnlySpan<ReadOnlyBitField> peers)
    {
    }

    /// <inheritdoc />
    public bool ValidatePiece(IRequester peer, PieceSegment pieceSegment, out bool pieceComplete, HashSet<IRequester> peersInvolved)
    {
        pieceComplete = false;
        return false;
    }

    /// <inheritdoc />
    public bool IsInteresting(IRequester peer, ReadOnlyBitField bitField) => false;

    /// <inheritdoc />
    public void CancelRequests(IRequester peer, int startIndex, int endIndex)
    {
    }

    /// <inheritdoc />
    public void RequestRejected(IRequester peer, PieceSegment pieceRequest)
    {
    }

    /// <inheritdoc />
    public int CurrentRequestCount() => 0;
}
