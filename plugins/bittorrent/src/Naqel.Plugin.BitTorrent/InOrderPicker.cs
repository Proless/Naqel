using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using MonoTorrent;
using MonoTorrent.Client;
using MonoTorrent.PiecePicking;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// Asks the peers for a torrent's pieces in their order, only for those the buffer has room for (<see cref="PieceBuffer"/>),
/// and has MonoTorrent offer them only those that can be read for others. Where the buffer has room for all, the rarest come
/// first, as MonoTorrent has it otherwise.
/// </summary>
/// <remarks>
/// MonoTorrent takes every piece that came for one it has, and offers it at once. Those that only pass through the buffer on
/// their way to the storage can't be read for others, so they're taken back from what it has before it says so, on its own thread
/// (<see cref="TidyAsync"/>); one said too soon is read once it's saved.
/// </remarks>
internal sealed class InOrderPicker : IPieceRequester
{
    // How long the storage waits for a piece before a second peer is asked for it
    private static readonly TimeSpan HelpAfter = TimeSpan.FromSeconds(2);

    private readonly TorrentManager _manager;
    private readonly PieceBuffer _buffer;
    private readonly bool _inAnyOrder;
    private readonly ConcurrentQueue<int> _came = new();
    private readonly ConcurrentQueue<int> _toShare = new();
    private readonly HashSet<int> _shared;
    // What to ask for, as of a version of the buffer's
    private readonly BitField _missing;
    private readonly BitField _open;
    private readonly BitField _available;
    private int _version;
    private IPiecePicker? _picker;
    private IMessageEnqueuer? _enqueuer;
    private ReadOnlyBitField[] _ignorable = [];
    private PieceSegment[] _segments = [];

    /// <summary>A picker for a torrent.</summary>
    /// <param name="manager">MonoTorrent's</param>
    /// <param name="buffer">What the pieces are for</param>
    /// <param name="shared">The pieces that can be read for others already</param>
    /// <param name="inAnyOrder">Whether the rarest are asked for first, as the buffer has room for all</param>
    public InOrderPicker(TorrentManager manager, PieceBuffer buffer, IEnumerable<int> shared, bool inAnyOrder)
    {
        _inAnyOrder = inAnyOrder;
        _manager = manager;
        _buffer = buffer;
        _shared = [.. shared];
        var pieces = manager.Torrent!.PieceCount;
        (_missing, _open, _available) = (new BitField(pieces), new BitField(pieces), new BitField(pieces));
    }

    /// <inheritdoc />
    public bool InEndgameMode => false;

    /// <summary>A piece came, and is in the buffer.</summary>
    public void Came(int piece)
    {
        _came.Enqueue(piece);
        _ = TidyAsync();
    }

    /// <summary>Has MonoTorrent offer pieces, as they can be read for others.</summary>
    public void Share(IEnumerable<int> pieces)
    {
        foreach (var piece in pieces)
        {
            _toShare.Enqueue(piece);
        }
    }

    /// <summary>Has MonoTorrent have only the pieces it may offer, on its own thread, which asks for the requests' count there.</summary>
    public Task TidyAsync() => _manager.PieceManager.CurrentRequestCountAsync();

    /// <inheritdoc />
    public int CurrentRequestCount()
    {
        Tidy();
        return _picker?.CurrentRequestCount() ?? 0;
    }

    /// <inheritdoc />
    public void Initialise(IPieceRequesterData torrentData, IMessageEnqueuer enqueuer, ReadOnlySpan<ReadOnlyBitField> ignorableBitfields)
    {
        _enqueuer = enqueuer;
        _ignorable = ignorableBitfields.ToArray();
        _picker = _inAnyOrder ? new RarestFirstPicker(new RandomisedPicker(new StandardPicker())) : new StandardPicker();
        _picker.Initialise(torrentData);
    }

    /// <inheritdoc />
    public void AddRequests(ReadOnlySpan<(IRequester Peer, ReadOnlyBitField Available)> peers)
    {
        Tidy();
        var all = new ReadOnlyBitField[peers.Length];
        for (var i = 0; i < all.Length; i++)
        {
            all[i] = peers[i].Available;
        }
        foreach (var (peer, available) in peers)
        {
            if (peer.SuggestedPieces.Count > 0 || !peer.IsChoking && peer.AmRequestingPiecesCount == 0)
            {
                AddRequests(peer, available, all);
            }
        }
    }

