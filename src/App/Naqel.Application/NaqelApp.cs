using Naqel.Contracts;
using Naqel.Data;
using Naqel.Files;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Application;

/// <summary>
/// Naqel running in-process: <see cref="INaqel"/> on the transfer manager, the plugins and the database, all in one data
/// folder. The desktop app runs it as its own core, and the server runs it behind its API.
/// </summary>
public sealed class NaqelApp : INaqel, IAsyncDisposable
{
    /// <summary>The id of what Naqel builds in: HTTP, the accounts of websites, local folders as storage, local files, and the storage locations.</summary>
    public const string BuiltInId = "naqel.builtin";

    /// <summary>The kind of storage location that's a folder of this computer.</summary>
    public const string FolderKind = "folder";

    private readonly NaqelAppOptions _options;
    private readonly string _data;
    private readonly CancellationTokenSource _stopping = new();
    private readonly SemaphoreSlim _changes = new(1, 1);
    private readonly Lock _lock = new();
    private TransferManager? _manager;
    private string? _engineNames;
    private PluginHost? _host;
    private PluginRuntime? _runtime;
    private AppEnvironment? _environment;
    private Task? _progress;
    private Task _checking = Task.CompletedTask;
    private Task _sweeping = Task.CompletedTask;
    private bool _disposed;
    // As the contracts have them, and as Naqel itself uses them
    private readonly TransferOperations _transfers;
    private readonly LocationOperations _locations;
    private readonly PromptOperations _prompts;
    private readonly FailedStarts _starts;
    private readonly WebsiteAccounts _websites;
    private readonly AppHttp _http;

    private NaqelApp(NaqelAppOptions options, string data, NaqelDatabase database)
    {
        _options = options;
        _data = data;
        Database = database;
        _starts = new FailedStarts(data, options.TimeProvider);
        AppSettings = new AppSettingsStore(database.Settings, options.DefaultPluginSources);
        _websites = new WebsiteAccounts(new Firefox(options.FirefoxProfiles, Path.Combine(data, "firefox")), options.TimeProvider);
        _http = new AppHttp(() => AppSettings.Current.UserAgent, _websites, options.Web);
        PluginSources = new PluginSources(PluginsDirectory, Directory.Exists(options.IncludedPlugins) ? options.IncludedPlugins : null, AppSettings);
        Events = new EventHub(capacity: 10_000);
        Speeds = new SpeedHistory(options.TimeProvider);
        Details = new LocationDetailsCache(options.TimeProvider);
        LocationRegistry = new LocationRegistry(database, StorageLocations, () => PluginSet.StorageKinds);
        Mounts = new FolderMounts(database.Settings, "naqel.mounts", data, options.TimeProvider, folder =>
        {
            Details.Forget(folder);
            Events.Publish(new LocationsChanged { Time = Now });
        });
        WorkFolder = new AppWorkFolder(options, data, AppSettings, new FolderMounts(database.Settings, "naqel.workFolderMounts", data, options.TimeProvider, _ => { }));
        StorageLocations.Missing = async (location, fresh, cancellationToken) => location.Storage is DeviceStorage device
            ? device.IsPresent ? null : DeviceErrors.Absent()
            : (await MissingAsync(location, fresh, cancellationToken).ConfigureAwait(false))?.ErrorFor(LocationRegistry.Find(location.Name)?.Stored.Title ?? location.Name);
        Transfers = _transfers = new TransferOperations(this);
        Locations = _locations = new LocationOperations(this);
        Prompts = _prompts = new PromptOperations(this);
        Accounts = new AccountOperations(this);
        Plugins = new PluginOperations(this);
        Engines = new EngineOperations(this);
        Resolvers = new ResolverOperations(this);
        StoredFiles = new StoredFiles(Path.Combine(data, "stored-files"), () => Manager, options.TimeProvider);
        Device = new DeviceFileOperations(Path.Combine(data, "device-files"), StorageLocations, () => Manager, options.TimeProvider, _stopping.Token);
        Uploads = new LocationUploads(Path.Combine(data, "uploads"), () => Manager, options.TimeProvider);
        Archives = new LocationArchives(Path.Combine(data, "archives"), options.TimeProvider);
        Reader = new LocationReader(options.TimeProvider);
        Settings = new SettingsOperations(this);
        Destinations = new Destinations(StorageLocations, () => PluginSet, options.LocalFiles);
        Rules = new DestinationRules(AppSettings, Destinations, (engine, destination) => Manager.CanSaveTo(engine, destination), options.TimeProvider);
    }

