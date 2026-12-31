using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using MonoTorrent;
using MonoTorrent.Client;
using MonoTorrent.Dht;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// BitTorrent on MonoTorrent: <c>magnet:</c> links, and <c>.torrent</c> files on this computer or in any
/// location, saved to any storage files can be written to in any order, straight there. A transfer is one torrent,
/// whose id is its info hash; it seeds after its content is complete, until it has uploaded its share, then completes.
/// </summary>
/// <remarks>
/// MonoTorrent speaks with trackers and peers, and Naqel reads and writes the files (<see cref="TorrentPieceWriter"/>). What
/// a torrent holds is kept in the engine's folder, so a transfer continues after a restart even when its <c>.torrent</c> file is
/// gone, and what's there of it in the engine state (<see cref="TorrentProgress"/>).
/// </remarks>
public sealed class BitTorrentEngine : ITransferEngine
{
    /// <summary>The engine's name, kept with each of its transfers.</summary>
    public const string EngineName = "bittorrent";

    /// <summary>How often running torrents report their progress.</summary>
    public static readonly TimeSpan ReportInterval = TimeSpan.FromSeconds(1);

    // The metadata of the magnet links looked at most lately, kept to add them with, by info hash
    private const int MostMetadataKept = 16;

    // More than any torrent file has, so that another file named as one isn't read into memory
    private const int MostTorrentBytes = 50_000_000;

    // For the blocks of all torrents on servers
    private const long CacheBytes = 32 * 1024 * 1024;

