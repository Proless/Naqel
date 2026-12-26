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
    private const int PieceLength = 16 * 1024;

    private readonly HttpListener _tracker = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly TaskCompletionSource _stopAnnounced = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _stopsAnswered = Task.CompletedTask;
    private readonly ClientEngine _seed;
    private readonly int _seedPort;
    private readonly string _directory;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> _announced = new();
    private volatile bool _seeding = true;
    private Task? _answering;

    private Swarm(string directory, byte[] content, IReadOnlyList<(string Path, byte[] Content)>? files)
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

        var trackerPort = FreePort();
        _tracker.Prefixes.Add($"http://127.0.0.1:{trackerPort}/");
        TorrentLink = new Uri($"http://127.0.0.1:{trackerPort}/{FileName}.torrent");
        TorrentFile = Path.Combine(directory, FileName + ".torrent");
        Announce = new Uri($"http://127.0.0.1:{trackerPort}/announce");
        var torrent = files == null ? TorrentOf(FileName, content, Announce) : TorrentOf(FolderName, files, Announce);
        File.WriteAllBytes(TorrentFile, torrent);
        InfoHash = Convert.ToHexStringLower(SHA1.HashData(InfoOf(torrent)));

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

    private static async Task<Swarm> StartAsync(Swarm swarm, string directory)
    {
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
    public async Task<byte[]> FetchAsync() => await File.ReadAllBytesAsync(Path.Combine(await FetchTorrentAsync(), FileName));

    /// <summary>As <see cref="FetchAsync"/>, a torrent of several files, each as it was downloaded.</summary>
    public async Task<IReadOnlyList<byte[]>> FetchFilesAsync()
    {
        var folder = Path.Combine(await FetchTorrentAsync(), FolderName);
        return [.. Files.Select(file => File.ReadAllBytes(Path.Combine(folder, file.Path)))];
    }

    private async Task<string> FetchTorrentAsync()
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
    private static byte[] TorrentOf(string name, byte[] content, Uri announce) =>
        Wrapped(announce, Concat(
            Encoding.ASCII.GetBytes($"d6:lengthi{content.Length}e4:name{name.Length}:{name}12:piece lengthi{PieceLength}e"),
            PiecesOf(content),
            "e"u8.ToArray()));

    // A torrent of a folder of files, their pieces over all of them in order
    private static byte[] TorrentOf(string name, IReadOnlyList<(string Path, byte[] Content)> files, Uri announce)
    {
        var list = files.Select(file => Concat(
            Encoding.ASCII.GetBytes($"d6:lengthi{file.Content.Length}e4:pathl"),
            [.. file.Path.Split('/').SelectMany(part => Encoding.UTF8.GetBytes($"{Encoding.UTF8.GetByteCount(part)}:{part}"))],
            "ee"u8.ToArray()));
        return Wrapped(announce, Concat(
            "d5:filesl"u8.ToArray(),
            [.. list.SelectMany(file => file)],
            Encoding.ASCII.GetBytes($"e4:name{name.Length}:{name}12:piece lengthi{PieceLength}e"),
            PiecesOf([.. files.SelectMany(file => file.Content)]),
            "e"u8.ToArray()));
    }

    private static byte[] PiecesOf(byte[] content)
    {
        var pieces = new List<byte>();
        for (var offset = 0; offset < content.Length; offset += PieceLength)
        {
            pieces.AddRange(SHA1.HashData(content.AsSpan(offset, Math.Min(PieceLength, content.Length - offset))));
        }
        return Concat(Encoding.ASCII.GetBytes($"6:pieces{pieces.Count}:"), [.. pieces]);
    }

    private static byte[] Wrapped(Uri announce, byte[] info)
    {
        var url = announce.AbsoluteUri;
        return Concat(Encoding.ASCII.GetBytes($"d8:announce{url.Length}:{url}4:info"), info, "e"u8.ToArray());
    }

    // The info dictionary of a torrent Wrapped made: all after its announce, but its closing e
    private static byte[] InfoOf(byte[] torrent)
    {
        var start = Encoding.ASCII.GetString(torrent).IndexOf("4:info", StringComparison.Ordinal) + "4:info".Length;
        return torrent[start..^1];
    }

    private static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(part => part)];
}