    /// <inheritdoc />
    public ITransferOperations Transfers { get; }

    /// <inheritdoc />
    public ILocationOperations Locations { get; }

    /// <inheritdoc />
    public IPromptOperations Prompts { get; }

    /// <inheritdoc />
    public IAccountOperations Accounts { get; }

    /// <inheritdoc />
    public IPluginOperations Plugins { get; }

    /// <inheritdoc />
    public IEngineOperations Engines { get; }

    /// <inheritdoc />
    public IResolverOperations Resolvers { get; }

    /// <inheritdoc />
    public IDeviceFileOperations DeviceFiles => Device;

    /// <inheritdoc />
    public ISettingsOperations Settings { get; }

    internal NaqelAppOptions Options => _options;

    internal NaqelDatabase Database { get; }

    internal EventHub Events { get; }

    internal SpeedHistory Speeds { get; }

    internal LocationDetailsCache Details { get; }

    internal FolderMounts Mounts { get; }

    internal AppWorkFolder WorkFolder { get; }

    internal AppSettingsStore AppSettings { get; }

    internal PluginSources PluginSources { get; }

    internal LocationRegistry LocationRegistry { get; }

    internal StoredFiles StoredFiles { get; }

    internal DeviceFileOperations Device { get; }

    internal LocationUploads Uploads { get; }

    internal LocationArchives Archives { get; }

    internal LocationReader Reader { get; }

    internal TransferManager Manager => _manager ?? throw new InvalidOperationException("Naqel didn't start");

    internal PluginHost Host => _host ?? throw new InvalidOperationException("Naqel didn't start");

    internal PluginSet PluginSet => Host.Current;

    internal PluginRuntime Runtime => _runtime ?? throw new InvalidOperationException("Naqel didn't start");

    internal StorageLocations StorageLocations { get; } = new();

    internal string PluginsDirectory => Path.Combine(_data, "plugins");

    internal DateTimeOffset Now => _options.TimeProvider.GetUtcNow();

    internal Destinations Destinations { get; }

    internal DestinationRules Rules { get; }

    /// <summary>
    /// Has Naqel go on when a plugin's code crashes on a thread of its own. For the whole process, so its entry point calls
    /// it, before anything else.
    /// </summary>
    public static void SurvivePluginCrashes() => PluginGuard.SurviveCrashes();

