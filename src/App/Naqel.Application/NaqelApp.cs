using Naqel.Contracts;
using Naqel.Data;
using Naqel.Files;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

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

    private readonly NaqelAppOptions _options;
    private readonly string _data;
    private readonly CancellationTokenSource _stopping = new();
    private readonly SemaphoreSlim _changes = new(1, 1);
    private readonly Lock _lock = new();
    private JobManager? _manager;
    private string? _engineNames;
    private PluginHost? _host;
    private PluginRuntime? _runtime;
    private AppEnvironment? _environment;
    private List<LocationEntry> _locationEntries = [];
    private Task? _progress;
    private bool _disposed;

    private NaqelApp(NaqelAppOptions options, string data, NaqelDatabase database)
    {
        _options = options;
        _data = data;
        Database = database;
        AppSettings = new AppSettingsStore(database.Settings, options.DefaultPluginSources);
        PluginSources = new PluginSources(PluginsDirectory, options.BundledPlugins, AppSettings);
        Events = new EventHub(capacity: 10_000);
        Jobs = new JobOperations(this);
        Locations = new LocationOperations(this);
        Interactions = new InteractionOperations(this);
        Accounts = new AccountOperations(this);
        Plugins = new PluginOperations(this);
        Engines = new EngineOperations(this);
        Resolvers = new ResolverOperations(this);
        KeptFiles = new KeptFiles(this, Path.Combine(data, "kept-files"));
        Settings = new SettingsOperations(this);
        Rules = new DestinationRules(this);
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
    public IEngineOperations Engines { get; }

    /// <inheritdoc />
    public IResolverOperations Resolvers { get; }

    /// <inheritdoc />
    public ISettingsOperations Settings { get; }

    internal NaqelAppOptions Options => _options;

    internal NaqelDatabase Database { get; }

    internal EventHub Events { get; }

    internal AppSettingsStore AppSettings { get; }

    internal PluginSources PluginSources { get; }

    internal KeptFiles KeptFiles { get; }

    internal JobManager Manager => _manager ?? throw new InvalidOperationException("Naqel didn't start");

    internal PluginHost Host => _host ?? throw new InvalidOperationException("Naqel didn't start");

    internal PluginSet PluginSet => Host.Current;

    internal PluginRuntime Runtime => _runtime ?? throw new InvalidOperationException("Naqel didn't start");

    internal StorageLocations StorageLocations { get; } = new();

    internal string PluginsDirectory => Path.Combine(_data, "plugins");

    internal DateTimeOffset Now => _options.TimeProvider.GetUtcNow();

    internal DateTimeOffset LocalNow => _options.TimeProvider.GetLocalNow();

    internal DestinationRules Rules { get; }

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
        await AppSettings.SaveAsync(settings, cancellationToken).ConfigureAwait(false);
        // The plugins speak the language the settings choose, from their next word on
        _environment?.SetLanguage(settings.Language);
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
        await AppSettings.LoadAsync(cancellationToken).ConfigureAwait(false);
        await PluginSources.InstallBundledAsync(cancellationToken).ConfigureAwait(false);
        var settings = AppSettings.Current;

        _environment = new AppEnvironment(_options.Version, settings.Language);
        _host = new PluginHost(new PluginHostOptions
        {
            PluginsDirectory = PluginsDirectory,
            DataDirectory = Path.Combine(_data, "plugin-data"),
            Settings = Database.Settings,
            Entries = Database.PluginEntries,
            Environment = _environment
        });
        _host.AddBuiltIn(BuiltInId, RegisterBuiltIn);
        foreach (var builtIn in _options.BuiltIns)
        {
            _host.AddBuiltIn(builtIn.Id, builtIn.Register);
        }
        var set = await _host.LoadAsync(await AppSettings.LoadDisabledPluginsAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        SetLocationEntries([.. (await Database.LoadLocationsAsync(cancellationToken).ConfigureAwait(false)).Select(stored => new LocationEntry(stored, Problem: null))]);
        RefreshLocations();
        KeptFiles.Start(StorageLocations);

        var engineOptions = new NaqelEngineOptions();
        set.ApplyTo(engineOptions);
        var managerOptions = new JobManagerOptions
        {
            Store = Database.Jobs,
            Secrets = Database.Secrets,
            Locations = StorageLocations,
            LocalFiles = _options.LocalFiles,
            MaxActiveJobs = settings.MaxActiveJobs,
            MaxActiveJobsPerHost = settings.MaxActiveJobsPerHost,
            HandOver = settings.HandOverToEngines,
            ResolverOrder = settings.ResolverOrder,
            Placement = Rules,
            TimeProvider = _options.TimeProvider
        };
        var engine = new NaqelEngine(engineOptions);
        managerOptions.Engines.Add(engine);
        managerOptions.Observers.Add(new EventRelay(Events));
        managerOptions.Observers.Add(KeptFiles);
        set.ApplyTo(managerOptions);

        _manager = new JobManager(managerOptions);
        _manager.Interactions.Asked += question => Events.Publish(new InteractionAsked { Time = Now, Interaction = InteractionInfoOf(question) });
        _manager.Interactions.Ended += question => Events.Publish(new InteractionEnded { Time = Now, InteractionId = question.Id });
        // An observer that fails, such as a plugin's notifications, fails nothing else, but says why where warnings go
        _manager.ObserverFailed += (observer, jobEvent, exception) => System.Diagnostics.Trace.TraceWarning(
            $"{observer.GetType().FullName} failed on transfer {jobEvent.Job.Id} ({jobEvent.Kind}): {exception.Message}");
        _manager.Faulted += exception => System.Diagnostics.Trace.TraceWarning($"Naqel couldn't take in what an engine or a question said, or an engine that files moved: {exception.Message}");
        // Before the jobs that go on start, as a plugin may need an account for them, such as to take their links at all
        _host.Bind(_manager.Accounts);
        _host.Bind(((JobOperations)Jobs).AddForPluginAsync);
        await _manager.StartAsync(cancellationToken).ConfigureAwait(false);
        KeptFiles.Sweep();
        _runtime = new PluginRuntime(_host, _manager, engine);
        if (await _runtime.RejectFailedAsync().ConfigureAwait(false))
        {
            RefreshLocations();
        }
        RefreshEngines();
        await MakeDefaultLocationAsync(cancellationToken).ConfigureAwait(false);
        if (settings.MaxBytesPerSecond > 0)
        {
            await _manager.SetEngineLimitsAsync(new EngineLimits { MaxBytesPerSecond = settings.MaxBytesPerSecond }, cancellationToken).ConfigureAwait(false);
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

    // The engines as the manager has them now, each with the plugin it comes from
    internal IReadOnlyList<EngineInfo> EngineInfos() =>
        [.. Manager.Engines.Select(engine => new EngineInfo(engine.Name, engine.Title)
        {
            Capabilities = engine.Capabilities,
            Facts = FactsOf(engine),
            PluginId = PluginIdOf(registrations => registrations.Engines.Contains(engine))
        })];

    // The plugin that registered something, whose catalogs word what it says; null for Naqel's own
    internal string? PluginIdOf(Func<PluginRegistrations, bool> registered) =>
        PluginSet.Plugins.FirstOrDefault(plugin => registered(plugin.Registrations))?.Manifest.Id is { } id && id != BuiltInId ? id : null;

    // The plugin a resolver comes from: an engine's, or one a plugin added
    internal string? PluginIdOf(string resolver) =>
        PluginIdOf(registrations => registrations.AddedResolvers.Any(added => added.Name == resolver) || registrations.Engines.Any(engine => engine.Name == resolver));

    // The plugin a question is from, as far as Naqel knows it: a job's, its resolver's; one while signing in, the service's
    internal InteractionInfo InteractionInfoOf(PendingInteraction pending) => new(pending.Id, pending.Request, pending.Asked)
    {
        PluginId = pending.Request.JobId is { } jobId
            ? Manager.Find(jobId) is { } job ? PluginIdOf(job.Resolver) : null
            : pending.Service is { } service ? PluginIdOf(registrations => registrations.AccountProviders.Any(provider => provider.Service == service)) : null
    };

    // An engine's facts, or none when it fails to say, which mustn't stop the others' or the jobs' progress
    private static IReadOnlyList<EngineFact> FactsOf(ITransferEngine engine)
    {
        try
        {
            return engine.Facts;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return [];
        }
    }

    // Whether the engines or the resolvers changed since this was last asked, as a plugin loaded or unloaded, or their order did
    internal bool RefreshEngines()
    {
        var names = string.Join('\n', [.. Manager.Engines.Select(engine => engine.Name), "", .. Manager.Resolvers.All.Select(resolver => resolver.Name)]);
        var changed = _engineNames != null && names != _engineNames;
        _engineNames = names;
        return changed;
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
                entries.Add(new LocationEntry(stored, $"{stored.Kind} storage isn't available. Install a plugin that provides it"));
                continue;
            }
            try
            {
                StorageLocations.Add(stored.Name, kind.Create(LocationOperations.AllSettings(stored)));
                entries.Add(new LocationEntry(stored, Problem: null, kind));
            }
#pragma warning disable CA1031 // A plugin's storage can fail in any way; the location is listed with why
            catch (Exception ex)
#pragma warning restore CA1031
            {
                entries.Add(new LocationEntry(stored, $"Couldn't set up the storage: {ex.Message}"));
            }
        }
        SetLocationEntries(entries);
        return changed;
    }

    // The Downloads location, made once, on the first start that can make it, and the default unless one is set
    private async Task MakeDefaultLocationAsync(CancellationToken cancellationToken)
    {
        const string Name = "downloads";
        if (_options.DefaultLocation is not { } folder || await AppSettings.IsDefaultLocationMadeAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }
        if (LocationEntries.All(entry => entry.Stored.Name != Name))
        {
            try
            {
                Directory.CreateDirectory(folder);
                await Locations.AddAsync(new AddLocationRequest(Name, FolderKind) { Settings = new Dictionary<string, string> { ["path"] = Path.GetFullPath(folder) } }, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NaqelException)
            {
                // Tried again on the next start
                System.Diagnostics.Trace.TraceWarning($"The location {Name} couldn't be made at {folder}: {ex.Message}");
                return;
            }
        }
        if (AppSettings.Current.DefaultDestination == null)
        {
            await Settings.SetAsync(AppSettings.Current with { DefaultDestination = StorageLocations.UriOf(Name) }, cancellationToken).ConfigureAwait(false);
        }
        await AppSettings.SetDefaultLocationMadeAsync(cancellationToken).ConfigureAwait(false);
    }

    // A few times a second, the progress of the jobs that moved since the last report
    private async Task ReportProgressAsync()
    {
        var last = new Dictionary<string, JobSnapshot>(StringComparer.Ordinal);
        var lastFacts = new Dictionary<string, IReadOnlyList<EngineFact>>(StringComparer.Ordinal);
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
                // Every job is in it now, so there are more only where some are gone
                if (last.Count > jobs.Count)
                {
                    var there = jobs.Select(job => job.Id).ToHashSet(StringComparer.Ordinal);
                    foreach (var gone in last.Keys.Where(id => !there.Contains(id)).ToList())
                    {
                        last.Remove(gone);
                    }
                }
                if (moved.Count > 0)
                {
                    Events.Publish(new JobsProgressed { Time = Now, Jobs = moved });
                }

                // And the engines whose facts changed
                var changed = new List<EngineFacts>();
                foreach (var engine in Manager.Engines)
                {
                    var facts = FactsOf(engine);
                    if (lastFacts.TryGetValue(engine.Name, out var before) && before.SequenceEqual(facts))
                    {
                        continue;
                    }
                    lastFacts[engine.Name] = facts;
                    if (before != null || facts.Count > 0)
                    {
                        changed.Add(new EngineFacts(engine.Name, facts));
                    }
                }
                if (changed.Count > 0)
                {
                    Events.Publish(new EnginesProgressed { Time = Now, Engines = changed });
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
