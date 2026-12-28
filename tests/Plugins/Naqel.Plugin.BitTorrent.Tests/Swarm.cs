using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using MonoTorrent;
using MonoTorrent.Client;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// A swarm of the tests' own on the loopback address: a file, or a folder of files, a torrent of it announcing to a
/// tracker of the tests' own, and a seed that has it. The tracker tells every peer about the seed and the peers that announced to it,
/// and serves the torrent file too, so nothing leaves the machine.
/// </summary>
internal sealed class Swarm : IAsyncDisposable
{
    private const int UsualPieceLength = 16 * 1024;

    private readonly HttpListener _tracker;
    private readonly CancellationTokenSource _stopping = new();
    private readonly TaskCompletionSource _stopAnnounced = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _stopsAnswered = Task.CompletedTask;
    private readonly ClientEngine _seed;
    private TorrentManager? _seedManager;
    private int _seedPort;
    private int _connections;
    private readonly string _directory;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> _announced = new();
    private volatile bool _seeding = true;
    private Task? _answering;

    private Swarm(string directory, byte[] content, IReadOnlyList<(string Path, byte[] Content)>? files, int pieceLength = UsualPieceLength, TorrentType type = TorrentType.V1Only)
    {
        Content = content;
        Files = files ?? [];
        _directory = directory;
        Directory.CreateDirectory(Path.Combine(directory, "seed"));
        foreach (var (path, bytes) in files?.Select(file => (Path.Combine(FolderName, file.Path), file.Content)) ?? [(FileName, content)])
        {
            var saved = Path.Combine(directory, "seed", path);
            Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
            File.WriteAllBytes(saved, bytes);
        }

        (_tracker, var trackerPort) = StartTracker();
        TorrentLink = new Uri($"http://127.0.0.1:{trackerPort}/{FileName}.torrent");
        TorrentFile = Path.Combine(directory, FileName + ".torrent");
        Announce = new Uri($"http://127.0.0.1:{trackerPort}/announce");
        var torrent = type != TorrentType.V1Only ? TorrentOf(Path.Combine(directory, "seed", FolderName), type, pieceLength, Announce)
            : files == null ? TorrentOf(FileName, content, pieceLength, Announce)
            : TorrentOf(FolderName, files, pieceLength, Announce);
        File.WriteAllBytes(TorrentFile, torrent);
        InfoHash = Torrent.Load(torrent).InfoHashes.V1OrV2.ToHex().ToLowerInvariant();

        _seed = new ClientEngine(new EngineSettingsBuilder
        {
            CacheDirectory = Path.Combine(directory, "seed-cache"),
            AllowPortForwarding = false,
            AllowLocalPeerDiscovery = false,
            // Two saves of it can meet as the torrent ends, and Windows refuses the second
            AutoSaveLoadFastResume = false,
            AutoSaveLoadDhtCache = false,
            DhtEndPoint = null,
            ListenEndPoints = AnyPort
        }.ToSettings());
    }

    // The system picks it as the peer starts to listen: MonoTorrent says nothing of a port someone took meanwhile, and nobody reaches it then
    private static Dictionary<string, IPEndPoint> AnyPort => new() { ["ipv4"] = new(IPAddress.Loopback, 0) };

    /// <summary>The file's name, in the torrent and on disk.</summary>
    public const string FileName = "hello.bin";

    /// <summary>The folder's name, in a torrent of several files.</summary>
    public const string FolderName = "album";

    /// <summary>What the file holds.</summary>
    public byte[] Content { get; }

    /// <summary>A torrent of several files' files, by their paths in its folder, or none.</summary>
    public IReadOnlyList<(string Path, byte[] Content)> Files { get; }

    /// <summary>The tracker's address.</summary>
    public Uri Announce { get; }

    /// <summary>The torrent's info hash, in hex.</summary>
    public string InfoHash { get; }

    /// <summary>A magnet link to the torrent, announcing to the tracker.</summary>
    public Uri MagnetLink => new($"magnet:?xt=urn:btih:{InfoHash}&tr={Uri.EscapeDataString(Announce.AbsoluteUri)}");

    /// <summary>The torrent file, on disk.</summary>
    public string TorrentFile { get; }

    /// <summary>The torrent file, to download over HTTP.</summary>
    public Uri TorrentLink { get; }