    /// <summary>
    /// Starts Naqel on its data folder: opens the database, loads the plugins, brings back the storage locations and
    /// the transfers, and starts the queue.
    /// </summary>
    public static async Task<NaqelApp> StartAsync(NaqelAppOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrEmpty(options.DataDirectory);
        var data = Path.GetFullPath(options.DataDirectory);
        DataFolder.Create(data);
        var protector = options.SecretProtector ?? new DataProtectionSecretProtector(Path.Combine(data, "keys"));
        var database = await NaqelDatabase.OpenAsync(Path.Combine(data, NaqelDatabase.FileName), protector, cancellationToken).ConfigureAwait(false);
        var app = new NaqelApp(options, data, database);
        try
        {
            await app.StartCoreAsync(cancellationToken).ConfigureAwait(false);
            return app;
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public Task<NaqelInfo> GetInfoAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new NaqelInfo(_options.Version) { LocalFiles = _options.LocalFiles });

    /// <inheritdoc />
    public IAsyncEnumerable<NaqelEvent> SubscribeAsync(CancellationToken cancellationToken = default) => Events.Subscribe(cancellationToken);

    /// <summary>
    /// Stops Naqel: the transfers stop where they are and continue on the next start.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }
        await _stopping.CancelAsync().ConfigureAwait(false);
        if (_progress != null)
        {
            await _progress.ConfigureAwait(false);
        }
        await _checking.ConfigureAwait(false);
        await _sweeping.ConfigureAwait(false);
        await Uploads.ReleaseAsync().ConfigureAwait(false);
        if (_runtime != null)
        {
            // While the transfers and accounts it uses are still there
            await _runtime.StopWorkAsync().ConfigureAwait(false);
        }
        if (_manager != null)
        {
            await _manager.DisposeAsync().ConfigureAwait(false);
        }
        if (_host != null)
        {
            await _host.DisposeAsync().ConfigureAwait(false);
        }
        _http.Dispose();
        Events.Complete();
        await Database.DisposeAsync().ConfigureAwait(false);
        _stopping.Dispose();
        _changes.Dispose();
        await WorkFolder.DisposeAsync().ConfigureAwait(false);
        _starts.Dispose();
    }

    // What a location lacks, or null where it's there, or isn't a folder of this computer
    internal async Task<MissingStorage?> MissingAsync(StorageLocation location, bool fresh, CancellationToken cancellationToken) =>
        location.Storage is FileStorage folder && LocationRegistry.Find(location.Name) != null
            ? await Mounts.MissingAsync(location.Name, folder, fresh, cancellationToken).ConfigureAwait(false)
            : null;

