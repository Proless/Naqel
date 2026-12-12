using System.Collections.Concurrent;
using System.Net;
using MonoTorrent;
using MonoTorrent.Client;
using Naqel.Plugins;

namespace Naqel.BitTorrent.Plugin;

/// <summary>
/// BitTorrent on MonoTorrent (ADR-0023): <c>magnet:</c> links, and <c>.torrent</c> files on this computer or in a folder
/// location, saved into folder locations only, as BitTorrent reads and writes its files at random. A job is one torrent,
/// whose id is its info hash; it seeds after its content is complete, until it has uploaded its share, then completes.
/// </summary>
/// <remarks>
/// MonoTorrent keeps what it needs to continue a torrent, its fast-resume data and a magnet link's metadata, in the
/// engine's folder, where a <c>.torrent</c> file's content is kept too, so a job continues after a restart even when
/// its file is gone.
/// </remarks>
public sealed class BitTorrentEngine : ITransferEngine
{
    /// <summary>The engine's name, kept with each of its jobs.</summary>
    public const string EngineName = "bittorrent";

    /// <summary>How often running torrents report their progress.</summary>
    public static readonly TimeSpan ReportInterval = TimeSpan.FromSeconds(1);

    private readonly BitTorrentOptions _options;
    private readonly string _directory;
    private readonly ConcurrentDictionary<string, TorrentJob> _jobs = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stopping = new();
    private ClientEngine? _engine;
    private IEngineHost? _host;
    private Task? _reporting;

    /// <summary>
    /// An engine that keeps its state in <paramref name="directory"/>.
    /// </summary>
    /// <param name="options">The port, the network features and the seed ratio</param>
    /// <param name="directory">Where the engine keeps fast-resume data, magnet metadata and torrent files</param>
    public BitTorrentEngine(BitTorrentOptions options, string directory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _options = options;
        _directory = directory;
    }

    /// <inheritdoc />
    public string Name => EngineName;

    /// <inheritdoc />
    public string Title => "BitTorrent";

    /// <inheritdoc />
    public EngineCapabilities Capabilities { get; } = new() { Pause = true, JobLimits = true, EngineLimits = true, DeleteData = true, Seeding = true };

    /// <inheritdoc />
    /// <remarks>How fast it transfers, its port, and the DHT's nodes while it's on.</remarks>
    public IReadOnlyList<EngineFact> Facts
    {
        get
        {
            if (_engine is not { } engine)
            {
                return [];
            }
            return
            [
                EngineFact.NumberOf("download", "Downloading", FactKind.Rate, engine.TotalDownloadRate),
                EngineFact.NumberOf("upload", "Uploading", FactKind.Rate, engine.TotalUploadRate),
                EngineFact.TextOf("port", "Port", _options.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                _options.Dht
                    ? EngineFact.NumberOf("dht", "DHT nodes", FactKind.Count, engine.Dht.NodeCount)
                    : EngineFact.TextOf("dht", "DHT nodes", "Off")
            ];
        }
    }

    /// <summary>The options it runs with.</summary>
    public BitTorrentOptions Options => _options;

    internal IEngineHost Host => _host ?? throw new InvalidOperationException("The engine hasn't started");

    private ClientEngine Engine => _engine ?? throw new InvalidOperationException("The engine hasn't started");

    /// <inheritdoc />
    public bool CanHandle(Uri reference) =>
        reference is { IsAbsoluteUri: true }
        && (string.Equals(reference.Scheme, "magnet", StringComparison.OrdinalIgnoreCase)
            || reference.AbsolutePath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) && (reference.IsFile || reference.Scheme == "location"));

    /// <inheritdoc />
    public string? CannotSaveTo(Uri destination) =>
        _host?.LocalPath(destination) == null
            ? "BitTorrent saves only into folder locations, or a folder of this computer in the desktop app, as it reads and writes its files at random"
            : null;

