namespace Naqel.Plugins;

/// <summary>
/// Something that runs jobs: Naqel's own engine, or another one for protocols such as BitTorrent. The manager drives
/// every engine through this contract, so the queue, the limits and the UI work the same for all of them.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>An engine may run in the app, or in another process or container it talks to; every call is asynchronous.</item>
/// <item>The manager calls <see cref="StartAsync"/> once, before anything else.</item>
/// <item>An engine tells the manager about every change to a job through <see cref="IEngineHost.Report"/>.</item>
/// </list>
/// </remarks>
public interface ITransferEngine : IAsyncDisposable
{
    /// <summary>
    /// The engine's stable name, such as <c>naqel</c>; the manager keeps it with each job, to find the engine again
    /// after a restart.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// The engine's name, to show, such as <c>BitTorrent</c>; its <see cref="Name"/> unless it says another. Its English:
    /// the plugin's catalogs word it as <c>engines.&lt;name&gt;.title</c>.
    /// </summary>
    string Title => Name;

    /// <summary>
    /// What the engine has to say about itself now, such as its port or how fast it uploads; asked a few
    /// times a second, so it's quick and short. Empty unless it says something.
    /// </summary>
    IReadOnlyList<EngineFact> Facts => [];

    /// <summary>
    /// What the engine can do with its jobs.
    /// </summary>
    EngineCapabilities Capabilities { get; }

    /// <summary>
    /// The settings a job of the engine can have of its own, such as a video's quality, which the user may choose when
    /// adding it; a job has a value only for those chosen (<see cref="JobRequest.Settings"/>), and the engine decides the
    /// rest, such as from the plugin's settings. Titles and choices are English: the plugin's catalogs word them as
    /// <c>jobSettings.&lt;key&gt;.title</c>, <c>.description</c> and <c>.choices.&lt;value&gt;</c>. Empty unless it has
    /// any.
    /// </summary>
    /// <remarks>
    /// A <see cref="SettingKind.Choice"/> without <see cref="SettingDefinition.Choices"/> is one whose choices depend on
    /// the link: <see cref="InspectAsync"/> says them, any value is taken when a job is added, and the engine checks it.
    /// </remarks>
    IReadOnlyList<SettingDefinition> JobSettings => [];

    /// <summary>
    /// Whether the engine takes jobs for <paramref name="reference"/>, from a quick look at it such as its scheme,
    /// without a request.
    /// </summary>
    bool CanHandle(Uri reference);

    /// <summary>
    /// Where a job for <paramref name="reference"/> gets its content from, for how many run at once from there, or
    /// <c>null</c> for the host in the link, as unless an engine says otherwise. Asked whenever a queued job may start, so
    /// it's quick, without a request.
    /// </summary>
    JobHost? HostOf(Uri reference) => null;

    /// <summary>
    /// Looks at a link before a job is added for it, with whatever the engine needs for that, such as a request to its
    /// site, and shows what's there and how a job for it can download it, such as the qualities a video has or a
    /// torrent's files to choose from. The UIs ask as links are typed, show the view on the link's card, and add the job
    /// with what's chosen in it as its settings.
    /// </summary>
    /// <param name="reference">The link, which the engine takes</param>
    /// <param name="settings">What's chosen for the job so far, by key; empty the first time</param>
    /// <param name="cancellationToken">Stops looking, such as when the link is typed on</param>
    /// <returns>What it found, or <c>null</c> when it has nothing to say before the job runs, as unless an engine says
    /// otherwise; the UIs then offer its <see cref="JobSettings"/> as they are</returns>
    /// <exception cref="TransferException">The link can't be read, saying why; it may be added all the same</exception>
    Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken) =>
        Task.FromResult<PluginView?>(null);

    /// <summary>
    /// Why the engine can't save a job's content to <paramref name="destination"/>, or <c>null</c> when it can. The
    /// manager asks when a job is added, after <see cref="StartAsync"/>, and refuses the job at once with this reason,
    /// such as for an engine that saves only into folders on disk. Engines that can save anywhere a job can leave it as
    /// it is.
    /// </summary>
    /// <param name="destination">Where the job is to save its content, such as <c>location://downloads/</c></param>
    string? CannotSaveTo(Uri destination) => null;

    /// <summary>
    /// Starts the engine, or connects to it, with <paramref name="host"/> for reporting and keeping state.
    /// </summary>
    Task StartAsync(IEngineHost host, CancellationToken cancellationToken);

    /// <summary>
    /// Starts a new job, which begins transferring at once.
    /// </summary>
    /// <exception cref="TransferException">The engine can't take the job</exception>
    Task<IEngineJob> AddAsync(JobRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Finds a job again after a restart, by the id <see cref="IEngineJob.Id"/> gave it. The job comes back paused;
    /// the manager resumes it when its turn comes.
    /// </summary>
    /// <param name="request">The job as it was added, with its current limits</param>
    /// <param name="engineJobId">The engine's own id for the job</param>
    /// <param name="cancellationToken">Stops attaching</param>
    /// <returns>The job, or <c>null</c> when the engine no longer has it</returns>
    Task<IEngineJob?> AttachAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken);

    /// <summary>
    /// A job's files in the storage location it saves to, by their paths there: those it saved, and those it saves or goes
    /// on with, whether or not the engine has the job now. The manager asks before the user moves files there, which it
    /// refuses while they're a job's that isn't completed. None, unless an engine says otherwise.
    /// </summary>
    /// <param name="request">The job, whose destination is in a location</param>
    /// <param name="engineJobId">The engine's own id for the job</param>
    /// <param name="cancellationToken">Stops looking</param>
    Task<IReadOnlyList<string>> FilesOfAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>
    /// The user moved some of a completed job's files (<see cref="FilesOfAsync"/>), or a folder they're in: from now on the
    /// engine finds them where they are, such as to delete them with the job or to seed them, also after a restart, and
    /// takes the job's destination as <see cref="ItemMove.Of(Uri)"/> says.
    /// </summary>
    /// <param name="request">The job as it was before</param>
    /// <param name="engineJobId">The engine's own id for the job</param>
    /// <param name="move">What was moved, and is there already</param>
    /// <param name="cancellationToken">Stops waiting</param>
    Task FilesMovedAsync(JobRequest request, string engineJobId, ItemMove move, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Changes the limits for all of the engine's jobs together, also while they run.
    /// </summary>
    Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken);
}
