using System.Collections.Concurrent;
using System.Threading.Channels;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// Runs jobs on engines: picks the engine for each new job, keeps a queue so only so many transfer at once, runs the
/// completion steps, tells observers what happens, and keeps everything in the job store so it survives a restart.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Call <see cref="StartAsync"/> once before anything else; it starts the engines and brings back the jobs
/// the store kept. Jobs that were transferring wait in the queue again; paused, failed and completed jobs stay so.</item>
/// <item>Commands such as adding or pausing a job run one at a time, in the order they're called.</item>
/// <item>Only so many jobs run at once from one host, where the settings or a site's plugin say so
/// (<see cref="JobHost"/>); jobs from other hosts pass those that wait for it.</item>
/// <item>A job that's asked to come back later (<see cref="JobError.RetryDelay"/>, from <see cref="ShortestWait"/> on)
/// waits in the queue without holding a place, and is then tried again, but not for longer than
/// <see cref="LongestWait"/> without moving anything.</item>
/// <item>Disposing the manager stops the engines, which keep what they need to continue the jobs on the next start.</item>
/// <item>Engines, observers and completion steps can be added and removed while it runs, as plugins load and unload.
/// An engine can't be removed while a job of its runs.</item>
/// </list>
/// </remarks>
public sealed class JobManager : IAsyncDisposable
{
    /// <summary>The shortest wait a job is taken off its place for; an engine waits for less itself, or fails.</summary>
    public static readonly TimeSpan ShortestWait = TimeSpan.FromSeconds(30);

    /// <summary>How long a job is tried again and again without moving anything before it fails.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromDays(7);

    // Where the rules placed a job, among its engine's state, so it stays there however the rules change
    private const string PlacedKey = "naqel.placed";

    private const string StepDataPrefix = "naqel.step.";

    // What the options held, copied, so the manager keeps no reference to them, nor through them to a plugin unloaded
    // since
    private readonly StorageLocations _locations;
    private readonly bool _localFiles;
    private volatile bool _handsOver;
    private readonly IJobPlacement? _placement;
    // The jobs the rules place, read by their engines while the manager holds its lock
    private readonly ConcurrentDictionary<string, ManagedJob> _byRules = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private List<IJobObserver>? _initialObservers;
    private readonly IJobStore _store;
    private readonly SemaphoreSlim _lock = new(1, 1);
    // The user's moves of files take turns
    private readonly SemaphoreSlim _moves = new(1, 1);
    private readonly List<ManagedJob> _jobs = [];
    private readonly Channel<ManagerMessage> _reports = Channel.CreateUnbounded<ManagerMessage>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Interactions _interactions;
    private readonly Accounts _accounts;
    private readonly CancellationTokenSource _shutdown = new();
    // Goes off when the first of the jobs that wait may be tried again
    private readonly ITimer _waits;
    private readonly List<ObserverQueue> _observers = [];
    private readonly ConcurrentDictionary<Task, bool> _steps = new();
    private volatile ITransferEngine[] _engines;
    private volatile string[] _resolverOrder;
    private volatile ICompletionStep[] _completionSteps;
    private EngineHost? _engineHost;
    private volatile JobInfo[] _published = [];
    private Task? _reportLoop;
    // Completed jobs whose finished files may continue with another engine, in the order they completed (HandOver)
    private ObserverQueue? _handOver;
    private int _maxActiveJobs;
    private int _maxActiveJobsPerHost;
    private bool _started;
    private bool _disposed;

