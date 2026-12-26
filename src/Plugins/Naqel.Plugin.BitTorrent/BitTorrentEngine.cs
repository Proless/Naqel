using System.Collections.Concurrent;
using System.Net;
using MonoTorrent;
using MonoTorrent.Client;
using MonoTorrent.Dht;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// BitTorrent on MonoTorrent: <c>magnet:</c> links, and <c>.torrent</c> files on this computer or in any
/// location, saved into folders only, as MonoTorrent writes its files itself. A job is one torrent,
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

    // The metadata of the magnet links looked at most lately, kept to add them with, by info hash
    private const int MostMetadataKept = 16;

    // More than any torrent file has, so that another file named as one isn't read into memory
    private const int MostTorrentBytes = 50_000_000;

    private readonly string _directory;
    private readonly ConcurrentDictionary<string, TorrentJob> _jobs = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stopping = new();
    private readonly Func<IDhtEngine> _createDht;
    // MonoTorrent's settings are changed one after another, each from those before
    private readonly SemaphoreSlim _changing = new(1, 1);
    private volatile BitTorrentOptions _options;
    private ClientEngine? _engine;
    private IEngineHost? _host;
    private Task? _reporting;
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]?>>> _metadata = new(StringComparer.Ordinal);

    /// <summary>
    /// An engine that keeps its state in <paramref name="directory"/>.
    /// </summary>
    /// <param name="options">The port, the network features and the seed ratio, until others apply (<see cref="ApplyAsync"/>)</param>
    /// <param name="directory">Where the engine keeps fast-resume data, magnet metadata and torrent files</param>
    /// <param name="createDht">Makes the DHT; MonoTorrent's, unless a test has its own</param>
    public BitTorrentEngine(BitTorrentOptions options, string directory, Func<IDhtEngine>? createDht = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _options = options;
        _directory = directory;
        _createDht = createDht ?? Factories.Default.CreateDht;
    }

    /// <inheritdoc />
    public string Name => EngineName;

    /// <inheritdoc />
    public string Title => "BitTorrent";

    /// <inheritdoc />
    public EngineCapabilities Capabilities { get; } = new() { Pause = true, JobLimits = true, EngineLimits = true, DeleteData = true, Seeding = true, JobViews = true };

    /// <inheritdoc />
    /// <remarks>How it runs: its port, and the DHT's nodes while it's on.</remarks>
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
                EngineFact.TextOf("port", "Port", _options.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                _options.Dht
                    ? EngineFact.NumberOf("dht", "DHT nodes", FactKind.Count, engine.Dht.NodeCount)
                    : EngineFact.TextOf("dht", "DHT nodes", "Off")
            ];
        }
    }

    /// <inheritdoc />
    /// <remarks>The files of a torrent to download (<see cref="InspectAsync"/> offers them), all of them where none is chosen.</remarks>
    public IReadOnlyList<SettingDefinition> JobSettings { get; } = [new(TorrentFiles.Setting, "Files", SettingKind.Choice) { Multiple = true }];

    /// <summary>The options it runs with (<see cref="ApplyAsync"/>).</summary>
    public BitTorrentOptions Options => _options;

    internal IEngineHost Host => _host ?? throw new InvalidOperationException("The engine hasn't started");

    private ClientEngine Engine => _engine ?? throw new InvalidOperationException("The engine hasn't started");

    /// <inheritdoc />
    public bool CanHandle(Uri reference) =>
        reference is { IsAbsoluteUri: true }
        && (string.Equals(reference.Scheme, "magnet", StringComparison.OrdinalIgnoreCase)
            || reference.AbsolutePath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) && (reference.IsFile || reference.Scheme == "location"));

    /// <inheritdoc />
    /// <remarks>A torrent's pieces come in any order.</remarks>
    public StorageNeeds Needs => StorageNeeds.RandomAccess;

    /// <inheritdoc />
    /// <remarks>
    /// A torrent's name, size and files, to choose those to download; a magnet link's once a peer has sent what the
    /// torrent holds, kept to add it with, or else what the link says, with a notice that all of it will be downloaded.
    /// </remarks>
    public async Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!IsMagnet(reference))
        {
            return TorrentFiles.ViewOf((await LoadAsync(reference, cancellationToken).ConfigureAwait(false)).Torrent, JobSettings);
        }
        var magnet = MagnetOf(reference);
        // One that's a transfer already says what it holds, but can't be added again
        if (_jobs.TryGetValue(IdOf(magnet), out var job) && job.Manager.Torrent is { } torrent)
        {
            return TorrentFiles.ViewOf(torrent, JobSettings);
        }
        if (await MetadataAsync(magnet).WaitAsync(cancellationToken).ConfigureAwait(false) is { } metadata)
        {
            return TorrentFiles.ViewOf(Torrent.Load(metadata), JobSettings);
        }
        return new PluginView
        {
            Title = magnet.Name,
            Facts = magnet.Size is long size ? [EngineFact.NumberOf("size", "Size", FactKind.Bytes, size)] : [],
            Blocks =
            [
                new NoticeBlock(NoticeTone.Warning, "Metadata unavailable")
                {
                    Text = "The torrent's metadata couldn't be retrieved in time. All files will be downloaded.",
                    Key = "notices.noMetadata"
                }
            ]
        };
    }

    /// <inheritdoc />
    public Task StartAsync(IEngineHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        Directory.CreateDirectory(TorrentsDirectory);
        var settings = new EngineSettingsBuilder
        {
            CacheDirectory = Path.Combine(_directory, "cache"),
            AutoSaveLoadFastResume = true,
            AutoSaveLoadMagnetLinkMetadata = true
        };
        _engine = new ClientEngine(With(settings, _options), Factories.Default.WithDhtCreator(() => new OnDemandDhtEngine(_createDht)));
        _reporting = Task.Run(ReportAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Goes on with other options, also while torrents run, which stay connected to their peers: with another port it
    /// listens there, the DHT and the others come and go, and a torrent that has shared enough by the new ratio completes.
    /// </summary>
    public async Task ApplyAsync(BitTorrentOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        // By the latest options, where they changed again meanwhile
        await ChangeAsync(settings => With(settings, _options)).ConfigureAwait(false);
    }

    // MonoTorrent's settings changed from those it has; one that isn't started takes the options as it does
    private async Task ChangeAsync(Func<EngineSettingsBuilder, EngineSettings> change)
    {
        await _changing.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_engine is { } engine && !_stopping.IsCancellationRequested)
            {
                await engine.UpdateSettingsAsync(change(new EngineSettingsBuilder(engine.Settings))).ConfigureAwait(false);
            }
        }
        finally
        {
            _changing.Release();
        }
    }

    // An end point that stays the same is left as it is, as MonoTorrent takes any other for a change, and listens anew
    private static EngineSettings With(EngineSettingsBuilder settings, BitTorrentOptions options)
    {
        var any = new IPEndPoint(IPAddress.Any, options.Port);
        if (!any.Equals(settings.ListenEndPoints.GetValueOrDefault("ipv4")))
        {
            settings.ListenEndPoints = new Dictionary<string, IPEndPoint> { ["ipv4"] = any };
        }
        if (!options.Dht || !any.Equals(settings.DhtEndPoint))
        {
            settings.DhtEndPoint = options.Dht ? any : null;
        }
        settings.AutoSaveLoadDhtCache = options.Dht;
        settings.AllowPortForwarding = options.PortForwarding;
        settings.AllowLocalPeerDiscovery = options.LocalPeerDiscovery;
        return settings.ToSettings();
    }

    /// <inheritdoc />
    public async Task<IEngineJob> AddAsync(JobRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        SavePathOf(request);
        TorrentManager manager;
        // A magnet link looked at is added with what a peer sent, as a torrent file is
        var magnet = IsMagnet(request.Reference) ? MagnetOf(request.Reference) : null;
        var known = magnet != null && _metadata.TryRemove(IdOf(magnet), out var fetched) && fetched.IsValueCreated && fetched.Value.IsCompletedSuccessfully
            ? fetched.Value.Result
            : null;
        if (magnet != null && known == null)
        {
            TorrentFiles.ChosenOf(request.Settings, count: null);
            manager = await AddToEngineAsync(() => Engine.AddAsync(magnet, SavePathOf(request), SettingsOf(request.Limits))).ConfigureAwait(false);
        }
        else
        {
            var (torrent, content) = known != null ? (Torrent.Load(known), known) : await LoadAsync(request.Reference, cancellationToken).ConfigureAwait(false);
            var chosen = TorrentFiles.ChosenOf(request.Settings, torrent.Files.Count);
            request = request with { Destination = await Host.PlaceAsync(request, TorrentFiles.ContentOf(torrent, chosen), cancellationToken).ConfigureAwait(false) };
            manager = await AddToEngineAsync(() => Engine.AddAsync(torrent, SavePathOf(request), SettingsOf(request.Limits))).ConfigureAwait(false);
            await File.WriteAllBytesAsync(TorrentFileOf(IdOf(manager)), content, cancellationToken).ConfigureAwait(false);
        }

        var job = new TorrentJob(this, request, manager, uploadedBefore: 0);
        _jobs[job.Id] = job;
        await job.ChooseFilesAsync().ConfigureAwait(false);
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
        if (LocalPathOf(Host, request.Destination) is not { } savePath)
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

        foreach (var (place, path) in await new TorrentPlaces(Host).ElsewhereAsync(request, cancellationToken).ConfigureAwait(false))
        {
            if (manager.HasMetadata)
            {
                await manager.MoveFileAsync(manager.Files[place], path).ConfigureAwait(false);
            }
        }

        var uploaded = long.TryParse(await Host.State.GetAsync(request.JobId, TorrentJob.UploadedKey, cancellationToken).ConfigureAwait(false), out var bytes) ? bytes : 0;
        var job = new TorrentJob(this, request, manager, uploaded);
        _jobs[job.Id] = job;
        await job.ChooseFilesAsync().ConfigureAwait(false);
        job.Report();
        return job;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> FilesOfAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await TorrentOfAsync(engineJobId).ConfigureAwait(false) is not { } torrent)
        {
            return [];
        }
        var chosen = TorrentFiles.ChosenOrAll(request.Settings, torrent.Files.Count);
        return [.. (await new TorrentPlaces(Host).OfAsync(request, torrent, cancellationToken).ConfigureAwait(false)).Where((_, place) => chosen?.Contains(place) != false)];
    }

    /// <inheritdoc />
    public async Task FilesMovedAsync(JobRequest request, string engineJobId, ItemMove move, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(move);
        if (await TorrentOfAsync(engineJobId).ConfigureAwait(false) is not { } torrent)
        {
            return;
        }
        var files = await new TorrentPlaces(Host).MoveAsync(request, torrent, move, cancellationToken).ConfigureAwait(false);
        if (_jobs.TryGetValue(engineJobId, out var job))
        {
            await job.MovedAsync(move.Of(request.Destination), files).ConfigureAwait(false);
        }
    }

    // A torrent as it's here, or for one that completed before Naqel started, as it's kept: a torrent file's content by
    // the engine, a magnet link's metadata by MonoTorrent; null while a peer hasn't sent that yet
    private async Task<Torrent?> TorrentOfAsync(string id)
    {
        if (_jobs.TryGetValue(id, out var job))
        {
            return job.Manager.Torrent;
        }
        var kept = new[] { TorrentFileOf(id), Path.Combine(_directory, "cache", "metadata", id.ToUpperInvariant() + ".torrent") }.FirstOrDefault(File.Exists);
        return kept == null ? null : await Torrent.LoadAsync(kept).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        await ChangeAsync(settings =>
        {
            settings.MaximumDownloadRate = RateOf(limits.MaxBytesPerSecond);
            return settings.ToSettings();
        }).ConfigureAwait(false);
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
        // Not while its settings change
        await _changing.WaitAsync().ConfigureAwait(false);
        _engine?.Dispose();
        _changing.Release();
        _stopping.Dispose();
    }

    /// <summary>Takes a torrent out of the engine, with its files and folders or without, and forgets it.</summary>
    internal async Task RemoveAsync(TorrentJob job, bool deleteData)
    {
        _jobs.TryRemove(job.Id, out _);
        await job.StopTorrentAsync().ConfigureAwait(false);
        var folders = deleteData ? job.Folders() : [];
        await Engine.RemoveAsync(job.Manager, deleteData ? RemoveMode.CacheDataAndDownloadedData : RemoveMode.CacheDataOnly).ConfigureAwait(false);
        TorrentJob.DeleteEmpty(folders);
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

    private static string IdOf(MagnetLink magnet) => magnet.InfoHashes.V1OrV2.ToHex().ToLowerInvariant();

    // What the torrent holds, from a peer, or null where none sent it in time; asked once at a time for each torrent,
    // and kept for the few looked at last, to add it with
    private Task<byte[]?> MetadataAsync(MagnetLink magnet)
    {
        if (_metadata.Count >= MostMetadataKept)
        {
            _metadata.Clear();
        }
        var fetching = _metadata.GetOrAdd(IdOf(magnet), _ => new Lazy<Task<byte[]?>>(() => FetchMetadataAsync(magnet)));
        return fetching.Value;
    }

    private async Task<byte[]?> FetchMetadataAsync(MagnetLink magnet)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
        timeout.CancelAfter(_options.MetadataTimeout);
        try
        {
            return (await Engine.DownloadMetadataAsync(magnet, timeout.Token).ConfigureAwait(false)).ToArray();
        }
        catch (Exception ex) when (ex is OperationCanceledException or TorrentException or InvalidOperationException)
        {
            // Asked again, it's fetched again
            _metadata.TryRemove(IdOf(magnet), out _);
            return null;
        }
    }

    // MonoTorrent's rates are ints, with 0 for no limit, as Naqel's
    private static int RateOf(long bytesPerSecond) => (int)Math.Min(bytesPerSecond, int.MaxValue);

    private string TorrentsDirectory => Path.Combine(_directory, "torrents");

    private string TorrentFileOf(string id) => Path.Combine(TorrentsDirectory, id + ".torrent");

    private static bool IsMagnet(Uri reference) => string.Equals(reference.Scheme, "magnet", StringComparison.OrdinalIgnoreCase);

    private string SavePathOf(JobRequest request) =>
        LocalPathOf(Host, request.Destination) ?? throw new ArgumentException($"BitTorrent can't save to {request.Destination}", nameof(request));

    /// <summary>The path on this computer a link stands for, as MonoTorrent writes files itself, or <c>null</c> where it has none.</summary>
    internal static string? LocalPathOf(IEngineHost host, Uri reference) =>
        host.TryLocate(reference, out var storage, out var path) && storage is ILocalStorage folder ? folder.LocalPathOf(path) : null;

    private static MagnetLink MagnetOf(Uri reference) =>
        MagnetLink.TryParse(reference.OriginalString, out var magnet)
            ? magnet
            : throw new TransferException($"{reference} isn't a magnet link with an info hash", TransferErrorKind.Protocol, side: TransferSide.Source);

    private async Task<(Torrent Torrent, byte[] Content)> LoadAsync(Uri reference, CancellationToken cancellationToken)
    {
        var content = await ReadAsync(reference, cancellationToken).ConfigureAwait(false);
        try
        {
            return (Torrent.Load(content), content);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new TransferException($"{reference} isn't a torrent file: {ex.Message}", TransferErrorKind.Protocol, side: TransferSide.Source, innerException: ex);
        }
    }

    // A torrent file, wherever its storage is
    private async Task<byte[]> ReadAsync(Uri reference, CancellationToken cancellationToken)
    {
        if (!Host.TryLocate(reference, out var storage, out var path))
        {
            throw new TransferException($"BitTorrent can only read torrent files on this computer or in locations, not {reference}", TransferErrorKind.Unsupported, side: TransferSide.Source);
        }
        if (await storage.GetAsync(path, cancellationToken).ConfigureAwait(false) is not { IsFolder: false } file)
        {
            throw new TransferException($"Torrent file {reference} not found", TransferErrorKind.NotFound, side: TransferSide.Source);
        }
        using var read = await storage.OpenRead(file).OpenReadAsync(new ReadRequest(ByteRange.All), cancellationToken).ConfigureAwait(false);
        using var content = new MemoryStream();
        var buffer = new byte[81_920];
        for (int count; (count = await read.Content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0;)
        {
            if (content.Length + count > MostTorrentBytes)
            {
                throw new TransferException($"{reference} is too large for a torrent file", TransferErrorKind.Protocol, side: TransferSide.Source);
            }
            content.Write(buffer, 0, count);
        }
        return content.ToArray();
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
            throw new InvalidOperationException($"This torrent has already been added: {ex.Message}", ex);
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
