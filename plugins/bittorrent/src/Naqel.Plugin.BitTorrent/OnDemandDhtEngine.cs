using MonoTorrent;
using MonoTorrent.BEncoding;
using MonoTorrent.Connections.Dht;
using MonoTorrent.Dht;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// The DHT, which exists only while a torrent runs or a magnet link is looked at. MonoTorrent makes its own with its
/// engine, and from then on a timer of it wakes two hundred times a second whether or not the DHT was ever started, which
/// kept an idle server busy. MonoTorrent starts and stops it with the first and last torrent, so one is made and let go then.
/// </summary>
/// <param name="create">Makes the DHT itself</param>
public sealed class OnDemandDhtEngine(Func<IDhtEngine> create) : IDhtEngine
{
    private volatile IDhtEngine? _engine;
    private IDhtListener? _listener;
    private List<ReadOnlyMemory<byte>> _pending = [];

    /// <inheritdoc />
    public event EventHandler<PeersFoundEventArgs>? PeersFound;

    /// <inheritdoc />
    public event EventHandler? StateChanged;

    /// <inheritdoc />
    public TimeSpan AnnounceInterval => _engine?.AnnounceInterval ?? TimeSpan.FromMinutes(10);

    /// <inheritdoc />
    public TimeSpan MinimumAnnounceInterval => _engine?.MinimumAnnounceInterval ?? TimeSpan.FromMinutes(3);

    /// <inheritdoc />
    public bool Disposed { get; private set; }

    /// <inheritdoc />
    public ITransferMonitor Monitor => _engine?.Monitor ?? NothingMoved.Instance;

    /// <inheritdoc />
    public int NodeCount => _engine?.NodeCount ?? 0;

    /// <inheritdoc />
    public DhtState State => _engine?.State ?? DhtState.NotReady;

    /// <inheritdoc />
    /// <remarks>The nodes a torrent brings are kept for when the DHT starts.</remarks>
    public void Add(IEnumerable<ReadOnlyMemory<byte>> nodes)
    {
        if (_engine is { } engine)
        {
            engine.Add(nodes);
        }
        else
        {
            _pending = [.. nodes];
        }
    }

    /// <inheritdoc />
    public void Announce(InfoHash infoHash, int port) => _engine?.Announce(infoHash, port);

    /// <inheritdoc />
    public void GetPeers(InfoHash infoHash) => _engine?.GetPeers(infoHash);

    /// <inheritdoc />
    /// <remarks>None where there are none, so those kept before stay.</remarks>
    public Task<ReadOnlyMemory<byte>> SaveNodesAsync() =>
        _engine is { NodeCount: > 0 } engine ? engine.SaveNodesAsync() : Task.FromResult(ReadOnlyMemory<byte>.Empty);

    /// <inheritdoc />
    public async Task SetListenerAsync(IDhtListener listener)
    {
        _listener = listener;
        if (_engine is { } engine)
        {
            await engine.SetListenerAsync(listener).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public Task StartAsync() => StartAsync(ReadOnlyMemory<byte>.Empty);

    /// <inheritdoc />
    public async Task StartAsync(ReadOnlyMemory<byte> initialNodes)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        if (_engine is not { } engine)
        {
            engine = create();
            engine.PeersFound += OnPeersFound;
            engine.StateChanged += OnStateChanged;
            if (_listener is { } listener)
            {
                await engine.SetListenerAsync(listener).ConfigureAwait(false);
            }
            if (_pending.Count > 0)
            {
                engine.Add(_pending);
                _pending = [];
            }
            _engine = engine;
        }
        await engine.StartAsync(NodesOf(initialNodes)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task StopAsync()
    {
        if (_engine is not { } engine)
        {
            return;
        }
        // Nothing asks one that's let go for peers, which it refuses
        _engine = null;
        await engine.StopAsync().ConfigureAwait(false);
        LetGo(engine);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Disposed = true;
        if (_engine is { } engine)
        {
            _engine = null;
            LetGo(engine);
        }
    }

    private void LetGo(IDhtEngine engine)
    {
        engine.PeersFound -= OnPeersFound;
        engine.StateChanged -= OnStateChanged;
        engine.Dispose();
    }

    private void OnPeersFound(object? sender, PeersFoundEventArgs found) => PeersFound?.Invoke(this, found);

    private void OnStateChanged(object? sender, EventArgs changed) => StateChanged?.Invoke(this, changed);

    // MonoTorrent 3.0.2 saves the nodes as a list, each 26 bytes, but takes them as bytes that follow one another: left as
    // they are, it would start with addresses that aren't any, and time out on them before it looks elsewhere
    private static ReadOnlyMemory<byte> NodesOf(ReadOnlyMemory<byte> kept)
    {
        if (kept.IsEmpty || kept.Span[0] != 'l')
        {
            return kept;
        }
        try
        {
            return BEncodedValue.Decode(kept.Span) is BEncodedList nodes ? nodes.OfType<BEncodedString>().SelectMany(node => node.Span.ToArray()).ToArray() : kept;
        }
        catch (BEncodingException)
        {
            return kept;
        }
    }

    private sealed class NothingMoved : ITransferMonitor
    {
        public static readonly NothingMoved Instance = new();

        public long BytesSent => 0;

        public long BytesReceived => 0;

        public long DownloadRate => 0;

        public long UploadRate => 0;
    }
}