    /// <summary>
    /// Starts a swarm in <paramref name="directory"/> for a file of <paramref name="length"/> random bytes, with its seed
    /// seeding.
    /// </summary>
    public static Task<Swarm> StartAsync(string directory, int length = 1024 * 1024) =>
        StartAsync(new Swarm(directory, RandomNumberGenerator.GetBytes(length), files: null), directory);

    /// <summary>
    /// Starts a swarm in <paramref name="directory"/> for a folder of files of the lengths given, by their paths in it,
    /// with its seed seeding.
    /// </summary>
    public static Task<Swarm> StartAsync(string directory, params (string Path, int Length)[] files) =>
        StartAsync(new Swarm(directory, [], [.. files.Select(file => (file.Path, RandomNumberGenerator.GetBytes(file.Length)))]), directory);

    /// <summary>
    /// Starts a swarm in <paramref name="directory"/> for a folder of files as they're given, in pieces of
    /// <paramref name="pieceLength"/>, which several files can share, with its seed seeding.
    /// </summary>
    public static Task<Swarm> StartAsync(string directory, int pieceLength, TorrentType type, params (string Path, int Length)[] files) =>
        StartAsync(new Swarm(directory, [], [.. files.Select(file => (file.Path, RandomNumberGenerator.GetBytes(file.Length)))], pieceLength, type), directory);

    private static async Task<Swarm> StartAsync(Swarm swarm, string directory)
    {
        swarm._answering = Task.Run(swarm.AnswerAsync);
        var torrent = await Torrent.LoadAsync(swarm.TorrentFile);
        var manager = swarm._seedManager = await swarm._seed.AddAsync(torrent, Path.Combine(directory, "seed"));
        manager.PeerConnected += (_, _) => Interlocked.Increment(ref swarm._connections);
        await manager.StartAsync();
        // A peer that connects while the seed still checks its file is turned away, and doesn't try again for a while; and
        // which port it has only the tracker learns
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (manager.State != TorrentState.Seeding || swarm._announced.IsEmpty)
        {
            await Task.Delay(20, timeout.Token);
        }
        swarm._seedPort = swarm._announced.Keys.Single();
        return swarm;
    }

    /// <summary>How many bytes of the torrent's content the seed has sent.</summary>
    public long Sent => _seedManager!.Monitor.DataBytesSent;

    /// <summary>How often a peer connected to the seed, or it to one: what was on its way as one broke off is sent again.</summary>
    public int Connections => Volatile.Read(ref _connections);

    // It can't have the system pick its port, so it tries another where someone took the one that was free
    private static (HttpListener Tracker, int Port) StartTracker()
    {
        for (var attempts = 1; ; attempts++)
        {
            var port = FreePort();
            var tracker = new HttpListener { Prefixes = { $"http://127.0.0.1:{port}/" } };
            try
            {
                tracker.Start();
                return (tracker, port);
            }
            catch (HttpListenerException) when (attempts < 10)
            {
                tracker.Close();
            }
        }
    }

    /// <summary>A port nothing on this machine listens on now, which another program may take before it's used.</summary>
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
    public async Task<byte[]> FetchAsync() => await File.ReadAllBytesAsync(Path.Combine(await FetchTorrentAsync(), FileName));

    /// <summary>As <see cref="FetchAsync"/>, a torrent of several files, each as it was downloaded, in the order of <see cref="Files"/>.</summary>
    public async Task<IReadOnlyList<byte[]>> FetchFilesAsync(CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(await FetchTorrentAsync(cancellationToken), FolderName);
        return [.. Files.Select(file => File.ReadAllBytes(Path.Combine(folder, file.Path)))];
    }

    /// <summary>Downloads some pieces of the torrent as another peer of the swarm, from whoever has them.</summary>
    public Task FetchPiecesAsync(IReadOnlyCollection<int> pieces, CancellationToken cancellationToken) =>
        FetchTorrentAsync(cancellationToken, manager => pieces.All(piece => manager.Bitfield[piece]));

