namespace Naqel.Plugins;

/// <summary>
/// Something that runs transfers: Naqel's own engine, or another one for protocols such as BitTorrent. The manager drives
/// every engine through this contract, so the queue, the limits and the UI work the same for all of them.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>An engine may run in the app, or in another process or container it talks to; every call is asynchronous.</item>
/// <item>The manager calls <see cref="StartAsync"/> once, before anything else.</item>
/// <item>An engine tells the manager about every change to a transfer through <see cref="IEngineHost.Report"/>.</item>
/// </list>
/// </remarks>
public interface ITransferEngine : IAsyncDisposable
{
    /// <summary>
    /// The engine's stable name, such as <c>naqel</c>; the manager keeps it with each transfer, to find the engine again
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
    IReadOnlyList<Fact> Facts => [];

    /// <summary>
    /// What the engine can do with its transfers.
    /// </summary>
    EngineCapabilities Capabilities { get; }

    /// <summary>
    /// The settings a transfer of the engine can have of its own, such as a video's quality, which the user may choose when
    /// adding it; a transfer has a value only for those chosen (<see cref="TransferRequest.Settings"/>), and the engine decides the
    /// rest, such as from the plugin's settings. Titles and choices are English: the plugin's catalogs word them as
    /// <c>transferSettings.&lt;key&gt;.title</c>, <c>.description</c> and <c>.choices.&lt;value&gt;</c>. Empty unless it has
    /// any.
    /// </summary>
    /// <remarks>
    /// A <see cref="SettingKind.Choice"/> without <see cref="SettingDefinition.Choices"/> is one whose choices depend on
    /// the link: <see cref="InspectAsync"/> says them, any value is taken when a transfer is added, and the engine checks it.
    /// </remarks>
    IReadOnlyList<SettingDefinition> TransferSettings => [];

    /// <summary>
    /// Whether the engine takes transfers for <paramref name="reference"/>, from a quick look at it such as its scheme,
    /// without a request.
    /// </summary>
    bool CanHandle(Uri reference);

    /// <summary>
    /// Where a transfer for <paramref name="reference"/> gets its content from, for how many run at once from there, or
    /// <c>null</c> for the host in the link, as unless an engine says otherwise. Asked whenever a queued transfer may start, so
    /// it's quick, without a request.
    /// </summary>
    TransferHost? HostOf(Uri reference) => null;

    /// <summary>
    /// Looks at a link before a transfer is added for it, with whatever the engine needs for that, such as a request to its
    /// site, and shows what's there and how a transfer for it can download it, such as the qualities a video has or a
    /// torrent's files to choose from. The UIs ask as links are typed, show the view on the link's card, and add the transfer
    /// with what's chosen in it as its settings.
    /// </summary>
    /// <param name="reference">The link, which the engine takes</param>
    /// <param name="settings">What's chosen for the transfer so far, by key; empty the first time</param>
    /// <param name="cancellationToken">Stops looking, such as when the link is typed on</param>
    /// <returns>What it found, or <c>null</c> when it has nothing to say before the transfer runs, as unless an engine says
    /// otherwise; the UIs then offer its <see cref="TransferSettings"/> as they are</returns>
    /// <exception cref="TransferException">The link can't be read, saying why; it may be added all the same</exception>
    Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken) =>
        Task.FromResult<PluginView?>(null);

    /// <summary>
    /// What the engine needs of the storage a transfer saves to. The manager refuses a transfer at once whose destination can't give
    /// it, such as a link to upload to for an engine that writes anywhere in its files.
    /// </summary>
    StorageNeeds Needs => StorageNeeds.Transfers;

    /// <summary>
    /// Starts the engine, or connects to it, with <paramref name="host"/> for reporting and keeping state.
    /// </summary>
    Task StartAsync(IEngineHost host, CancellationToken cancellationToken);

    /// <summary>
    /// Starts a new transfer, which begins transferring at once.
    /// </summary>
    /// <exception cref="TransferException">The engine can't take the transfer</exception>
    Task<IEngineTransfer> AddAsync(TransferRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Finds a transfer again after a restart, by the id <see cref="IEngineTransfer.Id"/> gave it. The transfer comes back paused;
    /// the manager resumes it when its turn comes.
    /// </summary>
    /// <param name="request">The transfer as it was added, with its current limits</param>
    /// <param name="engineTransferId">The engine's own id for the transfer</param>
    /// <param name="cancellationToken">Stops attaching</param>
    /// <returns>The transfer, or <c>null</c> when the engine no longer has it</returns>
    Task<IEngineTransfer?> AttachAsync(TransferRequest request, string engineTransferId, CancellationToken cancellationToken);

    /// <summary>
    /// The files a transfer goes on with in the storage location it saves to that Naqel doesn't know (<see cref="ITransferFiles"/>), by
    /// their paths there, whether or not the engine has the transfer now. The manager asks before the user moves files there,
    /// which it refuses while they're a transfer's that isn't completed. None, unless an engine says otherwise.
    /// </summary>
    /// <param name="request">The transfer, whose destination is in a location</param>
    /// <param name="engineTransferId">The engine's own id for the transfer</param>
    /// <param name="cancellationToken">Stops looking</param>
    Task<IReadOnlyList<string>> FilesOfAsync(TransferRequest request, string engineTransferId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>
    /// Changes the limits for all of the engine's transfers together, also while they run.
    /// </summary>
    Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken);
}
