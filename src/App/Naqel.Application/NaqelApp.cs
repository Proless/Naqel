using System.Text.Json;
using Naqel.Contracts;
using Naqel.Data;
using Naqel.Files;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// Naqel running in-process: <see cref="INaqel"/> on the job manager, the plugins and the database, all in one data
/// folder. The desktop app runs it as its own core, and the server runs it behind its API.
/// </summary>
public sealed class NaqelApp : INaqel, IAsyncDisposable
{
    /// <summary>The id of what Naqel builds in: local folders as storage, local files, and the storage locations.</summary>
    public const string BuiltInId = "naqel.builtin";

    /// <summary>The kind of storage location that's a folder of this computer.</summary>
    public const string FolderKind = "folder";

    private const string SettingsScope = "naqel";

    private readonly NaqelAppOptions _options;
    private readonly string _data;
    private readonly CancellationTokenSource _stopping = new();
    private readonly SemaphoreSlim _changes = new(1, 1);
    private readonly Lock _lock = new();
    private JobManager? _manager;
    private PluginHost? _host;
    private PluginRuntime? _runtime;
    private PluginCatalog? _catalog;
    private NaqelSettings _settings = new();
    private List<LocationEntry> _locationEntries = [];
    private Task? _progress;
    private bool _disposed;

    private NaqelApp(NaqelAppOptions options, string data, NaqelDatabase database)
    {
        _options = options;
        _data = data;
        Database = database;
        Events = new EventHub(capacity: 10_000);
        Jobs = new JobOperations(this);
        Locations = new LocationOperations(this);
        Interactions = new InteractionOperations(this);
        Accounts = new AccountOperations(this);
        Plugins = new PluginOperations(this);
        Settings = new SettingsOperations(this);
    }

    /// <inheritdoc />
    public IJobOperations Jobs { get; }

    /// <inheritdoc />
    public ILocationOperations Locations { get; }

    /// <inheritdoc />
    public IInteractionOperations Interactions { get; }

    /// <inheritdoc />
    public IAccountOperations Accounts { get; }

    /// <inheritdoc />
    public IPluginOperations Plugins { get; }

    /// <inheritdoc />
    public ISettingsOperations Settings { get; }

    internal NaqelAppOptions Options => _options;

    internal NaqelDatabase Database { get; }

    internal EventHub Events { get; }

    internal JobManager Manager => _manager ?? throw new InvalidOperationException("Naqel didn't start");

    internal PluginHost Host => _host ?? throw new InvalidOperationException("Naqel didn't start");

    internal PluginSet PluginSet => Host.Current;

    internal PluginRuntime Runtime => _runtime ?? throw new InvalidOperationException("Naqel didn't start");

    internal StorageLocations StorageLocations { get; } = new();

    internal string PluginsDirectory => Path.Combine(_data, "plugins");

    internal DateTimeOffset Now => _options.TimeProvider.GetUtcNow();

    internal NaqelSettings CurrentSettings
    {
        get
        {
            lock (_lock)
            {
                return _settings;
            }
        }
    }

    internal PluginCatalog Catalog
    {
        get
        {
            lock (_lock)
            {
                return _catalog ?? throw new InvalidOperationException("Naqel didn't start");
            }
        }
    }

    internal IReadOnlyList<LocationEntry> LocationEntries
    {
        get
        {
            lock (_lock)
            {
                return _locationEntries;
            }
        }
    }