    // Changes to settings, locations and plugins take turns, so what's kept matches what's in use
    internal async Task<T> ChangeAsync<T>(Func<Task<T>> change, CancellationToken cancellationToken)
    {
        await _changes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Errors.Guard(change).ConfigureAwait(false);
        }
        finally
        {
            _changes.Release();
        }
    }

    internal Task ChangeAsync(Func<Task> change, CancellationToken cancellationToken) =>
        ChangeAsync(async () =>
        {
            await change().ConfigureAwait(false);
            return true;
        }, cancellationToken);

    internal async Task SaveSettingsAsync(NaqelSettings settings, CancellationToken cancellationToken)
    {
        await AppSettings.SaveAsync(settings, cancellationToken).ConfigureAwait(false);
        // The plugins speak the language the settings choose, from their next word on
        _environment?.SetLanguage(settings.Language);
    }

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        var withoutOthers = _starts.Begin();
        await AppSettings.LoadAsync(cancellationToken).ConfigureAwait(false);
        await PluginSources.InstallIncludedAsync(cancellationToken).ConfigureAwait(false);
        await PluginSources.InstallNamedAsync(_options.Plugins, cancellationToken).ConfigureAwait(false);
        if (!AppSettings.Current.PluginsOffered && PluginSources.Catalog is { } catalog && (catalog.Installed.Count > 0 || catalog.Pending.Count > 0))
        {
            // Whoever has some, or named them, doesn't need to be offered any
            await AppSettings.SaveAsync(AppSettings.Current with { PluginsOffered = true }, cancellationToken).ConfigureAwait(false);
        }
        var settings = AppSettings.Current;

        _environment = new AppEnvironment(_options.Version, settings.Language);
        _host = new PluginHost(new PluginHostOptions
        {
            PluginsDirectory = PluginsDirectory,
            DataDirectory = Path.Combine(_data, "plugin-data"),
            Settings = Database.Settings,
            Entries = Database.PluginEntries,
            Http = _http.Sources,
            Websites = _websites,
            Environment = _environment,
            TimeProvider = _options.TimeProvider
        });
        _host.AddBuiltIn(BuiltInId, RegisterBuiltIn);
        foreach (var builtIn in _options.BuiltIns)
        {
            _host.AddBuiltIn(builtIn.Id, builtIn.Register);
        }
        if (withoutOthers)
        {
            System.Diagnostics.Trace.TraceWarning("Naqel failed to start twice in a row, so it starts without the plugins that aren't its own");
        }
        var set = await _host.LoadAsync(await AppSettings.LoadDisabledPluginsAsync(cancellationToken).ConfigureAwait(false),
            withoutOthers ? manifest => PluginSources.Catalog.OriginOf(manifest.Id)?.Official != true : null, cancellationToken).ConfigureAwait(false);
        await LocationRegistry.LoadAsync(cancellationToken).ConfigureAwait(false);
        await Mounts.LoadAsync(cancellationToken).ConfigureAwait(false);
        await WorkFolder.LoadAsync(cancellationToken).ConfigureAwait(false);
        StoredFiles.Start(StorageLocations);
        Device.Start();
        Uploads.Start();

        var engineOptions = new NaqelEngineOptions();
        set.ApplyTo(engineOptions);
        var managerOptions = new TransferManagerOptions
        {
            Store = Database.Transfers,
            Secrets = Database.Secrets,
            Locations = StorageLocations,
            LocalFiles = _options.LocalFiles,
            MaxActiveTransfers = settings.MaxActiveTransfers,
            MaxActiveTransfersPerHost = settings.MaxActiveTransfersPerHost,
            StartFollowUps = settings.StartFollowUps,
            CheckSavedFiles = settings.CheckSavedFiles,
            ResolverOrder = settings.ResolverOrder,
            Placement = Rules,
            WorkFolder = WorkFolder.Current.Root,
            WorkFolderLimit = WorkFolder.Current.Limit,
            PrefersWorkFolder = WorkFolder.IsPreferred,
            FormerWorkFolders = WorkFolder.Formers,
            WorkFolderMissing = WorkFolder.MissingAsync,
            WorkFolderWithin = WorkFolder.WithinAsync,
            TimeProvider = _options.TimeProvider
        };
        var engine = new NaqelEngine(engineOptions);
        managerOptions.Engines.Add(engine);
        managerOptions.Observers.Add(new EventRelay(Events));
        managerOptions.Observers.Add(StoredFiles);
        managerOptions.Observers.Add(Device);
        set.ApplyTo(managerOptions);

        _manager = new TransferManager(managerOptions);
        _manager.Prompts.Opened += prompt => Events.Publish(new PromptOpened { Time = Now, Prompt = _prompts.ToInfo(prompt) });
        _manager.Prompts.Closed += prompt => Events.Publish(new PromptClosed { Time = Now, PromptId = prompt.Id });
        _manager.Faulted += exception => System.Diagnostics.Trace.TraceWarning($"Naqel couldn't take in what an engine or a prompt said, or an engine that files moved: {exception.Message}");
        // Before the transfers that go on start, as a plugin may need an account for them, such as to take their links at all
        _websites.Bind(_manager.Accounts);
        _host.Bind(_manager.Accounts);
        _host.Bind(() => _manager.Transfers, _transfers.AddForPluginAsync);
        await _manager.StartAsync(cancellationToken).ConfigureAwait(false);
        await WorkFolder.ForgetFormersAsync(cancellationToken).ConfigureAwait(false);
        // Not waited for, as a share may take long to answer
        _checking = Task.Run(() => WorkFolder.CheckAsync(_stopping.Token), CancellationToken.None);
        StoredFiles.Sweep();
        Device.Sweep();
        // Not waited for either
        _sweeping = Task.Run(() => Uploads.SweepAsync(_locations.FindStorageAsync, _stopping.Token), CancellationToken.None);
        _runtime = new PluginRuntime(_host, _manager, engine);
        if (await _runtime.RejectFailedAsync().ConfigureAwait(false))
        {
            LocationRegistry.Refresh();
        }
        RefreshEngines();
        await _locations.MakeDefaultAsync(_options.DefaultLocation, _options.DefaultLocationName, cancellationToken).ConfigureAwait(false);
        if (settings.MaxBytesPerSecond > 0)
        {
            await _manager.SetEngineLimitsAsync(new EngineLimits { MaxBytesPerSecond = settings.MaxBytesPerSecond }, cancellationToken).ConfigureAwait(false);
        }
        _progress = Task.Run(() => new ProgressReporter(_manager, Events, Speeds, _options.TimeProvider, _options.ProgressInterval).RunAsync(_stopping.Token), CancellationToken.None);
        // Last, once all of Naqel is there for them
        _runtime.StartWork();
        _starts.Started();
    }

    private void RegisterBuiltIn(IPluginRegistry registry)
    {
        registry.AddStorageKind(new StorageKind(FolderKind, "Folder", [new SettingDefinition("path", "Folder", SettingKind.Text)
        {
            Description = "The folder's full path on this computer",
            Required = true
        }], settings =>
        {
            var path = settings.GetValueOrDefault("path") ?? "";
            if (!Path.IsPathFullyQualified(path))
            {
                throw new ArgumentException($"'{path}' isn't a full path to a folder");
            }
            return new FileStorage(path);
        }));
        registry.AddResolver(new TransferResolver { Sources = StorageLocations, Targets = StorageLocations });
        if (_options.LocalFiles)
        {
            registry.AddResolver(new TransferResolver { Sources = new FileSourceResolver(), Targets = new FileTargetResolver(), Role = ResolverRole.Protocol });
        }
        registry.AddResolver(_http.Resolver);
        registry.AddAccountProvider(_websites);
    }

    // The plugin that registered something, whose catalogs word what it says; null for Naqel's own
    internal string? PluginIdOf(Func<PluginRegistrations, bool> registered) =>
        PluginSet.Plugins.FirstOrDefault(plugin => registered(plugin.Registrations))?.Manifest.Id is { } id && id != BuiltInId ? id : null;

    // The plugin a resolver comes from: an engine's, or one a plugin added
    internal string? PluginIdOf(string resolver) =>
        PluginIdOf(registrations => registrations.AddedResolvers.Any(added => added.Name == resolver) || registrations.Engines.Any(engine => engine.Name == resolver));

    // The service a resolver's links may need an account at: the one its plugin signs in to, or the websites, where Naqel itself or
    // the plugin asks sites with the user's sign-ins
    internal string? ServiceOf(string resolver)
    {
        if (resolver == NaqelEngine.EngineName)
        {
            return WebsiteAccounts.ServiceName;
        }
        var plugin = PluginIdOf(resolver) is { } id ? PluginSet.Plugins.FirstOrDefault(plugin => plugin.Manifest.Id == id) : null;
        return plugin?.Registrations.AccountProviders is [var provider] ? provider.Service
            : plugin?.Manifest.Uses.Contains(PluginUses.WebsiteAccounts) == true ? WebsiteAccounts.ServiceName : null;
    }

    // Whether the engines or the resolvers changed since this was last asked, as a plugin loaded or unloaded, or their order did
    internal bool RefreshEngines()
    {
        var names = string.Join('\n', [.. Manager.Engines.Select(engine => engine.Name), "", .. Manager.Resolvers.All.Select(resolver => resolver.Name)]);
        var changed = _engineNames != null && names != _engineNames;
        _engineNames = names;
        return changed;
    }

    /// <summary>
    /// Turns the manager's transfer events into the contracts' events.
    /// </summary>
    private sealed class EventRelay(EventHub events) : ITransferObserver
    {
        public Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken)
        {
            events.Publish(new TransferChanged { Time = transferEvent.Time, Kind = transferEvent.Kind, Transfer = transferEvent.Transfer, PreviousState = transferEvent.PreviousState });
            return Task.CompletedTask;
        }
    }
}
