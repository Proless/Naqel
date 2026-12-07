using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using MonoTorrent;
using MonoTorrent.Client;

namespace Naqel.BitTorrent.Plugin.Tests;

/// <summary>
/// A swarm of the tests' own on the loopback address: a file, a torrent of it announcing to a tracker of the tests'
/// own, and a seed that has the file. The tracker tells every peer about the seed and the peers that announced to it,
/// and serves the torrent file too, so nothing leaves the machine.
/// </summary>
internal sealed class Swarm : IAsyncDisposable
{
    private const int PieceLength = 16 * 1024;

    private readonly HttpListener _tracker = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly ClientEngine _seed;
    private readonly int _seedPort;
    private readonly string _directory;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> _announced = new();
    private volatile bool _seeding = true;
    private Task? _answering;

    private Swarm(string directory, byte[] content)
    {
        Content = content;
        _directory = directory;
        Directory.CreateDirectory(Path.Combine(directory, "seed"));
        File.WriteAllBytes(Path.Combine(directory, "seed", FileName), content);

        var trackerPort = FreePort();
        _tracker.Prefixes.Add($"http://127.0.0.1:{trackerPort}/");
        TorrentLink = new Uri($"http://127.0.0.1:{trackerPort}/{FileName}.torrent");
        TorrentFile = Path.Combine(directory, FileName + ".torrent");
        File.WriteAllBytes(TorrentFile, TorrentOf(FileName, content, new Uri($"http://127.0.0.1:{trackerPort}/announce")));

        _seedPort = FreePort();
        _seed = new ClientEngine(new EngineSettingsBuilder
        {
            CacheDirectory = Path.Combine(directory, "seed-cache"),
            AllowPortForwarding = false,
            AllowLocalPeerDiscovery = false,
            AutoSaveLoadDhtCache = false,
            DhtEndPoint = null,
            ListenEndPoints = new Dictionary<string, IPEndPoint> { ["ipv4"] = new(IPAddress.Loopback, _seedPort) }
        }.ToSettings());
    }

    /// <summary>The file's name, in the torrent and on disk.</summary>
    public const string FileName = "hello.bin";

    /// <summary>What the file holds.</summary>
    public byte[] Content { get; }

    /// <summary>The torrent file, on disk.</summary>
    public string TorrentFile { get; }

    /// <summary>The torrent file, to download over HTTP.</summary>
    public Uri TorrentLink { get; }

    /// <summary>
    /// Starts a swarm in <paramref name="directory"/> for a file of <paramref name="length"/> random bytes, with its seed
    /// seeding.
    /// </summary>
    public static async Task<Swarm> StartAsync(string directory, int length = 1024 * 1024)
    {
        var swarm = new Swarm(directory, RandomNumberGenerator.GetBytes(length));
        swarm._tracker.Start();
        swarm._answering = Task.Run(swarm.AnswerAsync);
        var torrent = await Torrent.LoadAsync(swarm.TorrentFile);
        var manager = await swarm._seed.AddAsync(torrent, Path.Combine(directory, "seed"));
        await manager.StartAsync();
        // A peer that connects while the seed still checks its file is turned away, and doesn't try again for a while
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (manager.State != TorrentState.Seeding)
        {
            await Task.Delay(20, timeout.Token);
        }
        return swarm;
    }

    /// <summary>A port nothing on this machine listens on now.</summary>
    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }


    /// <summary>Stops the seed, so the swarm's other peers are all there is to download from.</summary>
    public async Task StopSeedAsync()
    {
        _seeding = false;
        await _seed.StopAllAsync();
    }

    /// <summary>
    /// Downloads the file as another peer of the swarm, from whoever has it, and gives what it downloaded.
    /// </summary>
    public async Task<byte[]> FetchAsync()
    {
        var directory = Path.Combine(_directory, "other");
        using var other = new ClientEngine(new EngineSettingsBuilder
        {
            CacheDirectory = Path.Combine(_directory, "other-cache"),
            AllowPortForwarding = false,
            AllowLocalPeerDiscovery = false,
            AutoSaveLoadDhtCache = false,
            DhtEndPoint = null,
            ListenEndPoints = new Dictionary<string, IPEndPoint> { ["ipv4"] = new(IPAddress.Loopback, FreePort()) }
        }.ToSettings());
        var manager = await other.AddAsync(await Torrent.LoadAsync(TorrentFile), directory);
        await manager.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        while (!manager.Complete)
        {
            await Task.Delay(20, timeout.Token);
        }
        await other.StopAllAsync();
        return await File.ReadAllBytesAsync(Path.Combine(directory, FileName));
    }

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync();
        _tracker.Stop();
        if (_answering != null)
        {
            await _answering;
        }
        await _seed.StopAllAsync();
        _seed.Dispose();
        _tracker.Close();
        _stopping.Dispose();
    }

    // Every announce learns of the seed, while it seeds, and the others that announced, in the compact form: four bytes
    // of address, two of port
    private async Task AnswerAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _tracker.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }
            if (context.Request.Url?.AbsolutePath.EndsWith(".torrent", StringComparison.Ordinal) == true)
            {
                var torrent = await File.ReadAllBytesAsync(TorrentFile);
                context.Response.ContentType = "application/x-bittorrent";
                context.Response.ContentLength64 = torrent.Length;
                await context.Response.OutputStream.WriteAsync(torrent);
                context.Response.Close();
                continue;
            }
            if (int.TryParse(context.Request.QueryString["port"], out var port))
            {
                if (context.Request.QueryString["event"] == "stopped")
                {
                    _announced.TryRemove(port, out _);
                }
                else
                {
                    _announced[port] = true;
                }
            }
            var ports = _announced.Keys.Where(known => known != _seedPort).Concat(_seeding ? [_seedPort] : []).ToList();
            var peers = ports.SelectMany(known => new byte[] { 127, 0, 0, 1, (byte)(known >> 8), (byte)known }).ToArray();
            var answer = Concat(Encoding.ASCII.GetBytes($"d8:intervali5e5:peers{peers.Length}:"), peers, "e"u8.ToArray());
            context.Response.ContentType = "text/plain";
            await context.Response.OutputStream.WriteAsync(answer);
            context.Response.Close();
        }
    }

    // A single-file torrent, its dictionaries' keys in order as bencoding wants them
    private static byte[] TorrentOf(string name, byte[] content, Uri announce)
    {
        var pieces = new List<byte>();
        for (var offset = 0; offset < content.Length; offset += PieceLength)
        {
            pieces.AddRange(SHA1.HashData(content.AsSpan(offset, Math.Min(PieceLength, content.Length - offset))));
        }
        var info = Concat(
            Encoding.ASCII.GetBytes($"d6:lengthi{content.Length}e4:name{name.Length}:{name}12:piece lengthi{PieceLength}e6:pieces{pieces.Count}:"),
            [.. pieces],
            "e"u8.ToArray());
        var url = announce.AbsoluteUri;
        return Concat(Encoding.ASCII.GetBytes($"d8:announce{url.Length}:{url}4:info"), info, "e"u8.ToArray());
    }

    private static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(part => part)];
}
