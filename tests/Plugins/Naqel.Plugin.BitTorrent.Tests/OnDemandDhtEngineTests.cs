using System.Net;
using System.Net.Sockets;
using MonoTorrent;
using MonoTorrent.BEncoding;
using MonoTorrent.Connections.Dht;
using MonoTorrent.Dht;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// The DHT that's there only while a torrent runs: when it's made and let go, what it passes on, and that the nodes
/// MonoTorrent saves are found again. Its nodes are the tests' own, on this machine.
/// </summary>
public sealed class OnDemandDhtEngineTests : IDisposable
{
    private readonly List<IDisposable> _open = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _open.ForEach(each => each.Dispose());

    [Fact]
    public async Task It_exists_only_from_starting_to_stopping_and_anew_the_next_time()
    {
        var made = new List<FakeDht>();
        using var dht = new OnDemandDhtEngine(() =>
        {
            made.Add(new FakeDht());
            return made[^1];
        });
        var states = new List<DhtState>();
        var peers = new List<object?>();
        dht.StateChanged += (_, _) => states.Add(dht.State);
        dht.PeersFound += (sender, _) => peers.Add(sender);
        var listener = Factories.Default.CreateDhtListener(new IPEndPoint(IPAddress.Loopback, 0));
        var node = new byte[26];

        await dht.SetListenerAsync(listener);
        dht.Add([node]);
        dht.GetPeers(InfoHash.FromHex(new string('a', 40)));
        await dht.StopAsync();
        Assert.Empty(made);
        Assert.Equal((DhtState.NotReady, 0, 0), (dht.State, dht.NodeCount, (await dht.SaveNodesAsync()).Length));

        await dht.StartAsync();
        await dht.StartAsync();
        var first = Assert.Single(made);
        // With what it was told before
        Assert.Equal((listener, 1, 7), (first.Listener, first.Added, dht.NodeCount));
        dht.GetPeers(InfoHash.FromHex(new string('a', 40)));
        Assert.Equal((1, 1), (first.Asked, peers.Count));
        Assert.Same(dht, peers[0]);

        await dht.StopAsync();
        Assert.True(first.Disposed);
        Assert.Equal([DhtState.Ready, DhtState.Ready, DhtState.NotReady], states);

        await dht.StartAsync();
        Assert.Equal(2, made.Count);
        Assert.Equal((listener, 0), (made[1].Listener, made[1].Added));
        dht.Dispose();
        Assert.True(made[1].Disposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => dht.StartAsync());
    }

    [Fact]
    public async Task The_nodes_it_knew_are_found_again_the_next_time()
    {
        // Enough of them on this machine, so none is looked for on the internet
        var known = Enumerable.Range(0, 12).Select(place => new Neighbour(place)).ToList();
        _open.AddRange(known);
        var before = Dht();
        await before.StartAsync(known.SelectMany(each => each.Address).ToArray());
        await UntilAsync(() => before.State == DhtState.Ready, "it knows the nodes");
        var saved = await before.SaveNodesAsync();
        await before.StopAsync();

        using var later = new OnDemandDhtEngine(Dht);
        await later.StartAsync(saved);

        // At once, not after waiting for addresses that aren't any to answer
        await UntilAsync(() => later.State == DhtState.Ready, "it found the nodes it knew");
        Assert.Equal(known.Count, later.NodeCount);
    }

    private IDhtEngine Dht()
    {
        var listener = Factories.Default.CreateDhtListener(new IPEndPoint(IPAddress.Loopback, 0));
        var dht = Factories.Default.CreateDht();
        dht.SetListenerAsync(listener).GetAwaiter().GetResult();
        _open.Add(dht);
        return dht;
    }

    // A node of the DHT that knows no other: it answers whatever it's asked with its id, one of the DHT's twelve corners
    private sealed class Neighbour : IDisposable
    {
        private readonly UdpClient _client = new(new IPEndPoint(IPAddress.Loopback, 0));
        private readonly byte[] _id;

        public Neighbour(int place)
        {
            _id = [(byte)(place * 21), .. Enumerable.Repeat((byte)1, 19)];
            _ = AnswerAsync();
        }

        // As MonoTorrent reads a node: its id, then its address and port
        public byte[] Address
        {
            get
            {
                var end = (IPEndPoint)_client.Client.LocalEndPoint!;
                return [.. _id, .. end.Address.GetAddressBytes(), (byte)(end.Port >> 8), (byte)end.Port];
            }
        }

        public void Dispose() => _client.Dispose();

        private async Task AnswerAsync()
        {
            try
            {
                while (true)
                {
                    var asked = await _client.ReceiveAsync(Token);
                    var question = (BEncodedDictionary)BEncodedValue.Decode(asked.Buffer);
                    var answer = new BEncodedDictionary
                    {
                        ["t"] = question["t"],
                        ["y"] = new BEncodedString("r"),
                        ["r"] = new BEncodedDictionary { ["id"] = new BEncodedString(_id), ["nodes"] = new BEncodedString("") }
                    };
                    await _client.SendAsync(answer.Encode(), asked.RemoteEndPoint, Token);
                }
            }
            catch (Exception ex) when (ex is ObjectDisposedException or OperationCanceledException or SocketException)
            {
                // The test is over
            }
        }
    }

    private static async Task UntilAsync(Func<bool> condition, string because)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            Assert.False(timeout.IsCancellationRequested, $"Timed out waiting until {because}");
            await Task.Delay(20, Token);
        }
    }

    private sealed class FakeDht : IDhtEngine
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

        public void Announce(InfoHash infoHash, int port) => throw new NotSupportedException();

        public void GetPeers(InfoHash infoHash)
        {
            Asked++;
            PeersFound?.Invoke(this, new PeersFoundEventArgs(infoHash, []));
        }

        public Task<ReadOnlyMemory<byte>> SaveNodesAsync() => throw new NotSupportedException();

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
}