    private readonly string _directory;
    private readonly ConcurrentDictionary<string, TorrentTransfer> _transfers = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stopping = new();
    private readonly BlockCache _cache = new(CacheBytes);
    private readonly Func<IDhtEngine> _createDht;
    // MonoTorrent's settings are changed one after another, each from those before
    private readonly SemaphoreSlim _changing = new(1, 1);
    private volatile BitTorrentOptions _options;
    private ClientEngine? _engine;
    private IEngineHost? _host;
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]?>>> _metadata = new(StringComparer.Ordinal);

    /// <summary>
    /// An engine that keeps its state in <paramref name="directory"/>.
    /// </summary>
    /// <param name="options">The port, the network features and the seed ratio, until others apply (<see cref="ApplyAsync"/>)</param>
    /// <param name="directory">Where the engine keeps torrent files and what MonoTorrent keeps</param>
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
    public EngineCapabilities Capabilities { get; } = new() { Pause = true, TransferLimits = true, EngineLimits = true, DeleteData = true, Seeding = true, TransferViews = true };

    /// <inheritdoc />
    /// <remarks>How it runs: its port, and the DHT's nodes while it's on.</remarks>
    public IReadOnlyList<Fact> Facts
    {
        get
        {
            if (_engine is not { } engine)
            {
                return [];
            }
            return
            [
                Fact.TextOf("port", "Port", _options.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                _options.Dht
                    ? Fact.NumberOf("dht", "DHT nodes", FactKind.Count, engine.Dht.NodeCount)
                    : Fact.TextOf("dht", "DHT nodes", "Off")
            ];
        }
    }

    /// <inheritdoc />
    /// <remarks>The files of a torrent to download (<see cref="InspectAsync"/> offers them), all of them where none is chosen.</remarks>
    public IReadOnlyList<SettingDefinition> TransferSettings { get; } = [new(TorrentFiles.Setting, "Files", SettingKind.Choice) { Multiple = true }];

    /// <summary>The options it runs with (<see cref="ApplyAsync"/>).</summary>
    public BitTorrentOptions Options => _options;

    /// <summary>How its torrents run.</summary>
    internal TorrentRunOptions RunOptions { get; init; } = new();

    /// <summary>What MonoTorrent reads and writes files with.</summary>
    internal TorrentPieceWriter Writer { get; } = new();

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
    /// torrent holds, kept to add it with, or else what the link says, with a notice that all of it will be transferred.
    /// </remarks>
    public async Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!IsMagnet(reference))
        {
            return TorrentFiles.ViewOf((await LoadAsync(reference, cancellationToken).ConfigureAwait(false)).Torrent, TransferSettings);
        }
        var magnet = MagnetOf(reference);
        // One that's a transfer already says what it holds, but can't be added again
        if (_transfers.TryGetValue(IdOf(magnet.InfoHashes), out var transfer) && transfer.Torrent is { } torrent)
        {
            return TorrentFiles.ViewOf(torrent, TransferSettings);
        }
        if (await MetadataAsync(magnet).WaitAsync(cancellationToken).ConfigureAwait(false) is { } metadata)
        {
            return TorrentFiles.ViewOf(Torrent.Load(metadata), TransferSettings);
        }
        return new PluginView
        {
            Title = magnet.Name,
            Facts = magnet.Size is long size ? [Fact.NumberOf("size", "Size", FactKind.Bytes, size)] : [],
            Blocks =
            [
                new NoticeBlock(NoticeTone.Warning, "Metadata unavailable")
                {
                    Text = "The torrent's metadata couldn't be retrieved in time. All files will be transferred.",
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
            // Naqel knows what's there of a torrent, and what's on the storage's disk of that
            AutoSaveLoadFastResume = false,
            AutoSaveLoadMagnetLinkMetadata = true,
            // What it would keep in memory it takes for written
            DiskCacheBytes = 0
        };
        _engine = new ClientEngine(With(settings, _options), Factories.Default
            .WithDhtCreator(() => new OnDemandDhtEngine(_createDht))
            .WithPieceWriterCreator(_ => Writer));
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
    public async Task<IEngineTransfer> AddAsync(TransferRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var magnet = IsMagnet(request.Reference) ? MagnetOf(request.Reference) : null;
        // A magnet link looked at is added with what a peer sent, as a torrent file is
        var content = magnet == null ? (await LoadAsync(request.Reference, cancellationToken).ConfigureAwait(false)).Content
            : _metadata.TryRemove(IdOf(magnet.InfoHashes), out var fetching) && fetching is { IsValueCreated: true, Value.IsCompletedSuccessfully: true } ? fetching.Value.Result
            : null;
        var torrent = content == null ? null : Torrent.Load(content);
        TorrentFiles.ChosenOf(request.Settings, torrent?.Files.Count);
        var transfer = new TorrentTransfer(this, request, IdOf(torrent?.InfoHashes ?? magnet!.InfoHashes), magnet, torrent, progress: null, uploaded: 0);
        if (!_transfers.TryAdd(transfer.Id, transfer))
        {
            transfer.Dispose();
            throw new InvalidOperationException("This torrent has already been added");
        }
        try
        {
            if (content != null)
            {
                await KeepAsync(transfer.Id, content, cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            Forget(transfer);
            throw;
        }
        transfer.Start();
        return transfer;
    }

    /// <inheritdoc />
    /// <remarks>It asks nothing of the transfer's storage, which may not be there.</remarks>
    public async Task<IEngineTransfer?> AttachAsync(TransferRequest request, string engineTransferId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(engineTransferId);
        if (_transfers.TryGetValue(engineTransferId, out var known) && known.Request.TransferId == request.TransferId)
        {
            return known;
        }
        var file = TorrentFileOf(engineTransferId);
        var torrent = File.Exists(file) ? await Torrent.LoadAsync(file).ConfigureAwait(false) : null;
        var magnet = IsMagnet(request.Reference) && MagnetLink.TryParse(request.Reference.OriginalString, out var link) ? link : null;
        if (torrent == null && magnet == null)
        {
            return null;
        }
        var uploaded = long.TryParse(await Host.State.GetAsync(request.TransferId, TorrentTransfer.UploadedKey, cancellationToken).ConfigureAwait(false), out var bytes) ? bytes : 0;
        var transfer = new TorrentTransfer(this, request, engineTransferId, magnet, torrent, await Host.State.GetAsync(request.TransferId, TorrentProgress.Key, cancellationToken).ConfigureAwait(false), uploaded);
        // Another transfer has the torrent where this one completed before, and keeps it when this one is removed
        if (_transfers.TryAdd(engineTransferId, transfer))
        {
            // Where a destination is a file's name, only its storage can say so
            if (request.Destination.AbsolutePath.EndsWith('/'))
            {
                var files = await Host.OpenFilesAsync(request, cancellationToken).ConfigureAwait(false);
                transfer.SetSaved(from saved in await files.GetSavedAsync(cancellationToken).ConfigureAwait(false) let place = TorrentStore.PlaceOf(saved) where place != null select (place.Value, saved));
            }
            transfer.Report();
        }
        return transfer;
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
        await Task.WhenAll(_transfers.Values.Select(transfer => transfer.StopAsync())).ConfigureAwait(false);
        foreach (var transfer in _transfers.Values)
        {
            transfer.Dispose();
        }
        // Not while its settings change
        await _changing.WaitAsync().ConfigureAwait(false);
        _engine?.Dispose();
        _changing.Release();
        _stopping.Dispose();
    }

    /// <summary>
    /// Has MonoTorrent take a transfer's torrent, or its magnet link until it's known what that stands for, stopped, with nothing of
    /// it there.
    /// </summary>
    internal async Task<TorrentManager> AddAsync(TorrentTransfer transfer, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Where MonoTorrent makes the files that are empty, as it has none written
        var directory = FilesDirectoryOf(transfer.Id);
        var manager = transfer.Torrent is { } torrent
            ? await Engine.AddAsync(torrent, directory, SettingsOf(transfer.Limits)).ConfigureAwait(false)
            : await Engine.AddAsync(transfer.Magnet!, directory, SettingsOf(transfer.Limits)).ConfigureAwait(false);
        transfer.Use(manager);
        // Those it has by now
        await transfer.SetLimitsAsync(transfer.Limits, cancellationToken).ConfigureAwait(false);
        return manager;
    }

    /// <summary>
    /// Stops a torrent, waiting for its trackers only so long; one that can't be stopped is left.
    /// </summary>
    internal async Task StopAsync(TorrentManager manager)
    {
        // MonoTorrent fails to wait for a torrent to stop that's still starting, such as one paused right after it was
        // resumed, or that fails meanwhile, so it's let start first, and asked again
        for (var tries = 0; manager.State != TorrentState.Stopped && tries < 10; tries++)
        {
            for (var waits = 0; manager.State is TorrentState.Starting or TorrentState.Stopping && waits < 100; waits++)
            {
                await Task.Delay(20).ConfigureAwait(false);
            }
            try
            {
                await manager.StopAsync(RunOptions.StopTime).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is ObjectDisposedException or OperationCanceledException or TorrentException)
            {
                await Task.Delay(50).ConfigureAwait(false);
            }
        }
        // What waits for a torrent's limit waits in one queue for all of them, and only a running one's limit lets it go on:
        // one left there would hold up every other torrent with a limit
        await manager.UpdateSettingsAsync(new TorrentSettings()).ConfigureAwait(false);
        UpdateLimiters(manager);
    }

    // MonoTorrent does it while a torrent runs, and never once it stopped
    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void UpdateLimiters(TorrentManager manager);

    /// <summary>Has MonoTorrent forget a torrent that stopped.</summary>
    internal async Task RemoveAsync(TorrentTransfer transfer, TorrentManager? manager)
    {
        if (manager == null)
        {
            return;
        }
        Writer.Use(manager, content: null);
        transfer.Use(null);
        for (var tries = 1; ; tries++)
        {
            try
            {
                await Engine.RemoveAsync(manager, RemoveMode.CacheDataOnly).ConfigureAwait(false);
                break;
            }
            // What a peer asked for and couldn't be read, as the storage is gone, MonoTorrent may say only once the torrent
            // stopped, which has failed then, and has to be stopped again
            catch (TorrentException) when (manager.State != TorrentState.Stopped && tries < 10)
            {
                await StopAsync(manager).ConfigureAwait(false);
            }
        }
        var directory = FilesDirectoryOf(transfer.Id);
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing's in it but empty files
        }
    }

    /// <summary>Forgets a transfer that doesn't run, with its torrent, unless another has that.</summary>
    internal void Forget(TorrentTransfer transfer)
    {
        if (_transfers.TryRemove(KeyValuePair.Create(transfer.Id, transfer)))
        {
            File.Delete(TorrentFileOf(transfer.Id));
        }
        transfer.Dispose();
    }

    /// <summary>Keeps what a torrent holds, to go on with after a restart.</summary>
    internal async Task KeepAsync(string id, byte[] content, CancellationToken cancellationToken)
    {
        // Whole or not at all, wherever Naqel ends
        var file = TorrentFileOf(id);
        await File.WriteAllBytesAsync(file + ".new", content, cancellationToken).ConfigureAwait(false);
        File.Move(file + ".new", file, overwrite: true);
    }

    /// <summary>Keeps blocks of the files a transfer saves in memory, or <c>null</c> in a folder, as its system does.</summary>
    internal BlockCache? CacheFor(Uri destination) =>
        Host.TryLocate(destination, out var storage, out _) && storage is ILocalStorage ? null : _cache;

    internal static TorrentSettings SettingsOf(TransferLimits limits)
    {
        var builder = new TorrentSettingsBuilder { MaximumDownloadRate = RateOf(limits.MaxBytesPerSecond) };
        if (limits.MaxConnections is int connections)
        {
            builder.MaximumConnections = connections;
        }
        return builder.ToSettings();
    }

    private static string IdOf(InfoHashes hashes) => hashes.V1OrV2.ToHex().ToLowerInvariant();

    /// <summary>What a magnet link stands for, where it's being looked at, or <c>null</c>.</summary>
    internal async Task<byte[]?> FetchedAsync(string id, CancellationToken cancellationToken) =>
        _metadata.TryRemove(id, out var fetching) && fetching.IsValueCreated ? await fetching.Value.WaitAsync(cancellationToken).ConfigureAwait(false) : null;

    // What the torrent holds, from a peer, or null where none sent it in time; asked once at a time for each torrent,
    // and kept for the few looked at last, to add it with
    private Task<byte[]?> MetadataAsync(MagnetLink magnet)
    {
        if (_metadata.Count >= MostMetadataKept)
        {
            _metadata.Clear();
        }
        var fetching = _metadata.GetOrAdd(IdOf(magnet.InfoHashes), _ => new Lazy<Task<byte[]?>>(() => FetchMetadataAsync(magnet)));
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
            _metadata.TryRemove(IdOf(magnet.InfoHashes), out _);
            return null;
        }
    }

    // MonoTorrent's rates are ints, with 0 for no limit, as Naqel's
    private static int RateOf(long bytesPerSecond) => (int)Math.Min(bytesPerSecond, int.MaxValue);

    private string TorrentsDirectory => Path.Combine(_directory, "torrents");

    private string TorrentFileOf(string id) => Path.Combine(TorrentsDirectory, id + ".torrent");

    private string FilesDirectoryOf(string id) => Path.Combine(_directory, "files", id);

    private static bool IsMagnet(Uri reference) => string.Equals(reference.Scheme, "magnet", StringComparison.OrdinalIgnoreCase);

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
}