    /// <inheritdoc />
    public void AddRequests(IRequester peer, ReadOnlyBitField available, ReadOnlySpan<ReadOnlyBitField> peers)
    {
        if (_picker is not { } picker || _enqueuer is not { } enqueuer || !peer.CanRequestMorePieces)
        {
            return;
        }
        // The rest of the piece it was asked for last
        if (!peer.IsChoking || peer.SupportsFastPeer)
        {
            while (peer.CanRequestMorePieces && picker.ContinueExistingRequest(peer, 0, available.Length - 1, out var next))
            {
                enqueuer.EnqueueRequest(peer, next);
            }
        }
        if (!peer.CanRequestMorePieces || peer.IsChoking && !(peer.SupportsFastPeer && peer.IsAllowedFastPieces.Count > 0))
        {
            return;
        }
        Refresh();
        _available.From(available).And(_open!);
        foreach (var ignored in _ignorable)
        {
            _available.NAnd(ignored);
        }
        if (_available.AllFalse)
        {
            return;
        }
        var count = peer.PreferredRequestAmount(_manager.Torrent!.PieceLength);
        if (_segments.Length < count)
        {
            _segments = new PieceSegment[count];
        }
        while (peer.CanRequestMorePieces && picker.PickPiece(peer, _available!, peers, 0, available.Length - 1, _segments.AsSpan(0, count)) is > 0 and var picked)
        {
            enqueuer.EnqueueRequests(peer, _segments.AsSpan(0, picked));
        }
        if (peer.IsChoking || peer.AmRequestingPiecesCount > 0)
        {
            return;
        }
        // Nothing new there's room for: what others were to be asked for yet, and what they were asked for already only of the
        // piece the storage waits for, or while that's slow much would come twice
        while (peer.CanRequestMorePieces && picker.ContinueAnyExistingRequest(peer, _available!, 0, available.Length - 1, 1, out var others))
        {
            enqueuer.EnqueueRequest(peer, others);
        }
        if (_inAnyOrder)
        {
            // The last ones, which a slow peer would hold up
            while (peer.CanRequestMorePieces && picker.ContinueAnyExistingRequest(peer, _available!, 0, available.Length - 1, 2, out var again))
            {
                enqueuer.EnqueueRequest(peer, again);
            }
        }
        else if (_buffer.AwaitedFor(HelpAfter) is { } awaited && _available[awaited])
        {
            while (peer.CanRequestMorePieces && picker.ContinueAnyExistingRequest(peer, _available!, awaited, awaited, 2, out var twice))
            {
                enqueuer.EnqueueRequest(peer, twice);
            }
        }
    }

    /// <inheritdoc />
    public bool ValidatePiece(IRequester peer, PieceSegment pieceSegment, out bool pieceComplete, HashSet<IRequester> peersInvolved)
    {
        pieceComplete = false;
        return _picker?.ValidatePiece(peer, pieceSegment, out pieceComplete, peersInvolved) == true;
    }

    /// <inheritdoc />
    /// <remarks>One that has a piece that's to come yet, also where there's no room for that now.</remarks>
    public bool IsInteresting(IRequester peer, ReadOnlyBitField bitField)
    {
        Refresh();
        return !_available.From(bitField).And(_missing!).AllFalse;
    }

    /// <inheritdoc />
    public void CancelRequests(IRequester peer, int startIndex, int endIndex)
    {
        if (_picker is not { } picker || _enqueuer is not { } enqueuer)
        {
            return;
        }
        var cancelled = new PieceSegment[peer.AmRequestingPiecesCount].AsSpan();
        enqueuer.EnqueueCancellations(peer, cancelled[..picker.CancelRequests(peer, startIndex, endIndex, cancelled)]);
    }

    /// <inheritdoc />
    public void RequestRejected(IRequester peer, PieceSegment pieceRequest) => _picker?.RequestRejected(peer, pieceRequest);

    private void Refresh() => _version = _buffer.GetMissing(_version, _missing, _open);

    private void Tidy()
    {
        var has = PiecesOf(_manager);
        var said = SaidNextBy(_manager);
        while (_toShare.TryDequeue(out var piece))
        {
            if (_shared.Add(piece))
            {
                has[piece] = true;
                said.Enqueue(piece);
            }
        }
        if (_came.IsEmpty)
        {
            return;
        }
        while (_came.TryDequeue(out var piece))
        {
            has[piece] = _shared.Contains(piece);
        }
        for (var left = said.Count; left > 0; left--)
        {
            var piece = said.Dequeue();
            if (_shared.Contains(piece))
            {
                said.Enqueue(piece);
            }
        }
    }

    // What MonoTorrent has, and what it has yet to say to its peers that it has, neither of which it lets others change
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_MutableBitField")]
    private static extern BitField PiecesOf(TorrentManager manager);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "finishedPieces")]
    private static extern ref Queue<int> SaidNextBy(TorrentManager manager);
}