    /// <inheritdoc />
    public Task StartAsync(IEngineHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        Directory.CreateDirectory(TorrentsDirectory);
        var any = new IPEndPoint(IPAddress.Any, _options.Port);
        var settings = new EngineSettingsBuilder
        {
            CacheDirectory = Path.Combine(_directory, "cache"),
            AutoSaveLoadFastResume = true,
            AutoSaveLoadMagnetLinkMetadata = true,
            AutoSaveLoadDhtCache = _options.Dht,
            AllowPortForwarding = _options.PortForwarding,
            AllowLocalPeerDiscovery = _options.LocalPeerDiscovery,
            ListenEndPoints = new Dictionary<string, IPEndPoint> { ["ipv4"] = any },
            DhtEndPoint = _options.Dht ? any : null,
        }.ToSettings();
        _engine = new ClientEngine(settings);
        _reporting = Task.Run(ReportAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<IEngineJob> AddAsync(JobRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var savePath = SavePathOf(request);
        TorrentManager manager;
        if (IsMagnet(request.Reference))
        {
            var magnet = MagnetOf(request.Reference);
            manager = await AddToEngineAsync(() => Engine.AddAsync(magnet, savePath, SettingsOf(request.Limits))).ConfigureAwait(false);
        }
        else
        {
            var torrent = await LoadAsync(request.Reference, cancellationToken).ConfigureAwait(false);
            manager = await AddToEngineAsync(() => Engine.AddAsync(torrent.Torrent, savePath, SettingsOf(request.Limits))).ConfigureAwait(false);
            await File.WriteAllBytesAsync(TorrentFileOf(IdOf(manager)), torrent.Content, cancellationToken).ConfigureAwait(false);
        }

        var job = new TorrentJob(this, request, manager, uploadedBefore: 0);
        _jobs[job.Id] = job;
        await manager.StartAsync().ConfigureAwait(false);
        job.Report();
        return job;
    }

    /// <inheritdoc />
    public async Task<IEngineJob?> AttachAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(engineJobId);
        if (_jobs.TryGetValue(engineJobId, out var known))
        {
            return known;
        }
        if (Host.LocalPath(request.Destination) is not { } savePath)
        {
            return null;
        }

        // A torrent file's content was kept when the job was added; a magnet link's metadata, once fetched, MonoTorrent keeps
        TorrentManager manager;
        var file = TorrentFileOf(engineJobId);
        if (File.Exists(file))
        {
            var torrent = await Torrent.LoadAsync(file).ConfigureAwait(false);
            manager = await AddToEngineAsync(() => Engine.AddAsync(torrent, savePath, SettingsOf(request.Limits))).ConfigureAwait(false);
        }
        else if (IsMagnet(request.Reference) && MagnetLink.TryParse(request.Reference.OriginalString, out var magnet))
        {
            manager = await AddToEngineAsync(() => Engine.AddAsync(magnet, savePath, SettingsOf(request.Limits))).ConfigureAwait(false);
        }
        else
        {
            return null;
        }

        var uploaded = long.TryParse(await Host.State.GetAsync(request.JobId, TorrentJob.UploadedKey, cancellationToken).ConfigureAwait(false), out var bytes) ? bytes : 0;
        var job = new TorrentJob(this, request, manager, uploaded);
        _jobs[job.Id] = job;
        job.Report();
        return job;
    }

    /// <inheritdoc />
    public async Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var settings = new EngineSettingsBuilder(Engine.Settings) { MaximumDownloadRate = RateOf(limits.MaxBytesPerSecond) }.ToSettings();
        await Engine.UpdateSettingsAsync(settings).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        if (_reporting != null)
        {
            await _reporting.ConfigureAwait(false);
        }
        foreach (var job in _jobs.Values)
        {
            await job.StopTorrentAsync().ConfigureAwait(false);
            await job.KeepUploadedAsync(CancellationToken.None).ConfigureAwait(false);
            job.Dispose();
        }
        _engine?.Dispose();
        _stopping.Dispose();
    }

