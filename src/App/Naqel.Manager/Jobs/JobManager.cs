using System.Collections.Concurrent;
using System.Diagnostics;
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
/// <item>A job whose location's storage is missing (<see cref="StorageLocations.Missing"/>), such as a share that isn't
/// mounted, waits in the queue with that as its error, for as long as it takes, and goes on by itself once it's back.</item>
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

    // For how many of its jobs, and how long, a command on several keeps everything else waiting at a time
    private const int MostInTurn = 200;
    private static readonly TimeSpan LongestTurn = TimeSpan.FromMilliseconds(100);

    // How long a plugin's observer or engine may take to stop as the plugin unloads; what hangs is left behind
    internal static readonly TimeSpan UnloadsWithin = TimeSpan.FromSeconds(10);

    // How long an engine may take as Naqel stops, such as to say goodbye to a torrent's trackers
    private static readonly TimeSpan StopsWithin = TimeSpan.FromSeconds(30);

    // Where the rules placed a job, among its engine's state, so it stays there however the rules change
    private const string PlacedKey = "naqel.placed";

    // What the options held, copied, so the manager keeps no reference to them, nor through them to a plugin unloaded
    // since
    private readonly StorageLocations _locations;
    private readonly StorageRoutes _routes;
    private volatile bool _startFollowUps;
    private volatile bool _checkSavedFiles;
    private volatile bool _prefersWorkFolder;
    private readonly IJobPlacement? _placement;
    // The jobs the rules place, read by their engines while the manager holds its lock
    private readonly ConcurrentDictionary<string, ManagedJob> _byRules = new(StringComparer.Ordinal);
    private List<IJobObserver>? _initialObservers;
    private readonly IJobStore _store;
    private readonly JobTable _jobs;
    private readonly FileMoves _moves;
    private readonly WrittenFiles _files;
    private readonly SavedFiles _saved;
    private readonly JobLinks _links;
    private readonly KeptLinkPasswords _passwords;
    private readonly WorkFolders _workFolders;
    private readonly DiskRoom _disks;
    private readonly Deliveries _deliveries;
    private readonly JobFolders _folders;
    private readonly JobSchedule _schedule;
    private readonly CompletionRunner _completion;
    private readonly Channel<ManagerMessage> _reports = Channel.CreateUnbounded<ManagerMessage>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Prompts _prompts;
    private readonly Accounts _accounts;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly List<ObserverQueue> _observers = [];
    private readonly TimeProvider _time;
    private volatile ITransferEngine[] _engines;
    private EngineHost? _engineHost;
    private Task? _reportLoop;
    // Completed jobs whose finished files may continue with another engine, in the order they completed (FollowUpStarter)
    private ObserverQueue? _followUps;

    /// <summary>
    /// A manager for the engines, observers, completion steps and store in <paramref name="options"/>.
    /// </summary>
    public JobManager(JobManagerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _locations = options.Locations;
        _routes = new StorageRoutes(options.Locations, options.LocalFiles, () => _engines?.OfType<NaqelEngine>().FirstOrDefault());
        _initialObservers = [.. options.Observers];
        _startFollowUps = options.StartFollowUps;
        _checkSavedFiles = options.CheckSavedFiles;
        _prefersWorkFolder = options.PrefersWorkFolder;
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
        _time = options.TimeProvider;
        _jobs = new JobTable(_store, options.TimeProvider, _shutdown.Token);
        _jobs.Emitted += Dispatch;
        _saved = new SavedFiles(_store, _routes);
        _links = new JobLinks(options.Secrets);
        _passwords = new KeptLinkPasswords(options.Secrets);
        _workFolders = new WorkFolders(options.WorkFolder, options.WorkFolderLimit, options.FormerWorkFolders, options.WorkFolderMissing, options.WorkFolderWithin, options.DiskOf, () => _reports.Writer.TryWrite(new QueueChanged()));
        _deliveries = new Deliveries(jobId => _jobs.Find(jobId)?.Limits ?? JobLimits.None, () => (_routes.Engine?.TransferOptions ?? TransferOptions.Default).MaxConnections);
        _moves = new FileMoves(_jobs, _saved, () => _reports.Writer.TryWrite(new QueueChanged()), OnFaulted);
        _files = new WrittenFiles(() => _reports.Writer.TryWrite(new QueueChanged()));
        _folders = new JobFolders(_locations, options.LocalFiles);
        _engines = [.. options.Engines];
        Resolvers = new ResolverCatalog(() => _engines, options.ResolverOrder);
        _disks = new DiskRoom(_jobs, _routes, _workFolders, options.DiskDetailsOf);
        _schedule = new JobSchedule(_jobs, Resolvers, _locations, _files, _workFolders, _disks, _routes, options.TimeProvider, () => _reports.Writer.TryWrite(new QueueChanged()))
        {
            MaxActive = options.MaxActiveJobs,
            MaxActivePerHost = options.MaxActiveJobsPerHost
        };
        _completion = new CompletionRunner(_jobs, options.CompletionSteps, _schedule.StartQueuedAsync, OnFaulted);
        _prompts = new Prompts(options.TimeProvider, jobId => _reports.Writer.TryWrite(new PromptChange(jobId)));
        _accounts = new Accounts(options.Secrets, _prompts);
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
    /// Raised when the manager couldn't take in something an engine or a prompt reported, such as when the job store
    /// failed to save; the manager goes on with what comes next.
    /// </summary>
    public event Action<Exception>? Faulted;

    /// <summary>
    /// Every job, in the order they were added, as they are now. Safe to read from any thread.
    /// </summary>
    public IReadOnlyList<JobInfo> Jobs => _jobs.Published;

    /// <summary>
    /// Whether a job's finished files that another engine takes, such as a torrent file downloaded over HTTP, continue
    /// as that engine's jobs (<see cref="JobManagerOptions.StartFollowUps"/>). Changes take effect for jobs that complete after.
    /// </summary>
    public bool StartFollowUps
    {
        get => _startFollowUps;
        set => _startFollowUps = value;
    }

    /// <summary>
    /// Whether the files jobs save are read back and compared (<see cref="JobManagerOptions.CheckSavedFiles"/>). Changes take
    /// effect for files whose transfer starts after.
    /// </summary>
    public bool CheckSavedFiles
    {
        get => _checkSavedFiles;
        set => _checkSavedFiles = value;
    }

    /// <summary>
    /// Whether jobs work in their folders also where they could do without (<see cref="JobManagerOptions.PrefersWorkFolder"/>).
    /// Changes take effect for what starts after.
    /// </summary>
    public bool PrefersWorkFolder
    {
        get => _prefersWorkFolder;
        set => _prefersWorkFolder = value;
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
    /// The resolvers a job can go to.
    /// </summary>
    public ResolverCatalog Resolvers { get; }

    /// <summary>
    /// How many jobs may transfer at once.
    /// </summary>
    public int MaxActiveJobs => _schedule.MaxActive;

    /// <summary>
    /// How many jobs may transfer at once from one host, 0 for no limit.
    /// </summary>
    public int MaxActiveJobsPerHost => _schedule.MaxActivePerHost;

    /// <summary>
    /// The storage locations jobs save to and read from; they can be added and removed at any time.
    /// </summary>
    public StorageLocations Locations => _locations;

    /// <summary>
    /// The prompts waiting for the user's response.
    /// </summary>
    public Prompts Prompts => _prompts;

    /// <summary>
    /// The user's accounts.
    /// </summary>
    public Accounts Accounts => _accounts;

    /// <summary>
    /// The job with <paramref name="jobId"/>, as it is now, or <c>null</c>.
    /// </summary>
    public JobInfo? Find(string jobId) => _jobs.Find(jobId);

    /// <summary>
    /// Starts the engines, brings back the jobs the store kept, and starts the queue.
    /// </summary>
    /// <exception cref="InvalidOperationException">The manager already started</exception>
    public Task StartAsync(CancellationToken cancellationToken = default) => _jobs.OpenAsync(async () =>
    {
        foreach (var observer in _initialObservers!)
        {
            _observers.Add(new ObserverQueue(observer, OnObserverFailed, _shutdown.Token));
        }
        _initialObservers = null;
        _followUps = new ObserverQueue(new FollowUpStarter(this), OnObserverFailed, _shutdown.Token);
        _reportLoop = Task.Run(ProcessReportsAsync, CancellationToken.None);

        await _accounts.LoadAsync(cancellationToken).ConfigureAwait(false);
        _engineHost = new EngineHost(_reports.Writer, _store, _prompts, _locations, _routes, _files, _saved, _workFolders, _deliveries, () => _checkSavedFiles, () => _prefersWorkFolder, PlaceAsync, _moves, _links);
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

        var kept = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        await _workFolders.OpenAsync(kept.Select(stored => stored.Job.Id).ToHashSet(StringComparer.Ordinal), cancellationToken).ConfigureAwait(false);
        await _jobs.TogetherAsync(async () =>
        {
            foreach (var stored in kept)
            {
                await RestoreAsync(stored, cancellationToken).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        await _schedule.StartQueuedAsync().ConfigureAwait(false);
    }, cancellationToken);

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
    /// chosen for any link (<see cref="JobResolver.AcceptsAnyLink"/>), or <c>null</c> for the first that takes it</param>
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
    public Task<JobInfo> AddAsync(PreparedJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        return _jobs.WhileRunningAsync(async () =>
        {
            var added = await AddToQueueAsync([job]).ConfigureAwait(false);
            await _schedule.StartQueuedAsync().ConfigureAwait(false);
            return added[0].Info;
        }, cancellationToken);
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
        return await _jobs.WhileRunningAsync(async () =>
        {
            var added = await AddToQueueAsync(jobs).ConfigureAwait(false);
            _reports.Writer.TryWrite(new QueueChanged());
            return (IReadOnlyList<JobInfo>)[.. added.Select(job => job.Info)];
        }, cancellationToken).ConfigureAwait(false);
    }

    // Once they're kept they're added, so from here on nobody but Naqel's end stops it
    private async Task<IReadOnlyList<ManagedJob>> AddToQueueAsync(IReadOnlyCollection<PreparedJob> jobs)
    {
        var now = _jobs.Now;
        var added = jobs.Select(job => LinkPasswords.Of(job.Info) is { } passwords
            ? new ManagedJob(KeptLinkPasswords.Marked(job.Info) with { Added = now }, job.Engine, engineJobId: null, passwords)
            : new ManagedJob(job.Info with { Added = now }, job.Engine, engineJobId: null)).ToList();
        foreach (var job in added)
        {
            if (job.Passwords is { } passwords)
            {
                await _passwords.KeepAsync(job.Info.Id, passwords, _shutdown.Token).ConfigureAwait(false);
            }
        }
        await _store.AddAsync([.. added.Select(job => job.Stored)], _shutdown.Token).ConfigureAwait(false);
        // Together, so thousands are told of once all are there
        await _jobs.TogetherAsync(() =>
        {
            foreach (var job in added)
            {
                _jobs.All.Add(job);
                TrackPlacement(job);
                _jobs.Emit(JobEventKind.Added, job);
            }
            return Task.CompletedTask;
        }).ConfigureAwait(false);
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
        var taker = Resolvers.Match(reference, destination, resolver);
        var settings = resolverSettings?.GetValueOrDefault(taker.Name) ?? new Dictionary<string, string>();
        if (taker.ValidateSettings(settings) is { } problem)
        {
            throw new ArgumentException(problem, nameof(resolverSettings));
        }
        return Prepare(taker, reference, destination, labels, limits, writeMode, settings, data);
    }

    /// <summary>
    /// Checks a job for one resolver that takes its link, with settings its jobs can have, which the caller checked.
    /// </summary>
    /// <exception cref="ArgumentException">There's no way from the resolver's engine to <paramref name="destination"/>
    /// (<see cref="CanSaveTo"/>)</exception>
    public PreparedJob Prepare(JobResolver resolver, Uri reference, Uri destination, IEnumerable<string>? labels = null, JobLimits? limits = null,
        WriteMode writeMode = WriteMode.KeepBoth, IReadOnlyDictionary<string, string>? settings = null, IReadOnlyDictionary<string, string>? data = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(reference);
        ThrowIfCannotSave(resolver.Engine, destination, nameof(destination));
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
    /// Whether an engine's jobs can save to <paramref name="destination"/>: whether its storage has what the engine needs of
    /// it (<see cref="ITransferEngine.Needs"/>), or there's a way around.
    /// </summary>
    public bool CanSaveTo(ITransferEngine engine, Uri destination)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(destination);
        return _routes.Find(engine.Needs, destination) != null;
    }

    /// <summary>
    /// Whether a job for <paramref name="reference"/> would save to <paramref name="destination"/> in the very folder it reads,
    /// so whatever it saved would be the folder's too.
    /// </summary>
    public bool SavesIntoItself(Uri reference, Uri destination)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(destination);
        return _routes.IsWithin(destination, reference);
    }

    private void ThrowIfCannotSave(ITransferEngine engine, Uri destination, string parameter)
    {
        if (!CanSaveTo(engine, destination))
        {
            throw new ArgumentException($"{engine.Title} can't save to {destination}", parameter);
        }
    }

    /// <summary>
    /// Pauses a job, so it continues where it stopped when resumed. A queued job stays out of the queue until then.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    /// <exception cref="InvalidOperationException">The job is finishing, completed or failed</exception>
    /// <exception cref="NotSupportedException">The job's engine can't pause</exception>
    public Task PauseAsync(string jobId, CancellationToken cancellationToken = default) => WithJobAsync(jobId, PauseAsync, cancellationToken);

    /// <summary>
    /// Pauses several jobs, each as <see cref="PauseAsync(string, CancellationToken)"/> does: those that wait first, so none
    /// of them starts in the place of one that was running.
    /// </summary>
    /// <returns>For those that couldn't be paused, by their ids, why</returns>
    public Task<IReadOnlyDictionary<string, Exception>> PauseManyAsync(IReadOnlyCollection<string> jobIds, CancellationToken cancellationToken = default) =>
        WithJobsAsync(jobIds, PauseAsync, cancellationToken);

    private async Task PauseAsync(ManagedJob job)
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
        // One that waited to be tried again, or for its storage, waits for the user instead
        var paused = job.Info with { State = JobState.Paused, WaitsUntil = null, Error = job.Info.State == JobState.Queued ? null : job.Info.Error };
        await _jobs.ChangeAsync(job, paused, JobEventKind.StateChanged).ConfigureAwait(false);
    }

    /// <summary>
    /// Continues a paused job, or tries a failed one again, or one that waits to be tried again; it waits in the queue for
    /// its turn. A job that failed in a completion step goes on with that step.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    /// <exception cref="InvalidOperationException">The job completed</exception>
    public Task ResumeAsync(string jobId, CancellationToken cancellationToken = default) => WithJobAsync(jobId, ResumeAsync, cancellationToken);

    /// <summary>
    /// Continues several jobs, each as <see cref="ResumeAsync(string, CancellationToken)"/> does.
    /// </summary>
    /// <returns>For those that couldn't be continued, by their ids, why</returns>
    public Task<IReadOnlyDictionary<string, Exception>> ResumeManyAsync(IReadOnlyCollection<string> jobIds, CancellationToken cancellationToken = default) =>
        WithJobsAsync(jobIds, ResumeAsync, cancellationToken);

    private async Task ResumeAsync(ManagedJob job)
    {
        switch (job.Info.State)
        {
            case JobState.Completed or JobState.Seeding:
                throw new InvalidOperationException("A completed job can't be resumed");
            case JobState.Paused or JobState.Failed when job.Engine == null:
                throw new InvalidOperationException($"The engine {job.Info.Engine} isn't available");
            case JobState.Failed when job.Info.Progress.ContentComplete:
                await _completion.BeginAsync(job).ConfigureAwait(false);
                break;
            case JobState.Queued when job.Info.WaitsUntil != null:
                job.WaitingSince = null;
                await _jobs.ChangeAsync(job, job.Info with { WaitsUntil = null, Error = null }, JobEventKind.StateChanged).ConfigureAwait(false);
                break;
            case JobState.Paused or JobState.Failed:
                job.WaitingSince = null;
                await _jobs.ChangeAsync(job, job.Info with { State = JobState.Queued, Error = null }, JobEventKind.StateChanged).ConfigureAwait(false);
                break;
        }
    }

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
            if (job.Info.Move)
            {
                // Only Naqel's own engine moves files, and starting over would delete what was moved
                throw new InvalidOperationException("A job that moves files can't go to another resolver");
            }
            var taker = Resolvers.Match(job.Info.Reference, job.Info.Destination, resolver);
            ThrowIfCannotSave(taker.Engine, job.Info.Destination, nameof(resolver));
            await TakeFromEngineAsync(job, deleteData: true).ConfigureAwait(false);
            job.EngineJobId = null;
            job.Engine = taker.Engine;
            job.EngineState = JobState.Queued;
            job.WaitingSince = null;
            await _store.ClearEngineStateAsync(jobId, _shutdown.Token).ConfigureAwait(false);
            await _links.ForgetAsync(jobId, _shutdown.Token).ConfigureAwait(false);
            await _jobs.ChangeAsync(job, job.Info with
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
    /// Stops a job for good and forgets it, with what its engine can't use anymore of an unfinished one. With
    /// <paramref name="deleteData"/>, its engine also deletes what it transferred. The folders made for what's deleted go
    /// with it, once they're empty. What a job moved (<see cref="JobInfo.Move"/>) stays, whatever <paramref name="deleteData"/>
    /// says, as it may be the only copy.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    /// <exception cref="NotSupportedException">The job's engine can't delete what it transferred</exception>
    public Task RemoveAsync(string jobId, bool deleteData = false, CancellationToken cancellationToken = default) =>
        WithJobAsync(jobId, job => RemoveAsync(job, deleteData), cancellationToken);

    /// <summary>
    /// Removes several jobs, each as <see cref="RemoveAsync(string, bool, CancellationToken)"/> does.
    /// </summary>
    /// <returns>For those that couldn't be removed, by their ids, why</returns>
    public Task<IReadOnlyDictionary<string, Exception>> RemoveManyAsync(IReadOnlyCollection<string> jobIds, bool deleteData = false, CancellationToken cancellationToken = default) =>
        WithJobsAsync(jobIds, job => RemoveAsync(job, deleteData), cancellationToken);

    private async Task RemoveAsync(ManagedJob job, bool deleteData)
    {
        deleteData &= !job.Info.Move;
        if (deleteData && job.Engine is { Capabilities.DeleteData: false } engine)
        {
            throw new NotSupportedException($"The engine {engine.Name} can't delete what its jobs transferred");
        }
        await TakeInPlaceAsync(job).ConfigureAwait(false);
        // Its files would stay, on the share that isn't there now, and nothing would know of them anymore
        foreach (var place in deleteData && job.EngineJobId != null ? [job.Info.Destination, .. JobData.LocationsMovedTo(job.Info.Data).Select(name => StorageLocations.UriOf(name))] : Array.Empty<Uri>())
        {
            if (await _locations.MissingAsync(place, fresh: true, _shutdown.Token).ConfigureAwait(false) is { } missing)
            {
                throw StorageLocations.Gone(missing, TransferSide.Target);
            }
        }
        if (job.Finishing is { } finishing)
        {
            await finishing.CancelAsync().ConfigureAwait(false);
        }
        _prompts.CancelFor(job.Info.Id);
        // A completed job isn't taken back after a restart, until its engine has to delete what it transferred
        if (deleteData && job.EngineJob == null && job.Engine != null && job.EngineJobId is { } engineJobId)
        {
            job.EngineJob = await job.Engine.AttachAsync(job.Request, engineJobId, _shutdown.Token).ConfigureAwait(false);
        }
        try
        {
            await TakeFromEngineAsync(job, deleteData).ConfigureAwait(false);
        }
        catch (Exception ex) when ((job.Info.State.IsActive() || job.Info.State == JobState.Finishing) && !_shutdown.IsCancellationRequested)
        {
            // It stopped, but is there still, to be removed again or to go on, which only the user decides
            await _jobs.ChangeAsync(job, job.Info with { State = JobState.Failed, Error = JobError.From(ex) }, JobEventKind.StateChanged).ConfigureAwait(false);
            throw;
        }
        _jobs.All.Remove(job);
        if (deleteData || !job.Info.IsCompleted())
        {
            await _folders.DeleteEmptyAsync(job.Info, _jobs.All.Select(other => other.Info), _shutdown.Token).ConfigureAwait(false);
        }
        _byRules.TryRemove(job.Info.Id, out _);
        await _links.ForgetAsync(job.Info.Id, _shutdown.Token).ConfigureAwait(false);
        await _passwords.ForgetAsync(job.Info.Id, _shutdown.Token).ConfigureAwait(false);
        await _jobs.ForgetAsync(job).ConfigureAwait(false);
    }

    // Has a job's engine forget it, with what it can't use anymore of an unfinished one, or with all it transferred; what the
    // job saved, the manager deletes itself, whatever the engine can
    private async Task TakeFromEngineAsync(ManagedJob job, bool deleteData)
    {
        if (job.EngineJob is { } engineJob)
        {
            await engineJob.RemoveAsync(deleteData && job.Engine!.Capabilities.DeleteData, _shutdown.Token).ConfigureAwait(false);
            job.EngineJob = null;
        }
        // It may have been placed until it stopped
        await TakeInPlaceAsync(job).ConfigureAwait(false);
        if (deleteData)
        {
            await _saved.DeleteAsync(job.Info, _shutdown.Token).ConfigureAwait(false);
        }
        else if (await _locations.MissingAsync(job.Info.Destination, fresh: true, _shutdown.Token).ConfigureAwait(false) == null)
        {
            await _saved.DeleteUnfinishedAsync(job.Info, _shutdown.Token).ConfigureAwait(false);
        }
        _saved.Forget(job.Info.Id);
        _files.Forget(job.Info.Id);
        await _workFolders.DeleteAsync(job.Info.Id, _shutdown.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// What a job is doing now, as its engine shows it (<see cref="IEngineJob.GetViewAsync"/>); <c>null</c> when its
    /// engine shows none, or it isn't with its engine, as one queued or done before Naqel started.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    public async Task<PluginView?> GetViewAsync(string jobId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jobId);
        var engineJob = await _jobs.WhileRunningAsync(() =>
        {
            var job = ManagedJobOf(jobId);
            return Task.FromResult(job.Engine is { Capabilities.JobViews: true } ? job.EngineJob : null);
        }, cancellationToken).ConfigureAwait(false);
        // Asked again and again, so not while holding up everything else
        return engineJob == null ? null : await engineJob.GetViewAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The links a job gets its content from (<see cref="IEngineJob.GetLinksAsync"/>), besides the one it was added with:
    /// what its engine says, or what was kept of a job its engine is done with.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    public async Task<IReadOnlyList<JobFileLinks>> GetLinksAsync(string jobId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jobId);
        var engineJob = await _jobs.WhileRunningAsync(() => Task.FromResult(ManagedJobOf(jobId).EngineJob), cancellationToken).ConfigureAwait(false);
        return engineJob != null && await engineJob.GetLinksAsync(cancellationToken).ConfigureAwait(false) is { Count: > 0 } links ? links : await _links.OfAsync(jobId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes a job's own limits, also while it runs.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    /// <exception cref="NotSupportedException">The job's engine can't limit single jobs</exception>
    public async Task SetJobLimitsAsync(string jobId, JobLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        await WithJobAsync(jobId, async job =>
        {
            if (job.Engine is { Capabilities.JobLimits: false } engine)
            {
                throw new NotSupportedException($"The engine {engine.Name} can't limit single jobs");
            }
            if (job.EngineJob != null)
            {
                await job.EngineJob.SetLimitsAsync(limits, _shutdown.Token).ConfigureAwait(false);
            }
            job.Info = job.Info with { Limits = limits };
            await _jobs.SaveAsync(job).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        // Only now does whoever looks at the job find its new limits, so none that begins meanwhile keeps the old ones
        _deliveries.Update(jobId);
    }

    /// <summary>
    /// Changes the limits of every engine that can limit its jobs together. Each engine gets the whole limit.
    /// </summary>
    public Task SetEngineLimitsAsync(EngineLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return _jobs.WhileRunningAsync(async () =>
        {
            foreach (var engine in _engines.Where(engine => engine.Capabilities.EngineLimits))
            {
                await engine.SetLimitsAsync(limits, _shutdown.Token).ConfigureAwait(false);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Changes how many jobs may transfer at once. More start queued jobs at once; fewer let running jobs finish.
    /// </summary>
    public Task SetMaxActiveJobsAsync(int maxActiveJobs, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxActiveJobs);
        return SetMaximumAsync(() => _schedule.MaxActive = maxActiveJobs, cancellationToken);
    }

    /// <summary>
    /// Changes how many jobs may transfer at once from one host, 0 for no limit, as
    /// <see cref="SetMaxActiveJobsAsync"/> does for all of them.
    /// </summary>
    public Task SetMaxActiveJobsPerHostAsync(int maxActiveJobsPerHost, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxActiveJobsPerHost);
        return SetMaximumAsync(() => _schedule.MaxActivePerHost = maxActiveJobsPerHost, cancellationToken);
    }

    /// <summary>
    /// Has jobs work in another folder (<see cref="JobManagerOptions.WorkFolder"/>), of this manager alone too, or with another
    /// limit (<see cref="JobManagerOptions.WorkFolderLimit"/>). Those that have content in the folder they're in now finish
    /// there, after which it's deleted.
    /// </summary>
    public async Task SetWorkFolderAsync(string workFolder, long? limit, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(workFolder);
        await _workFolders.ChangeAsync(workFolder, limit, cancellationToken).ConfigureAwait(false);
        await CheckQueueAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>How many bytes jobs have in the folder they work in now.</summary>
    public long MeasureWorkFolder() => _workFolders.Measure();

    /// <summary>
    /// Starts the queued jobs that may start now, such as after a plugin's setting for how many run at once from its host
    /// changed, which the queue otherwise sees only once a job ends.
    /// </summary>
    public Task CheckQueueAsync(CancellationToken cancellationToken = default) => SetMaximumAsync(() => { }, cancellationToken);

    private Task SetMaximumAsync(Action set, CancellationToken cancellationToken) => _jobs.WhileRunningAsync(async () =>
    {
        set();
        await _schedule.StartQueuedAsync().ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>
    /// Replaces a job's labels.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    public Task SetLabelsAsync(string jobId, IEnumerable<string> labels, CancellationToken cancellationToken = default) => WithJobAsync(jobId, async job =>
    {
        ArgumentNullException.ThrowIfNull(labels);
        await _jobs.ChangeDataAsync(job, job.Info with { Labels = new HashSet<string>(labels, StringComparer.Ordinal) }).ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>
    /// Keeps <paramref name="value"/> under <paramref name="key"/> in a job's data, or deletes it when it's <c>null</c>.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such job</exception>
    public Task SetDataAsync(string jobId, string key, string? value, CancellationToken cancellationToken = default) => WithJobAsync(jobId, async job =>
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        await _jobs.ChangeDataAsync(job, job.Info with { Data = JobData.With(job.Info.Data, [new(key, value)]) }).ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>
    /// Adds an engine while the manager runs, such as a plugin's. It's offered new jobs before the engines the manager
    /// has, and takes back the jobs it ran before, which were waiting for it.
    /// </summary>
    /// <exception cref="InvalidOperationException">An engine of that name is there already</exception>
    public Task AddEngineAsync(ITransferEngine engine, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(engine);
        return _jobs.WhileRunningAsync(async () =>
        {
            if (_engines.Any(known => known.Name == engine.Name))
            {
                throw new InvalidOperationException($"There's an engine {engine.Name} already");
            }
            await engine.StartAsync(_engineHost!, cancellationToken).ConfigureAwait(false);
            _engines = [engine, .. _engines];
            foreach (var job in _jobs.All.Where(job => job.Engine == null && job.Info.Engine == engine.Name))
            {
                job.Engine = engine;
                await AttachAsync(job, engine, cancellationToken).ConfigureAwait(false);
            }
            await _schedule.StartQueuedAsync().ConfigureAwait(false);
        }, cancellationToken);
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
        var stopping = await _jobs.WhileRunningAsync(() =>
        {
            var engine = _engines.FirstOrDefault(known => known.Name == name) ?? throw new KeyNotFoundException($"There's no engine {name}");
            var running = _jobs.All.Where(job => job.Engine == engine && job.Info.State.IsRunning()).Select(job => job.Info).ToList();
            if (running.Count > 0)
            {
                throw new PluginInUseException($"The engine {name} runs {running.Count} job(s)", running);
            }
            _engines = [.. _engines.Where(known => known != engine)];
            foreach (var job in _jobs.All.Where(job => job.Engine == engine))
            {
                job.Engine = null;
                job.EngineJob = null;
            }
            return Task.FromResult(engine);
        }, cancellationToken).ConfigureAwait(false);
        // Not under the lock, as one that hangs would hold up every job
        await StopEngineAsync(stopping, UnloadsWithin).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds an observer while the manager runs; it hears the events from now on.
    /// </summary>
    public Task AddObserverAsync(IJobObserver observer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observer);
        return _jobs.WhileRunningAsync(() =>
        {
            _observers.Add(new ObserverQueue(observer, OnObserverFailed, _shutdown.Token));
            return Task.CompletedTask;
        }, cancellationToken);
    }

    /// <summary>
    /// Removes an observer while the manager runs, once it has handled the events it already has.
    /// </summary>
    public async Task RemoveObserverAsync(IJobObserver observer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observer);
        var queue = await _jobs.UnderLockAsync(() =>
        {
            var found = _observers.Find(known => known.Observer == observer);
            if (found != null)
            {
                _observers.Remove(found);
            }
            return Task.FromResult(found);
        }, cancellationToken).ConfigureAwait(false);
        if (queue != null)
        {
            await StopObserverAsync(queue).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Adds a completion step while the manager runs, after the others; jobs that finish from now on run it.
    /// </summary>
    public void AddCompletionStep(ICompletionStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        _completion.Add(step);
    }

    /// <summary>
    /// Removes a completion step while the manager runs; jobs finishing meanwhile finish the step if they began it.
    /// </summary>
    public void RemoveCompletionStep(ICompletionStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        _completion.Remove(step);
    }

    /// <summary>
    /// Stops the queue, the observers and the engines. The engines keep what they need to continue their jobs, and
    /// the store keeps the jobs as they were, so the next start goes on with them.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (!await _jobs.CloseAsync().ConfigureAwait(false))
        {
            return;
        }

        await _shutdown.CancelAsync().ConfigureAwait(false);
        await _schedule.DisposeAsync().ConfigureAwait(false);
        _reports.Writer.TryComplete();
        if (_reportLoop != null)
        {
            await _reportLoop.ConfigureAwait(false);
        }
        await _completion.StoppedAsync().ConfigureAwait(false);
        foreach (var observer in _observers)
        {
            await StopObserverAsync(observer).ConfigureAwait(false);
        }
        if (_followUps != null)
        {
            await _followUps.StopAsync().ConfigureAwait(false);
        }
        foreach (var engine in _engines)
        {
            await StopEngineAsync(engine, StopsWithin).ConfigureAwait(false);
        }
        _shutdown.Dispose();
    }

    // Stops an engine, however it fails to: one that throws or hangs keeps neither its plugin nor Naqel from going on
    private async Task StopEngineAsync(ITransferEngine engine, TimeSpan patience)
    {
        try
        {
            // On a thread of its own, as one may block without ever returning
            await Task.Run(() => engine.DisposeAsync().AsTask()).WaitAsync(patience, _time).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // It's gone either way
        catch (Exception ex)
#pragma warning restore CA1031
        {
            PluginGuard.Report(engine, "DisposeAsync", ex);
        }
    }

    private async Task StopObserverAsync(ObserverQueue queue)
    {
        if (!await queue.StopAsync(UnloadsWithin, _time).ConfigureAwait(false))
        {
            PluginGuard.Report(queue.Observer, nameof(IJobObserver.OnEventAsync), new TimeoutException($"It still hadn't finished after {UnloadsWithin.TotalSeconds:0} seconds"));
        }
    }

    // A command on one job, after which another may start
    private Task WithJobAsync(string jobId, Func<ManagedJob, Task> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobId);
        return _jobs.WhileRunningAsync(async () =>
        {
            await action(ManagedJobOf(jobId)).ConfigureAwait(false);
            await _schedule.StartQueuedAsync().ConfigureAwait(false);
        }, cancellationToken);
    }

    // A command on several jobs, those that don't run first. The lock is let go every so often, so that what else happens
    // isn't held up by thousands of them, or by files that take long to delete; cancelled, those not reached yet stay as
    // they are
    private async Task<IReadOnlyDictionary<string, Exception>> WithJobsAsync(IReadOnlyCollection<string> jobIds, Func<ManagedJob, Task> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobIds);
        var running = Jobs.Where(job => job.State.IsActive()).Select(job => job.Id).ToHashSet(StringComparer.Ordinal);
        var left = new Queue<string>(jobIds.Distinct(StringComparer.Ordinal).OrderBy(running.Contains));
        var failed = new Dictionary<string, Exception>(StringComparer.Ordinal);
        try
        {
            while (left.Count > 0)
            {
                await _jobs.WhileRunningAsync(() => _jobs.TogetherAsync(async () =>
                {
                    var began = Stopwatch.GetTimestamp();
                    for (var i = 0; i < MostInTurn && Stopwatch.GetElapsedTime(began) < LongestTurn && left.TryDequeue(out var jobId); i++)
                    {
                        try
                        {
                            await action(ManagedJobOf(jobId)).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (!_shutdown.IsCancellationRequested)
                        {
                            failed[jobId] = ex;
                        }
                    }
                }), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _reports.Writer.TryWrite(new QueueChanged());
        }
        return failed;
    }

    private ManagedJob ManagedJobOf(string jobId) =>
        _jobs.All.Find(job => job.Info.Id == jobId) ?? throw new KeyNotFoundException($"There's no job {jobId}");

    // A job that was running when the app stopped waits in the queue again; its engine gets it back paused
    private async Task RestoreAsync(StoredJob stored, CancellationToken cancellationToken)
    {
        var engine = _engines.FirstOrDefault(engine => engine.Name == stored.Job.Engine);
        var job = new ManagedJob(stored.Job, engine, stored.EngineJobId, await _passwords.OfAsync(stored.Job, cancellationToken).ConfigureAwait(false));
        _jobs.All.Add(job);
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
                await _jobs.SaveAsync(job).ConfigureAwait(false);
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
        await _jobs.SaveAsync(job).ConfigureAwait(false);
        if (state == JobState.Finishing)
        {
            _completion.Start(job);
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
                await _jobs.SaveAsync(job).ConfigureAwait(false);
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
    public Task<T> MoveFilesAsync<T>(ItemMove planned, bool deleting, Func<Task<(T Result, string Path)>> move, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentNullException.ThrowIfNull(move);
        return _moves.MoveAsync(planned, deleting, move, cancellationToken);
    }

    /// <summary>
    /// Has something other than a job write a file, such as whoever uses Naqel's API, so no job writes it at the same time;
    /// jobs that are to replace it wait until <c>Claim</c> is disposed of.
    /// </summary>
    /// <param name="destination">The file's link, as a job would have it</param>
    /// <param name="target">Writes it</param>
    /// <param name="about">What's known of the content</param>
    /// <param name="cancellationToken">Stops looking for a free name</param>
    /// <returns>The target to write with, which writes a file beside it where it's to keep both, and what to dispose of once
    /// it's written, or <c>null</c> while something else writes the file</returns>
    public async Task<(ITransferTarget Target, IDisposable? Claim)?> TryClaimFileAsync(Uri destination, ITransferTarget target, SourceInfo about, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(about);
        // No job's id, as whoever this is for doesn't wait in the queue
        var id = $"naqel.{Guid.NewGuid():N}";
        try
        {
            return await _files.ClaimAsync(id, destination, target, about, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileInUseException or TransferException { Kind: TransferErrorKind.AlreadyExists })
        {
            _files.Forget(id);
            return null;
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
            if (LinkPasswords.Of(job.Info with { Reference = request.Reference, Destination = destination }) is { } passwords && passwords != job.Passwords)
            {
                await _passwords.KeepAsync(request.JobId, passwords, cancellationToken).ConfigureAwait(false);
                job.Passwords = passwords;
            }
            await _store.SetEngineStateAsync(request.JobId, PlacedKey, LinkPasswords.Without(destination).OriginalString, cancellationToken).ConfigureAwait(false);
            _reports.Writer.TryWrite(new JobPlaced(request.JobId, LinkPasswords.Without(destination)));
            return destination;
        }
        _reports.Writer.TryWrite(new JobPlaced(request.JobId, destination));
        return LinkPasswords.Whole(destination, job.Passwords?.Destination);
    }

    // Where an unfinished job was placed, which its message may not have said yet, or never did as Naqel ended before it: what
    // the job wrote is there
    private async Task TakeInPlaceAsync(ManagedJob job)
    {
        if (!job.Info.IsCompleted() && _byRules.ContainsKey(job.Info.Id)
            && await _store.GetEngineStateAsync(job.Info.Id, PlacedKey, _shutdown.Token).ConfigureAwait(false) is { } placed)
        {
            job.Info = job.Info with { Destination = new Uri(placed) };
        }
    }

    private async Task ProcessReportsAsync()
    {
        try
        {
            await foreach (var message in _reports.Reader.ReadAllAsync(_shutdown.Token).ConfigureAwait(false))
            {
                try
                {
                    await _jobs.UnderLockAsync(() => TakeInAsync(message), _shutdown.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !_shutdown.IsCancellationRequested)
                {
                    // One message that couldn't be taken in mustn't stop the ones after it
                    OnFaulted(ex);
                }
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            // Shutting down
        }
    }

    private async Task TakeInAsync(ManagerMessage message)
    {
        if (message is QueueChanged)
        {
            await _schedule.StartQueuedAsync().ConfigureAwait(false);
            return;
        }
        var job = _jobs.All.Find(job => job.Info.Id == message.JobId);
        if (job == null)
        {
            return;
        }
        var before = job.Info.State;
        // A report from before the job last started, such as that it paused, says nothing about its new run
        if (message is EngineReport report && job.EngineJob != null && report.Sequence > job.StartedAfter)
        {
            await ApplyAsync(job, report.Snapshot).ConfigureAwait(false);
        }
        else if (message is JobPlaced placed && job.Info.Destination != placed.Destination)
        {
            await _jobs.ChangeDataAsync(job, job.Info with { Destination = placed.Destination }).ConfigureAwait(false);
        }
        else if (message is PromptChange)
        {
            await UpdatePromptsAsync(job).ConfigureAwait(false);
        }
        // Progress alone, which comes many times a second, changes nothing about what may start
        if (job.Info.State != before)
        {
            await _schedule.StartQueuedAsync().ConfigureAwait(false);
        }
    }

    // What an engine reports drives a running job's state; for a job the manager holds, such as a paused one, only
    // its progress counts
    private async Task ApplyAsync(ManagedJob job, JobSnapshot snapshot)
    {
        var info = job.Info with { Progress = snapshot };
        if (job.Holds > 0)
        {
            // It only stopped for its files to be moved, and goes on after
            job.Info = info;
            return;
        }
        job.EngineState = snapshot.State;
        if (snapshot is { ContentComplete: true, State: not JobState.Seeding })
        {
            // What's still shared may be read from there
            await _workFolders.DeleteAsync(job.Info.Id, _shutdown.Token).ConfigureAwait(false);
        }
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
                    await _jobs.ChangeAsync(job, info with { State = after }, JobEventKind.StateChanged).ConfigureAwait(false);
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
            // Its engine doesn't take it back after a restart
            await _links.KeepAsync(job.Info.Id, job.EngineJob!.GetLinksAsync, _shutdown.Token).ConfigureAwait(false);
            await _completion.BeginAsync(job).ConfigureAwait(false);
        }
        else if (snapshot.State == JobState.Failed)
        {
            job.Info = info;
            await _schedule.FailAsync(job, snapshot.Error ?? new JobError(TransferErrorKind.Unknown, "The engine reported a failure without an error", IsTransient: false)).ConfigureAwait(false);
        }
        else if (snapshot.State == JobState.Transferring && snapshot.Total != null && !job.HasRoom && await LacksRoomAsync(job, info).ConfigureAwait(false))
        {
            // It waits, or failed, before it has written much
        }
        else if (job.OpenPrompts > 0)
        {
            // The job awaits the user's response, whatever the engine is doing meanwhile
            job.Info = info;
        }
        else if (snapshot.State is JobState.Completed or JobState.Seeding or JobState.Queued or JobState.Finishing)
        {
            // Not a state an engine reports without its content being complete; only the progress counts
            job.Info = info;
        }
        else if (snapshot.State != job.Info.State)
        {
            await _jobs.ChangeAsync(job, info with { State = snapshot.State }, JobEventKind.StateChanged).ConfigureAwait(false);
        }
        else
        {
            job.Info = info;
        }
    }

    // Looks once whether the disk has room for a job, as soon as that says how much it is, and stops it where it hasn't
    private async Task<bool> LacksRoomAsync(ManagedJob job, JobInfo info)
    {
        (job.Info, job.HasRoom) = (info, true);
        var looks = new DiskRoom.Looks();
        if (!job.Engine!.Capabilities.Pause || await _disks.LackingAsync(job, begun: true, looks: looks).ConfigureAwait(false) == null)
        {
            return false;
        }
        // Meanwhile it went on writing, and what it has written since its report is both gone from the disk and not to come any
        // more: by what it has now, a small file may be there already
        job.Info = info with { Progress = info.Progress with { Transferred = Math.Max(info.Progress.Transferred, job.EngineJob!.Snapshot.Transferred) } };
        if (await _disks.LackingAsync(job, begun: true, looks: looks).ConfigureAwait(false) is not { } lacking)
        {
            job.Info = info;
            return false;
        }
        await job.EngineJob!.PauseAsync(_shutdown.Token).ConfigureAwait(false);
        await _schedule.FailAsync(job, lacking).ConfigureAwait(false);
        return true;
    }

    // A running job with an open prompt awaits the response, and goes back to what its engine does once none is open
    private async Task UpdatePromptsAsync(ManagedJob job)
    {
        job.OpenPrompts = _prompts.CountFor(job.Info.Id);
        if (job.OpenPrompts > 0 && job.Info.State.IsActive() && job.Info.State != JobState.AwaitingResponse)
        {
            await _jobs.ChangeAsync(job, job.Info with { State = JobState.AwaitingResponse }, JobEventKind.StateChanged).ConfigureAwait(false);
        }
        else if (job.OpenPrompts == 0 && job.Info.State == JobState.AwaitingResponse && job.EngineState != JobState.AwaitingResponse)
        {
            var state = job.EngineState.IsActive() ? job.EngineState : JobState.Preparing;
            await _jobs.ChangeAsync(job, job.Info with { State = state }, JobEventKind.StateChanged).ConfigureAwait(false);
        }
    }

    // Hands an event to the observers, which it's emitted for under the lock, so each gets them in order
    private void Dispatch(JobEvent jobEvent)
    {
        foreach (var observer in _observers)
        {
            observer.Post(jobEvent);
        }
        // Whether a job's files continue is decided as it completes
        if (jobEvent.Kind == JobEventKind.Completed && _startFollowUps)
        {
            _followUps?.Post(jobEvent);
        }
    }

    private void OnObserverFailed(IJobObserver observer, JobEvent jobEvent, Exception exception)
    {
        PluginGuard.Report(observer, $"{nameof(IJobObserver.OnEventAsync)}, {jobEvent.Kind}", exception);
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
}
