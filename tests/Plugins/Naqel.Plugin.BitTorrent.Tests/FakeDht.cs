using MonoTorrent;
using MonoTorrent.Connections.Dht;
using MonoTorrent.Dht;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// A DHT that asks nobody, and keeps what it was told and asked.
/// </summary>
internal sealed class FakeDht : IDhtEngine
{
    public event EventHandler<PeersFoundEventArgs>? PeersFound;

    public event EventHandler? StateChanged;

    public IDhtListener? Listener { get; private set; }

    public int Added { get; private set; }

    public int Asked { get; private set; }

    public TimeSpan AnnounceInterval => TimeSpan.Zero;

    public TimeSpan MinimumAnnounceInterval => TimeSpan.Zero;

    public bool Disposed { get; private set; }

    public ITransferMonitor Monitor => throw new NotSupportedException();

    public int NodeCount => 7;

    public DhtState State { get; private set; }

    public void Add(IEnumerable<ReadOnlyMemory<byte>> nodes) => Added += nodes.Count();

    public void Announce(InfoHash infoHash, int port)
    {
    }

    public void GetPeers(InfoHash infoHash)
    {
        Asked++;
        PeersFound?.Invoke(this, new PeersFoundEventArgs(infoHash, []));
    }

    public Task<ReadOnlyMemory<byte>> SaveNodesAsync() => Task.FromResult(ReadOnlyMemory<byte>.Empty);

    public Task SetListenerAsync(IDhtListener listener)
    {
        Listener = listener;
        return Task.CompletedTask;
    }

    public Task StartAsync() => StartAsync(ReadOnlyMemory<byte>.Empty);

    public Task StartAsync(ReadOnlyMemory<byte> initialNodes) => ChangeAsync(DhtState.Ready);

    public Task StopAsync() => ChangeAsync(DhtState.NotReady);

    public void Dispose() => Disposed = true;

    private Task ChangeAsync(DhtState state)
    {
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }
}