    /// <summary>
    /// A manager for the engines, observers, completion steps and store in <paramref name="options"/>.
    /// </summary>
    public JobManager(JobManagerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _locations = options.Locations;
        _localFiles = options.LocalFiles;
        _time = options.TimeProvider;
        _initialObservers = [.. options.Observers];
        _handsOver = options.HandOver;
        _placement = options.Placement;
        if (options.Engines.Count == 0)
        {
            throw new ArgumentException("A manager needs at least one engine", nameof(options));
        }
        if (options.Engines.Select(engine => engine.Name).Distinct(StringComparer.Ordinal).Count() != options.Engines.Count)
        {
            throw new ArgumentException("Every engine needs a name of its own", nameof(options));
        }
        _store = options.Store;
        _engines = [.. options.Engines];
        _resolverOrder = [.. options.ResolverOrder];
        _completionSteps = [.. options.CompletionSteps];
        _maxActiveJobs = options.MaxActiveJobs;
        _maxActiveJobsPerHost = options.MaxActiveJobsPerHost;
        _interactions = new Interactions(options.TimeProvider, jobId => _reports.Writer.TryWrite(new AttentionChange(jobId)));
        _waits = _time.CreateTimer(_ => _reports.Writer.TryWrite(new QueueChanged()), state: null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _accounts = new Accounts(options.Secrets, _interactions);
        foreach (var provider in options.AccountProviders)
        {
            _accounts.AddProvider(provider);
        }
    }

    /// <summary>
    /// Raised when an observer threw while handling an event. The observer still gets the next events.
    /// </summary>
    public event Action<IJobObserver, JobEvent, Exception>? ObserverFailed;

    /// <summary>
    /// Raised when the manager couldn't take in something an engine or a question reported, such as when the job store
    /// failed to save; the manager goes on with what comes next.
    /// </summary>
    public event Action<Exception>? Faulted;

    /// <summary>
    /// Every job, in the order they were added, as they are now. Safe to read from any thread.
    /// </summary>
    public IReadOnlyList<JobInfo> Jobs => _published;

    /// <summary>
    /// Whether a job's finished files that another engine takes, such as a torrent file downloaded over HTTP, continue
    /// as that engine's jobs (<see cref="JobManagerOptions.HandOver"/>). Changes take effect for jobs that complete after.
    /// </summary>
    public bool HandsOver
    {
        get => _handsOver;
        set => _handsOver = value;
    }

    /// <summary>
    /// The engines, in the order new jobs are offered to them.
    /// </summary>
    public IReadOnlyList<ITransferEngine> Engines => _engines;

    /// <summary>
    /// The engines that couldn't start with the manager, and why, for their owner to dispose of: the manager goes on without
    /// them, and their jobs wait as those of an engine that was removed do.
    /// </summary>
    public IReadOnlyList<EngineFailure> FailedEngines { get; private set; } = [];

    /// <summary>
    /// The resolvers a job can go to, in the order a new one is offered to them while none is chosen for it: the engines, and
    /// before Naqel's own those plugins added to it, but as <see cref="ResolverOrder"/> says.
    /// </summary>
    public IReadOnlyList<JobResolver> Resolvers
    {
        get
        {
            var resolvers = _engines.SelectMany(engine => (IEnumerable<JobResolver>)
                [.. engine is NaqelEngine own ? own.AddedResolvers.Select(added => new JobResolver(own, added)) : [], new JobResolver(engine)]).ToList();
            var order = _resolverOrder;
            if (order.Length == 0)
            {
                return resolvers;
            }
            // One the order doesn't name yet, as its plugin is new, goes before Naqel's own, which would take most links from it
            var last = Array.IndexOf(order, NaqelEngine.EngineName) is >= 0 and var own ? own : order.Length;
            return [.. resolvers.OrderBy(resolver => Array.IndexOf(order, resolver.Name) is >= 0 and var place ? place : last - 0.5)];
        }
    }

    /// <summary>
    /// The names of the resolvers in the order the user wants; empty for the engines' order. It counts for jobs added from
    /// then on.
    /// </summary>
    public IReadOnlyList<string> ResolverOrder
    {
        get => _resolverOrder;
        set => _resolverOrder = [.. value ?? throw new ArgumentNullException(nameof(value))];
    }

    /// <summary>
    /// How many jobs may transfer at once.
    /// </summary>
    public int MaxActiveJobs => Volatile.Read(ref _maxActiveJobs);

    /// <summary>
    /// How many jobs may transfer at once from one host, 0 for no limit.
    /// </summary>
    public int MaxActiveJobsPerHost => Volatile.Read(ref _maxActiveJobsPerHost);

    /// <summary>
    /// The storage locations jobs save to and read from; they can be added and removed at any time.
    /// </summary>
    public StorageLocations Locations => _locations;

    /// <summary>
    /// The questions waiting for the user's answer.
    /// </summary>
    public Interactions Interactions => _interactions;

    /// <summary>
    /// The user's accounts.
    /// </summary>
    public Accounts Accounts => _accounts;

    /// <summary>
    /// The job with <paramref name="jobId"/>, as it is now, or <c>null</c>.
    /// </summary>
    public JobInfo? Find(string jobId) => Array.Find(_published, job => job.Id == jobId);

    /// <summary>
    /// Starts the engines, brings back the jobs the store kept, and starts the queue.
    /// </summary>
    /// <exception cref="InvalidOperationException">The manager already started</exception>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
            {
                throw new InvalidOperationException("The manager already started");
            }

            foreach (var observer in _initialObservers!)
            {
                _observers.Add(new ObserverQueue(observer, OnObserverFailed, _shutdown.Token));
            }
            _initialObservers = null;
            _handOver = new ObserverQueue(new HandOver(this), OnObserverFailed, _shutdown.Token);
            _reportLoop = Task.Run(ProcessReportsAsync, CancellationToken.None);

            await _accounts.LoadAsync(cancellationToken).ConfigureAwait(false);
            _engineHost = new EngineHost(_reports.Writer, _store, _interactions, _locations, _localFiles, PlaceAsync);
            var failed = new List<EngineFailure>();
            foreach (var engine in _engines)
            {
                try
                {
                    await engine.StartAsync(_engineHost, cancellationToken).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // A plugin's engine can fail in any way, and mustn't keep the others from running their jobs
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    failed.Add(new EngineFailure(engine, ex));
                }
            }
            FailedEngines = failed;
            _engines = [.. _engines.Where(engine => failed.All(failure => failure.Engine != engine))];

            foreach (var stored in await _store.LoadAsync(cancellationToken).ConfigureAwait(false))
            {
                await RestoreAsync(stored, cancellationToken).ConfigureAwait(false);
            }
            _started = true;
            Publish();
            await ScheduleAsync().ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Adds a job, which waits in the queue until it may start. It goes to the resolver named <paramref name="resolver"/>, or
    /// else to the first that takes <paramref name="reference"/> (<see cref="Resolvers"/>).
    /// </summary>
    /// <param name="reference">What to transfer, such as a link or a folder</param>
    /// <param name="destination">Where to put it, such as a folder</param>
    /// <param name="labels">Labels for the job, if any</param>
    /// <param name="limits">The job's own limits, if any</param>
    /// <param name="writeMode">What the job's writes do when a file is there already</param>
    /// <param name="resolver">The name of the resolver for it, one that takes <paramref name="reference"/> or can be
    /// chosen for any link (<see cref="JobResolver.AnyLink"/>), or <c>null</c> for the first that takes it</param>
    /// <param name="resolverSettings">The job's own settings (<see cref="JobResolver.JobSettings"/>) for each resolver
    /// it may go to, by the resolver's name; the job keeps those of the one it goes to</param>
    /// <param name="data">What to keep with the job from the start (<see cref="JobInfo.Data"/>), if anything</param>
    /// <param name="cancellationToken">Stops adding</param>
    /// <returns>The job, as it was added</returns>
    /// <exception cref="TransferException">No resolver takes <paramref name="reference"/>, or the one named doesn't
    /// (<see cref="TransferErrorKind.Unsupported"/>)</exception>
    /// <exception cref="ArgumentException">There's no resolver named <paramref name="resolver"/>, or a setting isn't one of
    /// its jobs' or can't have its value</exception>
    public async Task<JobInfo> AddAsync(Uri reference, Uri destination, IEnumerable<string>? labels = null, JobLimits? limits = null,
        WriteMode writeMode = WriteMode.KeepBoth, string? resolver = null,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? resolverSettings = null, IReadOnlyDictionary<string, string>? data = null,
        CancellationToken cancellationToken = default) =>
        await AddAsync(Prepare(reference, destination, labels, limits, writeMode, resolver, resolverSettings, data), cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Adds a job that was checked, and starts it if it may start.
    /// </summary>
    /// <returns>The job, as it was added</returns>
    public async Task<JobInfo> AddAsync(PreparedJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var added = await AddToQueueAsync([job]).ConfigureAwait(false);
            await ScheduleAsync().ConfigureAwait(false);
            return added[0].Info;
        }
        finally
        {
            Publish();
            _lock.Release();
        }
    }

    /// <summary>
    /// Adds several jobs in one step: cancelled before it, none of them, and otherwise all. It doesn't wait for those that
    /// may start to do so, which can take an engine a while, such as to fetch a torrent.
    /// </summary>
    /// <returns>The jobs, in their order, all waiting in the queue</returns>
    public async Task<IReadOnlyList<JobInfo>> AddManyAsync(IReadOnlyCollection<PreparedJob> jobs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        if (jobs.Count == 0)
        {
            return [];
        }
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var added = await AddToQueueAsync(jobs).ConfigureAwait(false);
            _reports.Writer.TryWrite(new QueueChanged());
            return [.. added.Select(job => job.Info)];
        }
        finally
        {
            Publish();
            _lock.Release();
        }
    }

    // Once they're kept they're added, so from here on nobody but Naqel's end stops it
    private async Task<IReadOnlyList<ManagedJob>> AddToQueueAsync(IReadOnlyCollection<PreparedJob> jobs)
    {
        ThrowIfNotRunning();
        var now = Now;
        var added = jobs.Select(job => new ManagedJob(job.Info with { Added = now }, job.Engine, engineJobId: null)).ToList();
        await _store.AddAsync([.. added.Select(job => job.Stored)], _shutdown.Token).ConfigureAwait(false);
        foreach (var job in added)
        {
            _jobs.Add(job);
            TrackPlacement(job);
            Emit(JobEventKind.Added, job, previous: null);
        }
        return added;
    }