    /// <summary>
    /// Starts Naqel on its data folder: opens the database, loads the plugins, brings back the storage locations and
    /// the jobs, and starts the queue.
    /// </summary>
    public static async Task<NaqelApp> StartAsync(NaqelAppOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrEmpty(options.DataDirectory);
        var data = Path.GetFullPath(options.DataDirectory);
        Directory.CreateDirectory(data);
        var protector = options.SecretProtector ?? new DataProtectionSecretProtector(Path.Combine(data, "keys"));
        var database = await NaqelDatabase.OpenAsync(Path.Combine(data, "naqel.db"), protector, cancellationToken).ConfigureAwait(false);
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
    /// Stops Naqel: the jobs stop where they are and continue on the next start.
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
        if (_manager != null)
        {
            await _manager.DisposeAsync().ConfigureAwait(false);
        }
        Events.Complete();
        await Database.DisposeAsync().ConfigureAwait(false);
        _stopping.Dispose();
        _changes.Dispose();
    }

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
        var store = Database.Settings;
        await store.SetAsync(SettingsScope, "maxActiveJobs", settings.MaxActiveJobs.ToString(System.Globalization.CultureInfo.InvariantCulture), secret: false, cancellationToken).ConfigureAwait(false);
        await store.SetAsync(SettingsScope, "connectionsPerJob", settings.ConnectionsPerJob.ToString(System.Globalization.CultureInfo.InvariantCulture), secret: false, cancellationToken).ConfigureAwait(false);
        await store.SetAsync(SettingsScope, "maxBytesPerSecond", settings.MaxBytesPerSecond.ToString(System.Globalization.CultureInfo.InvariantCulture), secret: false, cancellationToken).ConfigureAwait(false);
        await store.SetAsync(SettingsScope, "defaultDestination", settings.DefaultDestination?.OriginalString, secret: false, cancellationToken).ConfigureAwait(false);
        await store.SetAsync(SettingsScope, "pluginSources", JsonSerializer.Serialize(settings.PluginSources), secret: false, cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            if (!_settings.PluginSources.SequenceEqual(settings.PluginSources, StringComparer.Ordinal))
            {
                _catalog = new PluginCatalog(PluginsDirectory, settings.PluginSources);
            }
            _settings = settings;
        }
    }

    internal void SetLocationEntries(List<LocationEntry> entries)
    {
        lock (_lock)
        {
            _locationEntries = entries;
        }
    }

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        _settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        _catalog = new PluginCatalog(PluginsDirectory, _settings.PluginSources);

        _host = new PluginHost(new PluginHostOptions
        {
            PluginsDirectory = PluginsDirectory,
            DataDirectory = Path.Combine(_data, "plugin-data"),
            Settings = Database.Settings
        });
        _host.AddBuiltIn(BuiltInId, RegisterBuiltIn);
        foreach (var builtIn in _options.BuiltIns)
        {
            _host.AddBuiltIn(builtIn.Id, builtIn.Register);
        }
        var set = await _host.LoadAsync(await LoadDisabledAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        SetLocationEntries([.. (await Database.LoadLocationsAsync(cancellationToken).ConfigureAwait(false)).Select(stored => new LocationEntry(stored, Problem: null))]);
        RefreshLocations();

        var engineOptions = new NaqelEngineOptions();
        set.ApplyTo(engineOptions);
        var managerOptions = new JobManagerOptions
        {
            Store = Database.Jobs,
            Secrets = Database.Secrets,
            Locations = StorageLocations,
            MaxActiveJobs = _settings.MaxActiveJobs,
            TimeProvider = _options.TimeProvider
        };
        var engine = new NaqelEngine(engineOptions);
        managerOptions.Engines.Add(engine);
        managerOptions.Observers.Add(new EventRelay(Events));
        set.ApplyTo(managerOptions);

        _manager = new JobManager(managerOptions);
        _manager.Interactions.Asked += question => Events.Publish(new InteractionAsked { Time = Now, Interaction = InteractionOperations.ToInfo(question) });
        _manager.Interactions.Ended += question => Events.Publish(new InteractionEnded { Time = Now, InteractionId = question.Id });
        await _manager.StartAsync(cancellationToken).ConfigureAwait(false);
        _host.Bind(_manager.Accounts);
        _runtime = new PluginRuntime(_host, _manager, engine);
        if (_settings.MaxBytesPerSecond > 0)
        {
            await _manager.SetEngineLimitsAsync(new EngineLimits { MaxBytesPerSecond = _settings.MaxBytesPerSecond }, cancellationToken).ConfigureAwait(false);
        }
        _progress = Task.Run(ReportProgressAsync, CancellationToken.None);
    }

    private void RegisterBuiltIn(IPluginRegistry registry)
    {
        registry.AddStorageKind(FolderKind, "Folder", [new SettingDefinition("path", "Folder", SettingKind.Text)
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
        });
        registry.AddSourceResolver(StorageLocations, ResolverRole.Site);
        registry.AddTargetResolver(StorageLocations, ResolverRole.Site);
        if (_options.LocalFiles)
        {
            registry.AddSourceResolver(new FileSourceResolver(), ResolverRole.Protocol);
            registry.AddTargetResolver(new FileTargetResolver(), ResolverRole.Protocol);
        }
    }

    private async Task<NaqelSettings> LoadSettingsAsync(CancellationToken cancellationToken)
    {
        var values = await Database.Settings.GetAllAsync(SettingsScope, cancellationToken).ConfigureAwait(false);
        var settings = new NaqelSettings { PluginSources = _options.DefaultPluginSources };
        if (values.TryGetValue("maxActiveJobs", out var maxActiveJobs) && int.TryParse(maxActiveJobs, System.Globalization.CultureInfo.InvariantCulture, out var jobs) && jobs > 0)
        {
            settings = settings with { MaxActiveJobs = jobs };
        }
        if (values.TryGetValue("connectionsPerJob", out var perJob) && int.TryParse(perJob, System.Globalization.CultureInfo.InvariantCulture, out var connections) && connections > 0)
        {
            settings = settings with { ConnectionsPerJob = connections };
        }
        if (values.TryGetValue("maxBytesPerSecond", out var maxBytes) && long.TryParse(maxBytes, System.Globalization.CultureInfo.InvariantCulture, out var bytes) && bytes >= 0)
        {
            settings = settings with { MaxBytesPerSecond = bytes };
        }
        if (values.TryGetValue("defaultDestination", out var destination) && Uri.TryCreate(destination, UriKind.Absolute, out var uri))
        {
            settings = settings with { DefaultDestination = uri };
        }
        if (values.TryGetValue("pluginSources", out var sources) && JsonSerializer.Deserialize<List<string>>(sources) is { } list)
        {
            settings = settings with { PluginSources = list };
        }
        return settings;
    }

    // Makes each location's storage through the plugin that offers its kind now: as Naqel starts, and whenever a plugin
    // loads or unloads. A location whose kind no plugin offers, or whose storage can't be made, stays kept and listed,
    // and works again once its plugin is back. Says whether a location changed.
    internal bool RefreshLocations()
    {
        var kinds = PluginSet.StorageKinds;
        var changed = false;
        var entries = new List<LocationEntry>();
        foreach (var entry in LocationEntries)
        {
            var stored = entry.Stored;
            var kind = kinds.FirstOrDefault(kind => kind.Kind == stored.Kind);
            if (kind != null && kind == entry.Kind)
            {
                entries.Add(entry);
                continue;
            }
            changed = true;
            StorageLocations.Remove(stored.Name);
            if (kind == null)
            {
                entries.Add(new LocationEntry(stored, $"No plugin offers storage of the kind {stored.Kind}"));
                continue;
            }
            try
            {
                StorageLocations.Add(stored.Name, kind.Create(LocationOperations.AllSettings(stored)), stored.Mode);
                entries.Add(new LocationEntry(stored, Problem: null, kind));
            }
#pragma warning disable CA1031 // A plugin's storage can fail in any way; the location is listed with why
            catch (Exception ex)
#pragma warning restore CA1031
            {
                entries.Add(new LocationEntry(stored, $"Its storage couldn't be made: {ex.Message}"));
            }
        }
        SetLocationEntries(entries);
        return changed;
    }

    // The plugins the user turned off
    internal async Task<IReadOnlyList<string>> LoadDisabledAsync(CancellationToken cancellationToken)
    {
        var values = await Database.Settings.GetAllAsync(SettingsScope, cancellationToken).ConfigureAwait(false);
        return values.TryGetValue("disabledPlugins", out var text) && JsonSerializer.Deserialize<List<string>>(text) is { } list ? list : [];
    }

    internal async Task SaveDisabledAsync(IEnumerable<string> disabled, CancellationToken cancellationToken) =>
        await Database.Settings.SetAsync(SettingsScope, "disabledPlugins", JsonSerializer.Serialize(disabled.Order(StringComparer.Ordinal).ToList()), secret: false, cancellationToken).ConfigureAwait(false);

    // A few times a second, the progress of the jobs that moved since the last report
    private async Task ReportProgressAsync()
    {
        var last = new Dictionary<string, JobSnapshot>(StringComparer.Ordinal);
        using var timer = new PeriodicTimer(_options.ProgressInterval, _options.TimeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(_stopping.Token).ConfigureAwait(false))
            {
                var jobs = Manager.Jobs;
                var moved = new List<JobProgress>();
                foreach (var job in jobs)
                {
                    if (last.TryGetValue(job.Id, out var before) && ReferenceEquals(before, job.Progress))
                    {
                        continue;
                    }
                    last[job.Id] = job.Progress;
                    // A job just added has no progress yet; its JobChanged said so
                    if (before != null || !ReferenceEquals(job.Progress, JobSnapshot.Empty))
                    {
                        moved.Add(new JobProgress(job.Id, job.Progress));
                    }
                }
                foreach (var gone in last.Keys.Where(id => !jobs.Any(job => job.Id == id)).ToList())
                {
                    last.Remove(gone);
                }
                if (moved.Count > 0)
                {
                    Events.Publish(new JobsProgressed { Time = Now, Jobs = moved });
                }
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Stopping
        }
    }

    /// <summary>
    /// Turns the manager's job events into the contracts' events.
    /// </summary>
    private sealed class EventRelay(EventHub events) : IJobObserver
    {
        public Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
        {
            events.Publish(new JobChanged { Time = jobEvent.Time, Kind = jobEvent.Kind, Job = jobEvent.Job, PreviousState = jobEvent.PreviousState });
            return Task.CompletedTask;
        }
    }
}

/// <summary>
/// A storage location as kept, and why it isn't available, if it isn't, or the kind its storage was made with.
/// </summary>
internal sealed record LocationEntry(StoredLocation Stored, string? Problem, StorageKind? Kind = null);