    private async Task<string> FetchTorrentAsync(CancellationToken cancellationToken = default, Func<TorrentManager, bool>? enough = null)
    {
        var directory = Path.Combine(_directory, "other");
        using var other = new ClientEngine(new EngineSettingsBuilder
        {
            CacheDirectory = Path.Combine(_directory, "other-cache"),
            AllowPortForwarding = false,
            AllowLocalPeerDiscovery = false,
            // Two saves of it can meet as the torrent ends, and Windows refuses the second
            AutoSaveLoadFastResume = false,
            AutoSaveLoadDhtCache = false,
            DhtEndPoint = null,
            ListenEndPoints = AnyPort
        }.ToSettings());
        var manager = await other.AddAsync(await Torrent.LoadAsync(TorrentFile), directory);
        await manager.StartAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (enough != null ? !enough(manager) : !manager.Complete)
        {
            await Task.Delay(20, timeout.Token);
        }
        await other.StopAllAsync();
        return directory;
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

    /// <summary>Has the tracker answer no torrent that stops until it's told to, so it's stopping for as long.</summary>
    /// <returns>What completes once one says it stops, and what has the tracker answer it.</returns>
    public (Task Stopping, Action Answer) HoldStops()
    {
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _stopsAnswered = answer.Task;
        return (_stopAnnounced.Task, () => answer.TrySetResult());
    }

    private async Task AnswerAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            try
            {
                await AnswerAsync(await _tracker.GetContextAsync());
            }
            // Stopping ends the wait for a request, and an answer on its way
            catch (Exception ex) when (_stopping.IsCancellationRequested && ex is HttpListenerException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                return;
            }
        }
    }

    // Every announce learns of the seed, while it seeds, and the others that announced, in the compact form: four bytes
    // of address, two of port
    private async Task AnswerAsync(HttpListenerContext context)
    {
        if (context.Request.Url?.AbsolutePath.EndsWith(".torrent", StringComparison.Ordinal) == true)
        {
            var torrent = await File.ReadAllBytesAsync(TorrentFile);
            context.Response.ContentType = "application/x-bittorrent";
            context.Response.ContentLength64 = torrent.Length;
            await context.Response.OutputStream.WriteAsync(torrent);
            context.Response.Close();
            return;
        }
        if (int.TryParse(context.Request.QueryString["port"], out var port))
        {
            if (context.Request.QueryString["event"] == "stopped")
            {
                _announced.TryRemove(port, out _);
                _stopAnnounced.TrySetResult();
                await _stopsAnswered.WaitAsync(_stopping.Token);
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

    // A single-file torrent, its dictionaries' keys in order as bencoding wants them
    private static byte[] TorrentOf(string name, byte[] content, int pieceLength, Uri announce) =>
        Wrapped(announce, Concat(
            Encoding.ASCII.GetBytes($"d6:lengthi{content.Length}e4:name{name.Length}:{name}12:piece lengthi{pieceLength}e"),
            PiecesOf(content, pieceLength),
            "e"u8.ToArray()));

    // A torrent of a folder with version 2's hashes, as MonoTorrent makes it
    private static byte[] TorrentOf(string folder, TorrentType type, int pieceLength, Uri announce)
    {
        var creator = new TorrentCreator(type) { PieceLength = pieceLength, Announce = announce.AbsoluteUri };
        return creator.Create(new TorrentFileSource(folder)).Encode();
    }

    /// <summary>A torrent of a folder of files, their pieces over all of them in order.</summary>
    public static byte[] TorrentOf(string name, IReadOnlyList<(string Path, byte[] Content)> files, int pieceLength, Uri announce)
    {
        var list = files.Select(file => Concat(
            Encoding.ASCII.GetBytes($"d6:lengthi{file.Content.Length}e4:pathl"),
            [.. file.Path.Split('/').SelectMany(part => Encoding.UTF8.GetBytes($"{Encoding.UTF8.GetByteCount(part)}:{part}"))],
            "ee"u8.ToArray()));
        return Wrapped(announce, Concat(
            "d5:filesl"u8.ToArray(),
            [.. list.SelectMany(file => file)],
            Encoding.ASCII.GetBytes($"e4:name{name.Length}:{name}12:piece lengthi{pieceLength}e"),
            PiecesOf([.. files.SelectMany(file => file.Content)], pieceLength),
            "e"u8.ToArray()));
    }

    private static byte[] PiecesOf(byte[] content, int pieceLength)
    {
        var pieces = new List<byte>();
        for (var offset = 0; offset < content.Length; offset += pieceLength)
        {
            pieces.AddRange(SHA1.HashData(content.AsSpan(offset, Math.Min(pieceLength, content.Length - offset))));
        }
        return Concat(Encoding.ASCII.GetBytes($"6:pieces{pieces.Count}:"), [.. pieces]);
    }

    private static byte[] Wrapped(Uri announce, byte[] info)
    {
        var url = announce.AbsoluteUri;
        return Concat(Encoding.ASCII.GetBytes($"d8:announce{url.Length}:{url}4:info"), info, "e"u8.ToArray());
    }

    private static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(part => part)];
}