    /// <summary>
    /// Checks a job as adding it does, with the same parameters and exceptions, without adding it yet.
    /// </summary>
    public PreparedJob Prepare(Uri reference, Uri destination, IEnumerable<string>? labels = null, JobLimits? limits = null,
        WriteMode writeMode = WriteMode.KeepBoth, string? resolver = null,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? resolverSettings = null, IReadOnlyDictionary<string, string>? data = null)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(destination);
        var taker = ResolverFor(reference, destination, resolver);
        var settings = resolverSettings?.GetValueOrDefault(taker.Name) ?? new Dictionary<string, string>();
        if (JobSettingProblem(taker, settings) is { } problem)
        {
            throw new ArgumentException(problem, nameof(resolverSettings));
        }
        return Prepare(taker, reference, destination, labels, limits, writeMode, settings, data);
    }

    /// <summary>
    /// The resolver a job for <paramref name="reference"/> goes to: the one named, or else the first that takes it.
    /// </summary>
    /// <param name="reference">The link</param>
    /// <param name="destination">Where it goes, or <c>null</c> while that isn't known</param>
    /// <param name="name">The resolver's name, or <c>null</c></param>
    /// <exception cref="TransferException">No resolver takes <paramref name="reference"/>, or the one named doesn't
    /// (<see cref="TransferErrorKind.Unsupported"/>)</exception>
    /// <exception cref="ArgumentException">There's no resolver named <paramref name="name"/></exception>
    public JobResolver ResolverFor(Uri reference, Uri? destination = null, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (name == null)
        {
            return TakersOf(reference, destination).FirstOrDefault()
                ?? throw new TransferException($"No engine handles {reference}", TransferErrorKind.Unsupported, side: TransferSide.Source);
        }
        var named = Find(resolver => resolver.Name == name) ?? throw new ArgumentException($"There's no resolver {name}", nameof(name));
        return named.AnyLink || named.Takes(reference, destination)
            ? named
            : throw new TransferException($"The resolver {name} doesn't take {reference}", TransferErrorKind.Unsupported, side: TransferSide.Source);
    }

    // The resolvers that take a link while none is chosen for it, in order
    internal IEnumerable<JobResolver> TakersOf(Uri reference, Uri? destination) => Resolvers.Where(resolver => resolver.TakesByItself(reference, destination));

    private JobResolver? Find(Func<JobResolver, bool> which) => Resolvers.FirstOrDefault(which);

    /// <summary>
    /// Why a job of <paramref name="resolver"/> can't have <paramref name="settings"/>: a setting that isn't one of its jobs',
    /// or a value its kind can't have; <c>null</c> when it can.
    /// </summary>
    public static string? JobSettingProblem(JobResolver resolver, IReadOnlyDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var (key, value) in settings)
        {
            var definition = resolver.JobSettings.FirstOrDefault(setting => setting.Key == key);
            if (definition == null)
            {
                return $"The resolver {resolver.Name} has no setting {key} for a job";
            }
            if (!SettingValues.Fits(definition, value))
            {
                return $"A job's setting {key} can't be {value}";
            }
        }
        return null;
    }

    // A job for one resolver, such as the one a finished file is handed over to (HandOver)
    internal static PreparedJob Prepare(JobResolver resolver, Uri reference, Uri destination, IEnumerable<string>? labels = null, JobLimits? limits = null,
        WriteMode writeMode = WriteMode.KeepBoth, IReadOnlyDictionary<string, string>? settings = null, IReadOnlyDictionary<string, string>? data = null)
    {
        if (resolver.Engine.CannotSaveTo(destination) is { } why)
        {
            throw new ArgumentException(why, nameof(destination));
        }
        return new PreparedJob(new JobInfo
        {
            Id = Guid.NewGuid().ToString("N"),
            Reference = reference,
            Destination = destination,
            Engine = resolver.Engine.Name,
            Resolver = resolver.Name,
            Limits = limits ?? JobLimits.None,
            WriteMode = writeMode,
            Settings = new Dictionary<string, string>(settings ?? new Dictionary<string, string>(), StringComparer.Ordinal),
            Labels = new HashSet<string>(labels ?? [], StringComparer.Ordinal),
            Data = new Dictionary<string, string>(data ?? new Dictionary<string, string>(), StringComparer.Ordinal)
        }, resolver.Engine);
    }

    /// <summary>
    /// Pauses a job, so it continues where it stopped when resumed. A queued job stays out of the queue until then.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    /// <exception cref="InvalidOperationException">The job is finishing, completed or failed</exception>
    /// <exception cref="NotSupportedException">The job's engine can't pause</exception>
    public Task PauseAsync(string jobId, CancellationToken cancellationToken = default) => WithJobAsync(jobId, async job =>
    {
        switch (job.Info.State)
        {
            case JobState.Paused:
                return;
            case JobState.Finishing or JobState.Completed or JobState.Failed:
                throw new InvalidOperationException($"A job that is {job.Info.State} can't be paused");
            case JobState.Queued:
                break;
            default:
                if (job.EngineJob != null)
                {
                    if (!job.Engine!.Capabilities.Pause)
                    {
                        throw new NotSupportedException($"The engine {job.Engine.Name} can't pause jobs");
                    }
                    await job.EngineJob.PauseAsync(_shutdown.Token).ConfigureAwait(false);
                }
                break;
        }
        // One that waited to be tried again waits for the user instead
        var paused = job.Info with { State = JobState.Paused, WaitsUntil = null, Error = job.Info.WaitsUntil == null ? job.Info.Error : null };
        await ChangeAsync(job, paused, JobEventKind.StateChanged).ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>
    /// Continues a paused job, or tries a failed one again, or one that waits to be tried again; it waits in the queue for
    /// its turn. A job that failed in a completion step goes on with that step.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    /// <exception cref="InvalidOperationException">The job completed</exception>
    public Task ResumeAsync(string jobId, CancellationToken cancellationToken = default) => WithJobAsync(jobId, async job =>
    {
        switch (job.Info.State)
        {
            case JobState.Completed or JobState.Seeding:
                throw new InvalidOperationException("A completed job can't be resumed");
            case JobState.Paused or JobState.Failed when job.Engine == null:
                throw new InvalidOperationException($"The engine {job.Info.Engine} isn't available");
            case JobState.Failed when job.Info.Progress.ContentComplete:
                await BeginFinishingAsync(job).ConfigureAwait(false);
                break;
            case JobState.Queued when job.Info.WaitsUntil != null:
                job.WaitingSince = null;
                await ChangeAsync(job, job.Info with { WaitsUntil = null, Error = null }, JobEventKind.StateChanged).ConfigureAwait(false);
                break;
            case JobState.Paused or JobState.Failed:
                job.WaitingSince = null;
                await ChangeAsync(job, job.Info with { State = JobState.Queued, Error = null }, JobEventKind.StateChanged).ConfigureAwait(false);
                break;
        }
    }, cancellationToken);

    /// <summary>
    /// Has a job that doesn't run go to another resolver, such as one that failed with the first: it starts over in the
    /// queue, without what it transferred before and the settings chosen for the first.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    /// <exception cref="InvalidOperationException">The job runs, or completed</exception>
    /// <exception cref="TransferException">The resolver doesn't take the job's link (<see cref="TransferErrorKind.Unsupported"/>)</exception>
    /// <exception cref="ArgumentException">There's no resolver named <paramref name="resolver"/>, or its engine can't save
    /// to the job's destination</exception>
    public Task SetResolverAsync(string jobId, string resolver, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return WithJobAsync(jobId, async job =>
        {
            if (job.Info.State is not (JobState.Failed or JobState.Paused or JobState.Queued))
            {
                throw new InvalidOperationException($"A job that is {job.Info.State} can't go to another resolver");
            }
            var taker = ResolverFor(job.Info.Reference, job.Info.Destination, resolver);
            if (taker.Engine.CannotSaveTo(job.Info.Destination) is { } why)
            {
                throw new ArgumentException(why, nameof(resolver));
            }
            if (job.EngineJob is { } before)
            {
                await before.RemoveAsync(job.Engine!.Capabilities.DeleteData, _shutdown.Token).ConfigureAwait(false);
            }
            job.EngineJob = null;
            job.EngineJobId = null;
            job.Engine = taker.Engine;
            job.EngineState = JobState.Queued;
            job.WaitingSince = null;
            await _store.ClearEngineStateAsync(jobId, _shutdown.Token).ConfigureAwait(false);
            await ChangeAsync(job, job.Info with
            {
                Engine = taker.Engine.Name,
                Resolver = taker.Name,
                Settings = new Dictionary<string, string>(StringComparer.Ordinal),
                Progress = JobSnapshot.Empty,
                State = JobState.Queued,
                Error = null,
                WaitsUntil = null
            }, JobEventKind.StateChanged).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>
    /// Stops a job for good and forgets it. With <paramref name="deleteData"/>, its engine also deletes what it
    /// transferred.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    /// <exception cref="NotSupportedException">The job's engine can't delete what it transferred</exception>
    public Task RemoveAsync(string jobId, bool deleteData = false, CancellationToken cancellationToken = default) => WithJobAsync(jobId, async job =>
    {
        if (deleteData && job.Engine is { Capabilities.DeleteData: false } engine)
        {
            throw new NotSupportedException($"The engine {engine.Name} can't delete what its jobs transferred");
        }
        if (job.Finishing is { } finishing)
        {
            await finishing.CancelAsync().ConfigureAwait(false);
        }
        _interactions.CancelFor(job.Info.Id);
        // A completed job isn't taken back after a restart, until its engine has to delete what it transferred
        if (deleteData && job.EngineJob == null && job.Engine != null && job.EngineJobId is { } engineJobId)
        {
            job.EngineJob = await job.Engine.AttachAsync(job.Request, engineJobId, _shutdown.Token).ConfigureAwait(false);
        }
        if (job.EngineJob != null)
        {
            await job.EngineJob.RemoveAsync(deleteData, _shutdown.Token).ConfigureAwait(false);
        }
        _jobs.Remove(job);
        _byRules.TryRemove(job.Info.Id, out _);
        await _store.DeleteAsync(job.Info.Id, _shutdown.Token).ConfigureAwait(false);
        Emit(JobEventKind.Removed, job, previous: null);
    }, cancellationToken);

    /// <summary>
    /// What a job is doing now, as its engine shows it (<see cref="IEngineJob.GetViewAsync"/>); <c>null</c> when its
    /// engine shows none, or it isn't with its engine, as one queued or done before Naqel started.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    public async Task<PluginView?> GetViewAsync(string jobId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jobId);
        IEngineJob? engineJob;
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfNotRunning();
            var job = _jobs.Find(job => job.Info.Id == jobId) ?? throw new KeyNotFoundException($"There's no job {jobId}");
            engineJob = job.Engine is { Capabilities.JobViews: true } ? job.EngineJob : null;
        }
        finally
        {
            _lock.Release();
        }
        // Asked again and again, so not while holding up everything else
        return engineJob == null ? null : await engineJob.GetViewAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes a job's own limits, also while it runs.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    /// <exception cref="NotSupportedException">The job's engine can't limit single jobs</exception>
    public Task SetJobLimitsAsync(string jobId, JobLimits limits, CancellationToken cancellationToken = default) => WithJobAsync(jobId, async job =>
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (job.Engine is { Capabilities.JobLimits: false } engine)
        {
            throw new NotSupportedException($"The engine {engine.Name} can't limit single jobs");
        }
        if (job.EngineJob != null)
        {
            await job.EngineJob.SetLimitsAsync(limits, _shutdown.Token).ConfigureAwait(false);
        }
        job.Info = job.Info with { Limits = limits };
        await SaveAsync(job).ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>
    /// Changes the limits of every engine that can limit its jobs together. Each engine gets the whole limit.
    /// </summary>
    public async Task SetEngineLimitsAsync(EngineLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfNotRunning();
            foreach (var engine in _engines.Where(engine => engine.Capabilities.EngineLimits))
            {
                await engine.SetLimitsAsync(limits, _shutdown.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Changes how many jobs may transfer at once. More start queued jobs at once; fewer let running jobs finish.
    /// </summary>
    public Task SetMaxActiveJobsAsync(int maxActiveJobs, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxActiveJobs);
        return SetMaximumAsync(() => Volatile.Write(ref _maxActiveJobs, maxActiveJobs), cancellationToken);
    }

    /// <summary>
    /// Changes how many jobs may transfer at once from one host, 0 for no limit, as
    /// <see cref="SetMaxActiveJobsAsync"/> does for all of them.
    /// </summary>
    public Task SetMaxActiveJobsPerHostAsync(int maxActiveJobsPerHost, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxActiveJobsPerHost);
        return SetMaximumAsync(() => Volatile.Write(ref _maxActiveJobsPerHost, maxActiveJobsPerHost), cancellationToken);
    }

    /// <summary>
    /// Starts the queued jobs that may start now, such as after a plugin's setting for how many run at once from its host
    /// changed, which the queue otherwise sees only once a job ends.
    /// </summary>
    public Task CheckQueueAsync(CancellationToken cancellationToken = default) => SetMaximumAsync(() => { }, cancellationToken);

    private async Task SetMaximumAsync(Action set, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfNotRunning();
            set();
            await ScheduleAsync().ConfigureAwait(false);
        }
        finally
        {
            Publish();
            _lock.Release();
        }
    }

    /// <summary>
    /// Replaces a job's labels.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    public Task SetLabelsAsync(string jobId, IEnumerable<string> labels, CancellationToken cancellationToken = default) => WithJobAsync(jobId, async job =>
    {
        ArgumentNullException.ThrowIfNull(labels);
        job.Info = job.Info with { Labels = new HashSet<string>(labels, StringComparer.Ordinal) };
        await SaveAsync(job).ConfigureAwait(false);
        Emit(JobEventKind.DataChanged, job, previous: null);
    }, cancellationToken);

    /// <summary>
    /// Keeps <paramref name="value"/> under <paramref name="key"/> in a job's data, or deletes it when it's <c>null</c>.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    public Task SetDataAsync(string jobId, string key, string? value, CancellationToken cancellationToken = default) => WithJobAsync(jobId, async job =>
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        job.Info = job.Info with { Data = WithData(job.Info.Data, [new(key, value)]) };
        await SaveAsync(job).ConfigureAwait(false);
        Emit(JobEventKind.DataChanged, job, previous: null);
    }, cancellationToken);

    /// <summary>
    /// Adds an engine while the manager runs, such as a plugin's. It's offered new jobs before the engines the manager
    /// has, and takes back the jobs it ran before, which were waiting for it.
    /// </summary>
    /// <exception cref="InvalidOperationException">An engine of that name is there already</exception>
    public async Task AddEngineAsync(ITransferEngine engine, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(engine);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfNotRunning();
            if (_engines.Any(known => known.Name == engine.Name))
            {
                throw new InvalidOperationException($"There's an engine {engine.Name} already");
            }
            await engine.StartAsync(_engineHost!, cancellationToken).ConfigureAwait(false);
            _engines = [engine, .. _engines];
            foreach (var job in _jobs.Where(job => job.Engine == null && job.Info.Engine == engine.Name))
            {
                job.Engine = engine;
                await AttachAsync(job, engine, cancellationToken).ConfigureAwait(false);
            }
            await ScheduleAsync().ConfigureAwait(false);
        }
        finally
        {
            Publish();
            _lock.Release();
        }
    }

    /// <summary>
    /// Removes an engine while the manager runs, such as when its plugin unloads, and stops it. Its jobs stay, waiting
    /// for it to come back: paused ones can't be resumed, and queued ones fail, until it does.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such engine</exception>
    /// <exception cref="PluginInUseException">A job of the engine runs</exception>
    public async Task RemoveEngineAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfNotRunning();
            var engine = _engines.FirstOrDefault(known => known.Name == name) ?? throw new KeyNotFoundException($"There's no engine {name}");
            var running = _jobs.Where(job => job.Engine == engine && IsRunning(job.Info.State)).Select(job => job.Info).ToList();
            if (running.Count > 0)
            {
                throw new PluginInUseException($"The engine {name} runs {running.Count} job(s)", running);
            }
            _engines = [.. _engines.Where(known => known != engine)];
            foreach (var job in _jobs.Where(job => job.Engine == engine))
            {
                job.Engine = null;
                job.EngineJob = null;
            }
            await engine.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            Publish();
            _lock.Release();
        }
    }

    /// <summary>
    /// Adds an observer while the manager runs; it hears the events from now on.
    /// </summary>
    public async Task AddObserverAsync(IJobObserver observer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observer);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfNotRunning();
            _observers.Add(new ObserverQueue(observer, OnObserverFailed, _shutdown.Token));
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Removes an observer while the manager runs, once it has handled the events it already has.
    /// </summary>
    public async Task RemoveObserverAsync(IJobObserver observer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ObserverQueue? queue;
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            queue = _observers.Find(known => known.Observer == observer);
            if (queue != null)
            {
                _observers.Remove(queue);
            }
        }
        finally
        {
            _lock.Release();
        }
        if (queue != null)
        {
            await queue.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Adds a completion step while the manager runs, after the others; jobs that finish from now on run it.
    /// </summary>
    public void AddCompletionStep(ICompletionStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        lock (_steps)
        {
            _completionSteps = [.. _completionSteps, step];
        }
    }

    /// <summary>
    /// Removes a completion step while the manager runs; jobs finishing meanwhile finish the step if they began it.
    /// </summary>
    public void RemoveCompletionStep(ICompletionStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        lock (_steps)
        {
            _completionSteps = [.. _completionSteps.Where(known => known != step)];
        }
    }

    /// <summary>
    /// Whether a job in <paramref name="state"/> is running: its engine works on it, or its completion steps run.
    /// </summary>
    public static bool IsRunning(JobState state) =>
        IsActive(state) || state is JobState.Finishing or JobState.Seeding;

    /// <summary>
    /// Stops the queue, the observers and the engines. The engines keep what they need to continue their jobs, and
    /// the store keeps the jobs as they were, so the next start goes on with them.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }
        finally
        {
            _lock.Release();
        }

        await _shutdown.CancelAsync().ConfigureAwait(false);
        await _waits.DisposeAsync().ConfigureAwait(false);
        _reports.Writer.TryComplete();
        if (_reportLoop != null)
        {
            await _reportLoop.ConfigureAwait(false);
        }
        await Task.WhenAll(_steps.Keys).ConfigureAwait(false);
        foreach (var observer in _observers)
        {
            await observer.StopAsync().ConfigureAwait(false);
        }
        if (_handOver != null)
        {
            await _handOver.StopAsync().ConfigureAwait(false);
        }
        foreach (var engine in _engines)
        {
            await engine.DisposeAsync().ConfigureAwait(false);
        }
        _shutdown.Dispose();
    }

    private DateTimeOffset Now => _time.GetUtcNow();

    private void ThrowIfNotRunning()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_started)
        {
            throw new InvalidOperationException("Start the manager first");
        }
    }

    private async Task WithJobAsync(string jobId, Func<ManagedJob, Task> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobId);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfNotRunning();
            var job = _jobs.Find(job => job.Info.Id == jobId) ?? throw new KeyNotFoundException($"There's no job {jobId}");
            await action(job).ConfigureAwait(false);
            await ScheduleAsync().ConfigureAwait(false);
        }
        finally
        {
            Publish();
            _lock.Release();
        }
    }

    // A job that was running when the app stopped waits in the queue again; its engine gets it back paused
    private async Task RestoreAsync(StoredJob stored, CancellationToken cancellationToken)
    {
        var engine = _engines.FirstOrDefault(engine => engine.Name == stored.Job.Engine);
        var job = new ManagedJob(stored.Job, engine, stored.EngineJobId);
        _jobs.Add(job);
        TrackPlacement(job);

        if (engine == null)
        {
            if (job.Info.State is not (JobState.Completed or JobState.Seeding))
            {
                job.Info = job.Info with
                {
                    State = JobState.Failed,
                    Error = new JobError(TransferErrorKind.Unsupported, $"The engine {stored.Job.Engine} isn't available", IsTransient: false)
                };
                await SaveAsync(job).ConfigureAwait(false);
            }
            return;
        }

        if (!await AttachAsync(job, engine, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var state = job.Info.State switch
        {
            JobState.Paused or JobState.Failed or JobState.Completed or JobState.Finishing => job.Info.State,
            _ => JobState.Queued
        };
        if (state != job.Info.State)
        {
            job.Info = job.Info with { State = state };
        }
        if (state == JobState.Queued)
        {
            // One that waited to be tried again is tried now
            job.Info = job.Info with { WaitsUntil = null, Error = null };
        }
        await SaveAsync(job).ConfigureAwait(false);
        if (state == JobState.Finishing)
        {
            StartSteps(job);
        }
    }

    // The engine takes back a job it ran before; false when it failed to, and the job failed
    private async Task<bool> AttachAsync(ManagedJob job, ITransferEngine engine, CancellationToken cancellationToken)
    {
        if (job.Info.State != JobState.Completed && job.EngineJobId is { } engineJobId)
        {
            try
            {
                job.EngineJob = await engine.AttachAsync(job.Request, engineJobId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // One job the engine can't take back doesn't keep the others from starting
                job.Info = job.Info with { State = JobState.Failed, Error = JobError.From(ex) };
                await SaveAsync(job).ConfigureAwait(false);
                return false;
            }
            if (job.EngineJob == null)
            {
                // The engine forgot the job; it starts over
                job.EngineJobId = null;
            }
        }
        return true;
    }

    // Starts queued jobs, in the order they were added, while fewer than allowed transfer; those that wait for a time,
    // or for another from their host to end, are passed over until then
    private async Task ScheduleAsync()
    {
        var now = Now;
        var active = _jobs.Count(job => IsActive(job.Info.State));
        Dictionary<string, int>? activeByHost = null;
        foreach (var job in _jobs.Where(job => job.Info.State == JobState.Queued && !(job.Info.WaitsUntil > now)).ToList())
        {
            if (active >= MaxActiveJobs || _shutdown.IsCancellationRequested)
            {
                break;
            }
            activeByHost ??= _jobs.Where(running => IsActive(running.Info.State)).Select(running => HostOf(running)?.Name).OfType<string>()
                .CountBy(name => name, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
            var host = HostOf(job);
            if (host != null && (host.MaxActiveJobs ?? MaxActiveJobsPerHost) is > 0 and var most && activeByHost.GetValueOrDefault(host.Name) >= most)
            {
                continue;
            }
            await StartJobAsync(job).ConfigureAwait(false);
            if (IsActive(job.Info.State))
            {
                active++;
                if (host != null)
                {
                    activeByHost[host.Name] = activeByHost.GetValueOrDefault(host.Name) + 1;
                }
            }
        }
        if (!_shutdown.IsCancellationRequested)
        {
            var next = _jobs.Where(job => job.Info.State == JobState.Queued && job.Info.WaitsUntil > now).Min(job => job.Info.WaitsUntil);
            // Rounded up, as a timer that goes off a moment early would find the job still waiting
            _waits.Change(next is { } until ? until - now + TimeSpan.FromMilliseconds(1) : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    // Where a job's content comes from, as its resolver says, or else the host in its link; none for this side's own files
    // and a link without one, such as a magnet link
    private JobHost? HostOf(ManagedJob job)
    {
        var reference = job.Info.Reference;
        try
        {
            if (job.Engine != null && Find(resolver => resolver.Name == job.Info.Resolver)?.HostOf(reference) is { Name.Length: > 0 } host)
            {
                return host;
            }
        }
#pragma warning disable CA1031 // A plugin that can't say mustn't stop the queue
        catch (Exception)
#pragma warning restore CA1031
        {
            // The link's own, then
        }
        if (!reference.IsAbsoluteUri || reference.IsFile || reference.Scheme == StorageLocations.Scheme || reference.IdnHost is not { Length: > 0 } name)
        {
            return null;
        }
        return new JobHost(name.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? name[4..] : name);
    }

    private void TrackPlacement(ManagedJob job)
    {
        if (job.Info.Data.ContainsKey(JobData.ByRules))
        {
            _byRules[job.Info.Id] = job;
        }
    }

    /// <summary>
    /// Moves or renames something in a location with <paramref name="move"/>, keeping the jobs in step: completed ones find
    /// their files where they are now, and one that shares them, such as a torrent, stops for the move and goes on after.
    /// </summary>
    /// <typeparam name="T">What moving it answers</typeparam>
    /// <param name="planned">What's to be moved, and where to</param>
    /// <param name="deleting">Whether it's to be deleted there, which it can't be while a job shares it</param>
    /// <param name="move">Moves it in its storage, and says where it is then, which may differ from what was planned</param>
    /// <param name="cancellationToken">Stops waiting for the move before</param>
    /// <exception cref="FilesInUseException">A job that isn't completed reads or saves it, or one shares it that's to be
    /// deleted; nothing was moved</exception>
    public async Task<T> MoveFilesAsync<T>(ItemMove planned, bool deleting, Func<Task<(T Result, string Path)>> move, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentNullException.ThrowIfNull(move);
        // One after another, but the storage's part, which may take a while, holds up nothing else
        await _moves.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var affected = new List<(ManagedJob Job, IReadOnlyList<string> Files)>();
            var sharing = new List<ManagedJob>();
            var stopped = new List<ManagedJob>();
            try
            {
                await UnderLockAsync(async () =>
                {
                    ThrowIfNotRunning();
                    var inUse = new List<JobInfo>();
                    foreach (var job in _jobs)
                    {
                        var completed = IsCompleted(job.Info);
                        IReadOnlyList<string> files = planned.PathOf(job.Info.Destination) != null && job is { Engine: { } engine, EngineJobId: { } engineJobId }
                            ? await engine.FilesOfAsync(job.Request, engineJobId, _shutdown.Token).ConfigureAwait(false)
                            : [];
                        var saves = planned.PathOf(job.Info.Destination) is { } folder && planned.Moves(folder);
                        // What a job copies or uploads, or a folder that's in
                        var reads = planned.PathOf(job.Info.Reference) is { } source && (planned.Moves(source) || source.Length == 0 || planned.From.StartsWith(source + "/", StringComparison.Ordinal));
                        var has = files.Any(planned.Moves);
                        if (!completed && (saves || reads || has))
                        {
                            inUse.Add(job.Info);
                        }
                        else if (saves || has)
                        {
                            affected.Add((job, files));
                            // Also one just starting to again, as after another move, which only its engine knows yet
                            if (has && (job.Info.State == JobState.Seeding || job.EngineJob is { } live && IsRunning(live.Snapshot.State)))
                            {
                                sharing.Add(job);
                            }
                        }
                    }
                    if (inUse.Count > 0)
                    {
                        throw new FilesInUseException($"{planned.From} is used by {inUse.Count} job(s) that aren't completed", inUse);
                    }
                    if (deleting && sharing.Count > 0)
                    {
                        throw new FilesInUseException($"{planned.From} is shared by {sharing.Count} job(s)", [.. sharing.Select(job => job.Info)]) { Sharing = true };
                    }
                    foreach (var job in sharing.Where(job => job.EngineJob != null))
                    {
                        stopped.Add(job);
                        await job.EngineJob!.PauseAsync(_shutdown.Token).ConfigureAwait(false);
                    }
                }).ConfigureAwait(false);
                var (result, path) = await move().ConfigureAwait(false);
                var moved = planned with { To = path };
                await UnderLockAsync(async () =>
                {
                    foreach (var (job, files) in affected.Where(each => _jobs.Contains(each.Job)))
                    {
                        try
                        {
                            if (job is { Engine: { } engine, EngineJobId: { } engineJobId })
                            {
                                await engine.FilesMovedAsync(job.Request, engineJobId, moved, _shutdown.Token).ConfigureAwait(false);
                            }
                        }
                        catch (Exception ex) when (!_shutdown.IsCancellationRequested)
                        {
                            // It's moved already: one job that couldn't follow mustn't keep the others from it
                            OnFaulted(ex);
                        }
                        job.Info = Moved(job.Info, files, moved);
                        await SaveAsync(job).ConfigureAwait(false);
                        Emit(JobEventKind.DataChanged, job, previous: null);
                    }
                }).ConfigureAwait(false);
                return result;
            }
            finally
            {
                // Also where it never came to the move, as one of them couldn't stop
                await UnderLockAsync(async () =>
                {
                    foreach (var job in stopped.Where(job => _jobs.Contains(job) && job.EngineJob != null))
                    {
                        try
                        {
                            await job.EngineJob!.ResumeAsync(_shutdown.Token).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (!_shutdown.IsCancellationRequested)
                        {
                            // The others go on
                            OnFaulted(ex);
                        }
                    }
                }).ConfigureAwait(false);
            }
        }
        finally
        {
            _moves.Release();
        }
    }

    // Done with all it has, whether or not it still shares it
    private static bool IsCompleted(JobInfo job) =>
        job.State is JobState.Completed or JobState.Seeding || job.State == JobState.Paused && job.Progress.ContentComplete;

    // A job as it says where it saved after a move of some of its files
    private static JobInfo Moved(JobInfo job, IReadOnlyList<string> files, ItemMove move) => job with
    {
        Destination = move.Of(job.Destination),
        Progress = job.Progress with
        {
            Files = [.. job.Progress.Files.Select(file => files.Where(move.Moves).Select(path => move.Shown(file.Location, path)).FirstOrDefault(shown => shown != file.Location) is { } shown
                ? file with { Location = shown }
                : file)]
        }
    };

    private async Task UnderLockAsync(Func<Task> action)
    {
        await _lock.WaitAsync(_shutdown.Token).ConfigureAwait(false);
        try
        {
            await action().ConfigureAwait(false);
        }
        finally
        {
            Publish();
            _lock.Release();
        }
    }

    // Where a job's content goes, now its engine knows what it holds. An engine asks also while it adds the job, under the
    // manager's lock, so this takes none: where the job goes is kept at once, and the job says so with the next messages.
    private async Task<Uri> PlaceAsync(JobRequest request, JobContent content, CancellationToken cancellationToken)
    {
        if (!_byRules.TryGetValue(request.JobId, out var job))
        {
            return request.Destination;
        }
        var destination = await _store.GetEngineStateAsync(request.JobId, PlacedKey, cancellationToken).ConfigureAwait(false) is { } kept ? new Uri(kept) : null;
        if (destination == null)
        {
            destination = job.Engine is { } engine && _placement?.Place(job.Info, engine, content) is { } placed ? placed : request.Destination;
            await _store.SetEngineStateAsync(request.JobId, PlacedKey, destination.OriginalString, cancellationToken).ConfigureAwait(false);
        }
        _reports.Writer.TryWrite(new JobPlaced(request.JobId, destination));
        return destination;
    }

    private async Task StartJobAsync(ManagedJob job)
    {
        try
        {
            job.StartedAfter = ManagerMessage.Last;
            if (job.Engine == null)
            {
                throw new InvalidOperationException($"The engine {job.Info.Engine} isn't available");
            }
            if (job.EngineJob == null)
            {
                job.EngineJob = await job.Engine!.AddAsync(job.Request, _shutdown.Token).ConfigureAwait(false);
                job.EngineJobId = job.EngineJob.Id;
            }
            else
            {
                await job.EngineJob.ResumeAsync(_shutdown.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (!_shutdown.IsCancellationRequested)
        {
            await FailAsync(job, JobError.From(ex)).ConfigureAwait(false);
            return;
        }

        // The engine's reports take it from here; until the first arrives, the job is preparing
        job.Info = job.Info with { Progress = job.EngineJob.Snapshot };
        await ChangeAsync(job, job.Info with { State = JobState.Preparing, WaitsUntil = null, Error = null }, JobEventKind.Started).ConfigureAwait(false);
    }

    private async Task ProcessReportsAsync()
    {
        try
        {
            await foreach (var message in _reports.Reader.ReadAllAsync(_shutdown.Token).ConfigureAwait(false))
            {
                await _lock.WaitAsync(_shutdown.Token).ConfigureAwait(false);
                try
                {
                    if (message is QueueChanged)
                    {
                        await ScheduleAsync().ConfigureAwait(false);
                        continue;
                    }
                    var job = _jobs.Find(job => job.Info.Id == message.JobId);
                    if (job == null)
                    {
                        continue;
                    }
                    var before = job.Info.State;
                    // A report from before the job last started, such as that it paused, says nothing about its new run
                    if (message is EngineReport report && job.EngineJob != null && report.Sequence > job.StartedAfter)
                    {
                        await ApplyAsync(job, report.Snapshot).ConfigureAwait(false);
                    }
                    else if (message is JobPlaced placed && job.Info.Destination != placed.Destination)
                    {
                        job.Info = job.Info with { Destination = placed.Destination };
                        await SaveAsync(job).ConfigureAwait(false);
                        Emit(JobEventKind.DataChanged, job, previous: null);
                    }
                    else if (message is AttentionChange)
                    {
                        await UpdateAttentionAsync(job).ConfigureAwait(false);
                    }
                    // Progress alone, which comes many times a second, changes nothing about what may start
                    if (job.Info.State != before)
                    {
                        await ScheduleAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !_shutdown.IsCancellationRequested)
                {
                    // One message that couldn't be taken in mustn't stop the ones after it
                    OnFaulted(ex);
                }
                finally
                {
                    Publish();
                    _lock.Release();
                }
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            // Shutting down
        }
    }

    // What an engine reports drives a running job's state; for a job the manager holds, such as a paused one, only
    // its progress counts
    private async Task ApplyAsync(ManagedJob job, JobSnapshot snapshot)
    {
        job.EngineState = snapshot.State;
        var info = job.Info with { Progress = snapshot };
        switch (job.Info.State)
        {
            case JobState.Queued or JobState.Paused or JobState.Failed or JobState.Finishing:
                job.Info = info;
                return;

            case JobState.Completed or JobState.Seeding:
                // After completing, only seeding starting or stopping changes the state
                var after = snapshot.State == JobState.Seeding ? JobState.Seeding : JobState.Completed;
                if (after != job.Info.State)
                {
                    await ChangeAsync(job, info with { State = after }, JobEventKind.StateChanged).ConfigureAwait(false);
                }
                else
                {
                    job.Info = info;
                }
                return;
        }

        if (snapshot.ContentComplete)
        {
            job.Info = info;
            await BeginFinishingAsync(job).ConfigureAwait(false);
        }
        else if (snapshot.State == JobState.Failed)
        {
            job.Info = info;
            await FailAsync(job, snapshot.Error ?? new JobError(TransferErrorKind.Unknown, "The engine reported a failure without an error", IsTransient: false)).ConfigureAwait(false);
        }
        else if (job.Attention > 0)
        {
            // The job waits for the user; it needs attention whatever the engine is doing meanwhile
            job.Info = info;
        }
        else if (snapshot.State is JobState.Completed or JobState.Seeding or JobState.Queued or JobState.Finishing)
        {
            // Not a state an engine reports without its content being complete; only the progress counts
            job.Info = info;
        }
        else if (snapshot.State != job.Info.State)
        {
            await ChangeAsync(job, info with { State = snapshot.State }, JobEventKind.StateChanged).ConfigureAwait(false);
        }
        else
        {
            job.Info = info;
        }
    }

    // A running job with a question waiting needs attention, and goes back to what its engine does once none waits
    private async Task UpdateAttentionAsync(ManagedJob job)
    {
        job.Attention = _interactions.CountFor(job.Info.Id);
        if (job.Attention > 0 && IsActive(job.Info.State) && job.Info.State != JobState.NeedsAttention)
        {
            await ChangeAsync(job, job.Info with { State = JobState.NeedsAttention }, JobEventKind.StateChanged).ConfigureAwait(false);
        }
        else if (job.Attention == 0 && job.Info.State == JobState.NeedsAttention && job.EngineState != JobState.NeedsAttention)
        {
            var state = IsActive(job.EngineState) ? job.EngineState : JobState.Preparing;
            await ChangeAsync(job, job.Info with { State = state }, JobEventKind.StateChanged).ConfigureAwait(false);
        }
    }

    private async Task BeginFinishingAsync(ManagedJob job)
    {
        await ChangeAsync(job, job.Info with { State = JobState.Finishing, Error = null }, JobEventKind.StateChanged).ConfigureAwait(false);
        StartSteps(job);
    }

    private void StartSteps(ManagedJob job)
    {
        var finishing = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        job.Finishing = finishing;
        var steps = Task.Run(() => RunStepsAsync(job, finishing), CancellationToken.None);
        _steps[steps] = true;
        _ = steps.ContinueWith(done => _steps.TryRemove(done, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    // The steps run outside the lock, so other jobs go on meanwhile; what they did is kept under it
    private async Task RunStepsAsync(ManagedJob job, CancellationTokenSource finishing)
    {
        try
        {
            foreach (var step in _completionSteps)
            {
                JobInfo before;
                await _lock.WaitAsync(finishing.Token).ConfigureAwait(false);
                try
                {
                    before = job.Info;
                }
                finally
                {
                    _lock.Release();
                }
                if (before.Data.ContainsKey(StepDataPrefix + step.Name))
                {
                    continue;
                }

                var context = new CompletionContext(before);
                Exception? failure = null;
                try
                {
                    await step.RunAsync(context, finishing.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (finishing.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failure = ex;
                }

                await _lock.WaitAsync(finishing.Token).ConfigureAwait(false);
                try
                {
                    var changes = context.TakeChanges().ToList();
                    if (failure == null)
                    {
                        changes.Add(new(StepDataPrefix + step.Name, "done"));
                    }
                    job.Info = job.Info with { Data = WithData(job.Info.Data, changes) };
                    if (failure != null)
                    {
                        // Its content is complete, so there's nothing to wait for in the queue
                        await ChangeAsync(job, job.Info with { State = JobState.Failed, Error = JobError.From(failure) }, JobEventKind.Failed).ConfigureAwait(false);
                        return;
                    }
                    await SaveAsync(job).ConfigureAwait(false);
                }
                finally
                {
                    Publish();
                    _lock.Release();
                }
            }

            await _lock.WaitAsync(finishing.Token).ConfigureAwait(false);
            try
            {
                var state = job.EngineState == JobState.Seeding ? JobState.Seeding : JobState.Completed;
                // A job that completed before, such as a seeding one after a restart, doesn't complete again
                var kind = job.Info.Completed == null ? JobEventKind.Completed : JobEventKind.StateChanged;
                await ChangeAsync(job, job.Info with { State = state, Completed = job.Info.Completed ?? Now }, kind).ConfigureAwait(false);
                await ScheduleAsync().ConfigureAwait(false);
            }
            finally
            {
                Publish();
                _lock.Release();
            }
        }
        // Shutting down cancels finishing a moment after the saves see it, as CancelAsync tells linked sources later
        catch (OperationCanceledException) when (finishing.IsCancellationRequested || _shutdown.IsCancellationRequested)
        {
            // Removed, or shutting down: a step that didn't finish runs again on the next start
        }
        finally
        {
            if (job.Finishing == finishing)
            {
                job.Finishing = null;
            }
            finishing.Dispose();
        }
    }

    // A job asked to come back later waits in the queue, unless it has only been waiting for too long; any other failed
    private Task FailAsync(ManagedJob job, JobError error)
    {
        if (error.RetryDelay is { } delay && delay >= ShortestWait && delay <= LongestWait)
        {
            var now = Now;
            if (job.WaitingSince == null || job.Info.Progress.Transferred > job.TransferredWhenWaiting)
            {
                job.WaitingSince = now;
                job.TransferredWhenWaiting = job.Info.Progress.Transferred;
            }
            if (now + delay - job.WaitingSince <= LongestWait)
            {
                return ChangeAsync(job, job.Info with { State = JobState.Queued, Error = error, WaitsUntil = now + delay }, JobEventKind.StateChanged);
            }
        }
        return ChangeAsync(job, job.Info with { State = JobState.Failed, Error = error }, JobEventKind.Failed);
    }

    private async Task ChangeAsync(ManagedJob job, JobInfo changed, JobEventKind kind)
    {
        var previous = job.Info.State;
        job.Info = changed;
        await SaveAsync(job).ConfigureAwait(false);
        Emit(kind, job, previous);
    }

    private Task SaveAsync(ManagedJob job) => _store.SaveAsync(job.Stored, _shutdown.Token);

    private void Emit(JobEventKind kind, ManagedJob job, JobState? previous)
    {
        var jobEvent = new JobEvent(kind, job.Info, Now) { PreviousState = previous };
        foreach (var observer in _observers)
        {
            observer.Post(jobEvent);
        }
        // Whether a job's files continue is decided as it completes
        if (kind == JobEventKind.Completed && _handsOver)
        {
            _handOver?.Post(jobEvent);
        }
    }

    private void OnObserverFailed(IJobObserver observer, JobEvent jobEvent, Exception exception)
    {
        try
        {
            ObserverFailed?.Invoke(observer, jobEvent, exception);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A handler's own failure mustn't stop the observer's events
        }
    }

    private void OnFaulted(Exception exception)
    {
        try
        {
            Faulted?.Invoke(exception);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A handler's own failure mustn't stop the manager
        }
    }

    private void Publish() => _published = [.. _jobs.Select(job => job.Info)];

    private static bool IsActive(JobState state) =>
        state is JobState.Preparing or JobState.Checking or JobState.Transferring or JobState.NeedsAttention;

    private static Dictionary<string, string> WithData(IReadOnlyDictionary<string, string> data, IEnumerable<KeyValuePair<string, string?>> changes)
    {
        var updated = new Dictionary<string, string>(data, StringComparer.Ordinal);
        foreach (var (key, value) in changes)
        {
            if (value == null)
            {
                updated.Remove(key);
            }
            else
            {
                updated[key] = value;
            }
        }
        return updated;
    }
}