    /// <summary>Takes a torrent out of the engine, with its files or without, and forgets it.</summary>
    internal async Task RemoveAsync(TorrentJob job, bool deleteData)
    {
        _jobs.TryRemove(job.Id, out _);
        await job.StopTorrentAsync().ConfigureAwait(false);
        await Engine.RemoveAsync(job.Manager, deleteData ? RemoveMode.CacheDataAndDownloadedData : RemoveMode.CacheDataOnly).ConfigureAwait(false);
        File.Delete(TorrentFileOf(job.Id));
        job.Dispose();
    }

    internal static TorrentSettings SettingsOf(JobLimits limits)
    {
        var builder = new TorrentSettingsBuilder { MaximumDownloadRate = RateOf(limits.MaxBytesPerSecond) };
        if (limits.MaxConnections is int connections)
        {
            builder.MaximumConnections = connections;
        }
        return builder.ToSettings();
    }

    internal static string IdOf(TorrentManager manager) => manager.InfoHashes.V1OrV2.ToHex().ToLowerInvariant();

    // MonoTorrent's rates are ints, with 0 for no limit, as Naqel's
    private static int RateOf(long bytesPerSecond) => (int)Math.Min(bytesPerSecond, int.MaxValue);

    private string TorrentsDirectory => Path.Combine(_directory, "torrents");

    private string TorrentFileOf(string id) => Path.Combine(TorrentsDirectory, id + ".torrent");

    private static bool IsMagnet(Uri reference) => string.Equals(reference.Scheme, "magnet", StringComparison.OrdinalIgnoreCase);

    private string SavePathOf(JobRequest request) =>
        Host.LocalPath(request.Destination) ?? throw new ArgumentException(CannotSaveTo(request.Destination), nameof(request));

    private static MagnetLink MagnetOf(Uri reference) =>
        MagnetLink.TryParse(reference.OriginalString, out var magnet)
            ? magnet
            : throw new TransferException($"{reference} isn't a magnet link with an info hash", TransferErrorKind.Protocol, side: TransferSide.Source);

    private async Task<(Torrent Torrent, byte[] Content)> LoadAsync(Uri reference, CancellationToken cancellationToken)
    {
        var path = Host.LocalPath(reference)
            ?? throw new TransferException($"BitTorrent reads torrent files only on this computer or in folder locations, not {reference}", TransferErrorKind.Unsupported, side: TransferSide.Source);
        byte[] content;
        try
        {
            content = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new TransferException($"There's no torrent file {reference}", TransferErrorKind.NotFound, side: TransferSide.Source, innerException: ex);
        }
        try
        {
            return (Torrent.Load(content), content);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new TransferException($"{reference} isn't a torrent file: {ex.Message}", TransferErrorKind.Protocol, side: TransferSide.Source, innerException: ex);
        }
    }

    // A torrent the engine has already is a job already
    private static async Task<TorrentManager> AddToEngineAsync(Func<Task<TorrentManager>> add)
    {
        try
        {
            return await add().ConfigureAwait(false);
        }
        catch (TorrentException ex)
        {
            throw new InvalidOperationException($"This torrent is a transfer already: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Reports a job's progress and completes it once it has seeded enough. A torrent that fails to stop is tried again
    /// on the next tick, and one job's failure never stops the others' reports.
    /// </summary>
    internal async Task TickAsync(TorrentJob job)
    {
        try
        {
            await job.TickAsync(_stopping.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_stopping.IsCancellationRequested)
        {
            // MonoTorrent's own failures show in the job's state and error, which the next report carries
        }
    }

    // Running torrents report as they go; a state change reports at once (TorrentJob)
    private async Task ReportAsync()
    {
        using var timer = new PeriodicTimer(ReportInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(_stopping.Token).ConfigureAwait(false))
            {
                foreach (var job in _jobs.Values)
                {
                    await TickAsync(job).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
        }
    }
}
