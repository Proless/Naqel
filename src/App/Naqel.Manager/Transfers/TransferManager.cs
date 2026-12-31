using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// Runs transfers on engines: picks the engine for each new transfer, keeps a queue so only so many run at once,
/// tells observers what happens, and keeps everything in the transfer store so it survives a restart.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Call <see cref="StartAsync"/> once before anything else; it starts the engines and brings back the transfers
/// the store kept. Transfers that were transferring wait in the queue again; paused, failed and completed transfers stay so.</item>
/// <item>Commands such as adding or pausing a transfer run one at a time, in the order they're called.</item>
/// <item>Only so many transfers run at once with one site, server or location, where the settings, the location or a site's
/// plugin say so (<see cref="TransferHost"/>); transfers with other ends pass those that wait for it.</item>
/// <item>A transfer that's asked to come back later (<see cref="TransferError.RetryDelay"/>, from <see cref="ShortestWait"/> on)
/// waits in the queue without holding a place, and is then tried again, but not for longer than
/// <see cref="LongestWait"/> without moving anything.</item>
/// <item>A transfer whose location's storage is missing (<see cref="StorageLocations.Missing"/>), such as a share that isn't
/// mounted, waits in the queue with that as its error, for as long as it takes, and goes on by itself once it's back.</item>
/// <item>Disposing the manager stops the engines, which keep what they need to continue the transfers on the next start.</item>
/// <item>Engines and observers can be added and removed while it runs, as plugins load and unload.
/// An engine can't be removed while a transfer of its runs.</item>
/// </list>
/// </remarks>
public sealed class TransferManager : IAsyncDisposable
{
    /// <summary>The shortest wait a transfer is taken off its place for; an engine waits for less itself, or fails.</summary>
    public static readonly TimeSpan ShortestWait = TimeSpan.FromSeconds(30);

    /// <summary>How long a transfer is tried again and again without moving anything before it fails.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromDays(7);

    // For how many of its transfers, and how long, a command on several keeps everything else waiting at a time
    private const int MostInTurn = 200;
    private static readonly TimeSpan LongestTurn = TimeSpan.FromMilliseconds(100);

    // How long a plugin's observer or engine may take to stop as the plugin unloads; what hangs is left behind
    internal static readonly TimeSpan UnloadsWithin = TimeSpan.FromSeconds(10);

    // How long an engine may take to start, or to take back a transfer; far more than one that's well needs, also on a slow disk
    private static readonly TimeSpan StartsWithin = TimeSpan.FromSeconds(60);

    // How long an engine may take as Naqel stops, such as to say goodbye to a torrent's trackers
    private static readonly TimeSpan StopsWithin = TimeSpan.FromSeconds(30);

    // Where the rules placed a transfer, among its engine's state, so it stays there however the rules change
    private const string PlacedKey = "naqel.placed";

    // What the options held, copied, so the manager keeps no reference to them, nor through them to a plugin unloaded
    // since
    private readonly StorageLocations _locations;
    private readonly StorageRoutes _routes;
    private volatile bool _startFollowUps;
    private volatile bool _checkSavedFiles;
    private volatile bool _prefersWorkFolder;
    private readonly ITransferPlacement? _placement;
    // The transfers the rules place, read by their engines while the manager holds its lock
    private readonly ConcurrentDictionary<string, ManagedTransfer> _byRules = new(StringComparer.Ordinal);
    private List<ITransferObserver>? _initialObservers;
    private readonly ITransferStore _store;
    private readonly TransferTable _transfers;
    private readonly FileMoves _moves;
    private readonly WrittenFiles _files;
    private readonly SavedFiles _saved;
    private readonly TransferLinks _links;
    private readonly KeptLinkPasswords _passwords;
    private readonly WorkFolders _workFolders;
    private readonly DiskRoom _disks;
    private readonly Deliveries _deliveries;
    private readonly TransferFolders _folders;
    private readonly TransferSchedule _schedule;
    private readonly Channel<ManagerMessage> _reports = Channel.CreateUnbounded<ManagerMessage>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Prompts _prompts;
    private readonly Accounts _accounts;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly List<ObserverQueue> _observers = [];
    private readonly TimeProvider _time;
    private volatile ITransferEngine[] _engines;
    private EngineHost? _engineHost;

    // An engine that didn't answer when it was to take back a transfer
    private ITransferEngine? _stuck;
    private Task? _reportLoop;
    // Completed transfers whose finished files may continue with another engine, in the order they completed (FollowUpStarter)
    private ObserverQueue? _followUps;

    /// <summary>
    /// A manager for the engines, observers and store in <paramref name="options"/>.
    /// </summary>
    public TransferManager(TransferManagerOptions options)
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
        _transfers = new TransferTable(_store, options.TimeProvider, _shutdown.Token);
        _transfers.Emitted += Dispatch;
        _saved = new SavedFiles(_store, _routes);
        _links = new TransferLinks(options.Secrets);
        _passwords = new KeptLinkPasswords(options.Secrets);
        _workFolders = new WorkFolders(options.WorkFolder, options.WorkFolderLimit, options.FormerWorkFolders, options.WorkFolderMissing, options.WorkFolderWithin, options.DiskOf, () => _reports.Writer.TryWrite(new QueueChanged()));
        _deliveries = new Deliveries(transferId => _transfers.Find(transferId)?.Limits ?? TransferLimits.None, () => (_routes.Engine?.TransferOptions ?? TransferOptions.Default).MaxConnections);
        _moves = new FileMoves(_transfers, _saved, () => _reports.Writer.TryWrite(new QueueChanged()), OnFaulted);
        _files = new WrittenFiles(() => _reports.Writer.TryWrite(new QueueChanged()));
        _folders = new TransferFolders(_locations, options.LocalFiles);
        _engines = [.. options.Engines];
        Resolvers = new ResolverCatalog(() => _engines, options.ResolverOrder);
        _disks = new DiskRoom(_transfers, _routes, _workFolders, options.DiskDetailsOf);
        _schedule = new TransferSchedule(_transfers, Resolvers, _locations, _files, _workFolders, _disks, _routes, options.TimeProvider, () => _reports.Writer.TryWrite(new QueueChanged()))
        {
            MaxActive = options.MaxActiveTransfers,
            MaxActivePerHost = options.MaxActiveTransfersPerHost
        };
        _prompts = new Prompts(options.TimeProvider, transferId => _reports.Writer.TryWrite(new PromptChange(transferId)));
        _accounts = new Accounts(options.Secrets, _prompts);
        foreach (var provider in options.AccountProviders)
        {
            _accounts.AddProvider(provider);
        }
    }

    /// <summary>
    /// Raised when an observer threw while handling an event. The observer still gets the next events.
    /// </summary>
    public event Action<ITransferObserver, TransferEvent, Exception>? ObserverFailed;

    /// <summary>
    /// Raised when the manager couldn't take in something an engine or a prompt reported, such as when the transfer store
    /// failed to save; the manager goes on with what comes next.
    /// </summary>
    public event Action<Exception>? Faulted;

    /// <summary>
    /// Every transfer, in the order they were added, as they are now. Safe to read from any thread.
    /// </summary>
    public IReadOnlyList<TransferInfo> Transfers => _transfers.Published;

    /// <summary>
    /// Whether a transfer's finished files that another engine takes, such as a torrent file downloaded over HTTP, continue
    /// as that engine's transfers (<see cref="TransferManagerOptions.StartFollowUps"/>). Changes take effect for transfers that complete after.
    /// </summary>
    public bool StartFollowUps
    {
        get => _startFollowUps;
        set => _startFollowUps = value;
    }

    /// <summary>
    /// Whether the files transfers save are read back and compared (<see cref="TransferManagerOptions.CheckSavedFiles"/>). Changes take
    /// effect for files whose transfer starts after.
    /// </summary>
    public bool CheckSavedFiles
    {
        get => _checkSavedFiles;
        set => _checkSavedFiles = value;
    }

    /// <summary>
    /// Whether transfers work in their folders also where they could do without (<see cref="TransferManagerOptions.PrefersWorkFolder"/>).
    /// Changes take effect for what starts after.
    /// </summary>
    public bool PrefersWorkFolder
    {
        get => _prefersWorkFolder;
        set => _prefersWorkFolder = value;
    }

    /// <summary>
    /// The engines, in the order new transfers are offered to them.
    /// </summary>
    public IReadOnlyList<ITransferEngine> Engines => _engines;

    /// <summary>
    /// The engines that couldn't start with the manager, and why, for their owner to dispose of: the manager goes on without
    /// them, and their transfers wait as those of an engine that was removed do.
    /// </summary>
    public IReadOnlyList<EngineFailure> FailedEngines { get; private set; } = [];

    /// <summary>
    /// The resolvers a transfer can go to.
    /// </summary>
    public ResolverCatalog Resolvers { get; }

    /// <summary>
    /// How many transfers may run at once.
    /// </summary>
    public int MaxActiveTransfers => _schedule.MaxActive;

    /// <summary>
    /// How many transfers may run at once with one site or server, 0 for no limit.
    /// </summary>
    public int MaxActiveTransfersPerHost => _schedule.MaxActivePerHost;

    /// <summary>
    /// The storage locations transfers save to and read from; they can be added and removed at any time.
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
    /// The transfer with <paramref name="transferId"/>, as it is now, or <c>null</c>.
    /// </summary>
    public TransferInfo? Find(string transferId) => _transfers.Find(transferId);

    /// <summary>
    /// Starts the engines, brings back the transfers the store kept, and starts the queue.
    /// </summary>
    /// <exception cref="InvalidOperationException">The manager already started</exception>
    public Task StartAsync(CancellationToken cancellationToken = default) => _transfers.OpenAsync(async () =>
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
                await StartEngineAsync(engine, cancellationToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // A plugin's engine can fail in any way, and mustn't keep the others from running their transfers
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                failed.Add(new EngineFailure(engine, ex));
            }
        }
        FailedEngines = failed;
        _engines = [.. _engines.Where(engine => failed.All(failure => failure.Engine != engine))];

        var kept = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        await _workFolders.OpenAsync(kept.Select(stored => stored.Transfer.Id).ToHashSet(StringComparer.Ordinal), cancellationToken).ConfigureAwait(false);
        await _transfers.TogetherAsync(async () =>
        {
            foreach (var stored in kept)
            {
                await RestoreAsync(stored, cancellationToken).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        await _schedule.StartQueuedAsync().ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>
    /// Adds a transfer, which waits in the queue until it may start. It goes to the resolver named <paramref name="resolver"/>, or
    /// else to the first that takes <paramref name="source"/> (<see cref="Resolvers"/>).
    /// </summary>
    /// <param name="source">What to transfer, such as a link or a folder</param>
    /// <param name="destination">Where to put it, such as a folder</param>
    /// <param name="labels">Labels for the transfer, if any</param>
    /// <param name="limits">The transfer's own limits, if any</param>
    /// <param name="writeMode">What the transfer's writes do when a file is there already</param>
    /// <param name="resolver">The name of the resolver for it, one that takes <paramref name="source"/> or can be
    /// chosen for any link (<see cref="CatalogResolver.AcceptsAnyLink"/>), or <c>null</c> for the first that takes it</param>
    /// <param name="resolverSettings">The transfer's own settings (<see cref="CatalogResolver.TransferSettings"/>) for each resolver
    /// it may go to, by the resolver's name; the transfer keeps those of the one it goes to</param>
    /// <param name="with">Says what else to keep with the transfer from the start, such as that it moves its files
    /// (<see cref="TransferInfo.Move"/>), if anything</param>
    /// <param name="cancellationToken">Stops adding</param>
    /// <returns>The transfer, as it was added</returns>
    /// <exception cref="TransferException">No resolver takes <paramref name="source"/>, or the one named doesn't
    /// (<see cref="TransferErrorKind.Unsupported"/>)</exception>
    /// <exception cref="ArgumentException">There's no resolver named <paramref name="resolver"/>, or a setting isn't one of
    /// its transfers' or can't have its value</exception>
    public async Task<TransferInfo> AddAsync(Uri source, Uri destination, IEnumerable<string>? labels = null, TransferLimits? limits = null,
        TransferWriteMode writeMode = TransferWriteMode.KeepBoth, string? resolver = null,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? resolverSettings = null, Func<TransferInfo, TransferInfo>? with = null,
        CancellationToken cancellationToken = default) =>
        await AddAsync(Prepare(source, destination, labels, limits, writeMode, resolver, resolverSettings, with), cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Adds a transfer that was checked, and starts it if it may start.
    /// </summary>
    /// <returns>The transfer, as it was added</returns>
    public Task<TransferInfo> AddAsync(PreparedTransfer transfer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transfer);
        return _transfers.WhileRunningAsync(async () =>
        {
            var added = await AddToQueueAsync([transfer]).ConfigureAwait(false);
            await _schedule.StartQueuedAsync().ConfigureAwait(false);
            return added[0].Info;
        }, cancellationToken);
    }

    /// <summary>
    /// Adds several transfers in one step: cancelled before it, none of them, and otherwise all. It doesn't wait for those that
    /// may start to do so, which can take an engine a while, such as to fetch a torrent.
    /// </summary>
    /// <returns>The transfers, in their order, all waiting in the queue</returns>
    public async Task<IReadOnlyList<TransferInfo>> AddManyAsync(IReadOnlyCollection<PreparedTransfer> transfers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transfers);
        if (transfers.Count == 0)
        {
            return [];
        }
        return await _transfers.WhileRunningAsync(async () =>
        {
            var added = await AddToQueueAsync(transfers).ConfigureAwait(false);
            _reports.Writer.TryWrite(new QueueChanged());
            return (IReadOnlyList<TransferInfo>)[.. added.Select(transfer => transfer.Info)];
        }, cancellationToken).ConfigureAwait(false);
    }

    // Once they're kept they're added, so from here on nobody but Naqel's end stops it
    private async Task<IReadOnlyList<ManagedTransfer>> AddToQueueAsync(IReadOnlyCollection<PreparedTransfer> transfers)
    {
        var now = _transfers.Now;
        var added = transfers.Select(transfer => LinkPasswords.Of(transfer.Info) is { } passwords
            ? new ManagedTransfer(transfer.Info with { Added = now, HasLinkPasswords = true }, transfer.Engine, engineTransferId: null, passwords)
            : new ManagedTransfer(transfer.Info with { Added = now }, transfer.Engine, engineTransferId: null)).ToList();
        foreach (var transfer in added)
        {
            if (transfer.Passwords is { } passwords)
            {
                await _passwords.KeepAsync(transfer.Info.Id, passwords, _shutdown.Token).ConfigureAwait(false);
            }
        }
        await _store.AddAsync([.. added.Select(transfer => transfer.Stored)], _shutdown.Token).ConfigureAwait(false);
        // Together, so thousands are told of once all are there
        await _transfers.TogetherAsync(() =>
        {
            foreach (var transfer in added)
            {
                _transfers.All.Add(transfer);
                TrackPlacement(transfer);
                _transfers.Emit(TransferEventKind.Added, transfer);
            }
            return Task.CompletedTask;
        }).ConfigureAwait(false);
        return added;
    }

    /// <summary>
    /// Checks a transfer as adding it does, with the same parameters and exceptions, without adding it yet.
    /// </summary>
    public PreparedTransfer Prepare(Uri source, Uri destination, IEnumerable<string>? labels = null, TransferLimits? limits = null,
        TransferWriteMode writeMode = TransferWriteMode.KeepBoth, string? resolver = null,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? resolverSettings = null, Func<TransferInfo, TransferInfo>? with = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        var taker = Resolvers.Match(source, destination, resolver);
        var settings = resolverSettings?.GetValueOrDefault(taker.Name) ?? new Dictionary<string, string>();
        if (taker.ValidateSettings(settings) is { } problem)
        {
            throw new ArgumentException(problem, nameof(resolverSettings));
        }
        return Prepare(taker, source, destination, labels, limits, writeMode, settings, with);
    }

    /// <summary>
    /// Checks a transfer for one resolver that takes its link, with settings its transfers can have, which the caller checked.
    /// </summary>
    /// <exception cref="ArgumentException">There's no way from the resolver's engine to <paramref name="destination"/>
    /// (<see cref="CanSaveTo"/>)</exception>
    public PreparedTransfer Prepare(CatalogResolver resolver, Uri source, Uri destination, IEnumerable<string>? labels = null, TransferLimits? limits = null,
        TransferWriteMode writeMode = TransferWriteMode.KeepBoth, IReadOnlyDictionary<string, string>? settings = null, Func<TransferInfo, TransferInfo>? with = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(source);
        ThrowIfCannotSave(resolver.Engine, destination, nameof(destination));
        var transfer = new TransferInfo
        {
            Id = Guid.NewGuid().ToString("N"),
            Source = source,
            Destination = destination,
            Engine = resolver.Engine.Name,
            Resolver = resolver.Name,
            Limits = limits ?? TransferLimits.None,
            WriteMode = writeMode,
            Settings = new Dictionary<string, string>(settings ?? new Dictionary<string, string>(), StringComparer.Ordinal),
            Labels = new HashSet<string>(labels ?? [], StringComparer.Ordinal)
        };
        return new PreparedTransfer(with?.Invoke(transfer) ?? transfer, resolver.Engine);
    }

    /// <summary>
    /// Whether an engine's transfers can save to <paramref name="destination"/>: whether its storage has what the engine needs of
    /// it (<see cref="ITransferEngine.Needs"/>), or there's a way around.
    /// </summary>
    public bool CanSaveTo(ITransferEngine engine, Uri destination)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(destination);
        return _routes.Find(engine.Needs, destination) != null;
    }

    /// <summary>
    /// Whether a transfer for <paramref name="source"/> would save to <paramref name="destination"/> in the very folder it reads,
    /// so whatever it saved would be the folder's too.
    /// </summary>
    public bool SavesIntoItself(Uri source, Uri destination)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        return _routes.IsWithin(destination, source);
    }

    private void ThrowIfCannotSave(ITransferEngine engine, Uri destination, string parameter)
    {
        if (!CanSaveTo(engine, destination))
        {
            throw new ArgumentException($"{engine.Title} can't save to {destination}", parameter);
        }
    }

    /// <summary>
    /// Pauses a transfer, so it continues where it stopped when resumed. A queued transfer stays out of the queue until then.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such transfer</exception>
    /// <exception cref="InvalidOperationException">The transfer completed or failed</exception>
    /// <exception cref="NotSupportedException">The transfer's engine can't pause</exception>
    public Task PauseAsync(string transferId, CancellationToken cancellationToken = default) => WithTransferAsync(transferId, PauseAsync, cancellationToken);

    /// <summary>
    /// Pauses several transfers, each as <see cref="PauseAsync(string, CancellationToken)"/> does: those that wait first, so none
    /// of them starts in the place of one that was running.
    /// </summary>
    /// <returns>For those that couldn't be paused, by their ids, why</returns>
    public Task<IReadOnlyDictionary<string, Exception>> PauseManyAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken = default) =>
        WithTransfersAsync(transferIds, PauseAsync, cancellationToken);

    private async Task PauseAsync(ManagedTransfer transfer)
    {
        switch (transfer.Info.State)
        {
            case TransferStatus.Paused:
                return;
            case TransferStatus.Completed or TransferStatus.Failed:
                throw new InvalidOperationException($"A transfer that is {transfer.Info.State} can't be paused");
            case TransferStatus.Queued:
                break;
            default:
                if (transfer.EngineTransfer != null)
                {
                    if (!transfer.Engine!.Capabilities.Pause)
                    {
                        throw new NotSupportedException($"The engine {transfer.Engine.Name} can't pause transfers");
                    }
                    await transfer.EngineTransfer.PauseAsync(_shutdown.Token).ConfigureAwait(false);
                }
                break;
        }
        // One that waited to be tried again, or for its storage, waits for the user instead
        var paused = transfer.Info with { State = TransferStatus.Paused, WaitsUntil = null, Error = transfer.Info.State == TransferStatus.Queued ? null : transfer.Info.Error };
        await _transfers.ChangeAsync(transfer, paused, TransferEventKind.StateChanged).ConfigureAwait(false);
    }

    /// <summary>
    /// Continues a paused transfer, or tries a failed one again, or one that waits to be tried again; it waits in the queue for
    /// its turn.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such transfer</exception>
    /// <exception cref="InvalidOperationException">The transfer completed</exception>
    public Task ResumeAsync(string transferId, CancellationToken cancellationToken = default) => WithTransferAsync(transferId, ResumeAsync, cancellationToken);

    /// <summary>
    /// Continues several transfers, each as <see cref="ResumeAsync(string, CancellationToken)"/> does.
    /// </summary>
    /// <returns>For those that couldn't be continued, by their ids, why</returns>
    public Task<IReadOnlyDictionary<string, Exception>> ResumeManyAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken = default) =>
        WithTransfersAsync(transferIds, ResumeAsync, cancellationToken);

    private async Task ResumeAsync(ManagedTransfer transfer)
    {
        switch (transfer.Info.State)
        {
            case TransferStatus.Completed or TransferStatus.Seeding:
                throw new InvalidOperationException("A completed transfer can't be resumed");
            case TransferStatus.Paused or TransferStatus.Failed when transfer.Engine == null:
                throw new InvalidOperationException($"The engine {transfer.Info.Engine} isn't available");
            case TransferStatus.Failed when transfer.Info.Progress.ContentComplete:
                await CompleteAsync(transfer).ConfigureAwait(false);
                break;
            case TransferStatus.Queued when transfer.Info.WaitsUntil != null:
                transfer.WaitingSince = null;
                await _transfers.ChangeAsync(transfer, transfer.Info with { WaitsUntil = null, Error = null }, TransferEventKind.StateChanged).ConfigureAwait(false);
                break;
            case TransferStatus.Paused or TransferStatus.Failed:
                transfer.WaitingSince = null;
                await _transfers.ChangeAsync(transfer, transfer.Info with { State = TransferStatus.Queued, Error = null }, TransferEventKind.StateChanged).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Has a transfer that doesn't run go to another resolver, such as one that failed with the first: it starts over in the
    /// queue, without what it transferred before and the settings chosen for the first.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such transfer</exception>
    /// <exception cref="InvalidOperationException">The transfer runs, or completed</exception>
    /// <exception cref="TransferException">The resolver doesn't take the transfer's link (<see cref="TransferErrorKind.Unsupported"/>)</exception>
    /// <exception cref="ArgumentException">There's no resolver named <paramref name="resolver"/>, or its engine can't save
    /// to the transfer's destination</exception>
    public Task SetResolverAsync(string transferId, string resolver, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return WithTransferAsync(transferId, async transfer =>
        {
            if (transfer.Info.State is not (TransferStatus.Failed or TransferStatus.Paused or TransferStatus.Queued))
            {
                throw new InvalidOperationException($"A transfer that is {transfer.Info.State} can't go to another resolver");
            }
            if (transfer.Info.Move)
            {
                // Only Naqel's own engine moves files, and starting over would delete what was moved
                throw new InvalidOperationException("A transfer that moves files can't go to another resolver");
            }
            var taker = Resolvers.Match(transfer.Info.Source, transfer.Info.Destination, resolver);
            ThrowIfCannotSave(taker.Engine, transfer.Info.Destination, nameof(resolver));
            await TakeFromEngineAsync(transfer, deleteData: true).ConfigureAwait(false);
            transfer.EngineTransferId = null;
            transfer.Engine = taker.Engine;
            transfer.EngineState = TransferStatus.Queued;
            transfer.WaitingSince = null;
            await _store.ClearEngineStateAsync(transferId, _shutdown.Token).ConfigureAwait(false);
            await _links.ForgetAsync(transferId, _shutdown.Token).ConfigureAwait(false);
            await _transfers.ChangeAsync(transfer, transfer.Info with
            {
                Engine = taker.Engine.Name,
                Resolver = taker.Name,
                Settings = new Dictionary<string, string>(StringComparer.Ordinal),
                Progress = TransferSnapshot.Empty,
                State = TransferStatus.Queued,
                Error = null,
                WaitsUntil = null
            }, TransferEventKind.StateChanged).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>
    /// Stops a transfer for good and forgets it, with what its engine can't use anymore of an unfinished one. With
    /// <paramref name="deleteData"/>, its engine also deletes what it transferred. The folders made for what's deleted go
    /// with it, once they're empty. What a transfer moved (<see cref="TransferInfo.Move"/>) stays, whatever <paramref name="deleteData"/>
    /// says, as it may be the only copy.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such transfer</exception>
    /// <exception cref="NotSupportedException">The transfer's engine can't delete what it transferred</exception>
    public Task RemoveAsync(string transferId, bool deleteData = false, CancellationToken cancellationToken = default) =>
        WithTransferAsync(transferId, transfer => RemoveAsync(transfer, deleteData), cancellationToken);

    /// <summary>
    /// Removes several transfers, each as <see cref="RemoveAsync(string, bool, CancellationToken)"/> does.
    /// </summary>
    /// <returns>For those that couldn't be removed, by their ids, why</returns>
    public Task<IReadOnlyDictionary<string, Exception>> RemoveManyAsync(IReadOnlyCollection<string> transferIds, bool deleteData = false, CancellationToken cancellationToken = default) =>
        WithTransfersAsync(transferIds, transfer => RemoveAsync(transfer, deleteData), cancellationToken);

    private async Task RemoveAsync(ManagedTransfer transfer, bool deleteData)
    {
        deleteData &= !transfer.Info.Move;
        if (deleteData && transfer.Engine is { Capabilities.DeleteData: false } engine)
        {
            throw new NotSupportedException($"The engine {engine.Name} can't delete what its transfers transferred");
        }
        await TakeInPlaceAsync(transfer).ConfigureAwait(false);
        // Its files would stay, on the share that isn't there now, and nothing would know of them anymore
        foreach (var place in deleteData && transfer.EngineTransferId != null ? [transfer.Info.Destination, .. transfer.Info.MovedTo.Select(name => StorageLocations.UriOf(name))] : Array.Empty<Uri>())
        {
            if (await _locations.MissingAsync(place, fresh: true, _shutdown.Token).ConfigureAwait(false) is { } missing)
            {
                throw StorageLocations.Gone(missing, TransferSide.Target);
            }
        }
        _prompts.CancelFor(transfer.Info.Id);
        // A completed transfer isn't taken back after a restart, until its engine has to delete what it transferred
        if (deleteData && transfer.EngineTransfer == null && transfer.Engine != null && transfer.EngineTransferId is { } engineTransferId)
        {
            transfer.EngineTransfer = await transfer.Engine.AttachAsync(transfer.Request, engineTransferId, _shutdown.Token).ConfigureAwait(false);
        }
        try
        {
            await TakeFromEngineAsync(transfer, deleteData).ConfigureAwait(false);
        }
        catch (Exception ex) when (transfer.Info.State.IsActive() && !_shutdown.IsCancellationRequested)
        {
            // It stopped, but is there still, to be removed again or to go on, which only the user decides
            await _transfers.ChangeAsync(transfer, transfer.Info with { State = TransferStatus.Failed, Error = TransferError.From(ex) }, TransferEventKind.StateChanged).ConfigureAwait(false);
            throw;
        }
        _transfers.All.Remove(transfer);
        if (deleteData || !transfer.Info.IsCompleted())
        {
            await _folders.DeleteEmptyAsync(transfer.Info, _transfers.All.Select(other => other.Info), _shutdown.Token).ConfigureAwait(false);
        }
        _byRules.TryRemove(transfer.Info.Id, out _);
        await _links.ForgetAsync(transfer.Info.Id, _shutdown.Token).ConfigureAwait(false);
        await _passwords.ForgetAsync(transfer.Info.Id, _shutdown.Token).ConfigureAwait(false);
        await _transfers.ForgetAsync(transfer).ConfigureAwait(false);
    }

    // Has a transfer's engine forget it, with what it can't use anymore of an unfinished one, or with all it transferred; what the
    // transfer saved, the manager deletes itself, whatever the engine can
    private async Task TakeFromEngineAsync(ManagedTransfer transfer, bool deleteData)
    {
        if (transfer.EngineTransfer is { } engineTransfer)
        {
            await engineTransfer.RemoveAsync(deleteData && transfer.Engine!.Capabilities.DeleteData, _shutdown.Token).ConfigureAwait(false);
            transfer.EngineTransfer = null;
        }
        // It may have been placed until it stopped
        await TakeInPlaceAsync(transfer).ConfigureAwait(false);
        if (deleteData)
        {
            await _saved.DeleteAsync(transfer.Info, _shutdown.Token).ConfigureAwait(false);
        }
        else if (await _locations.MissingAsync(transfer.Info.Destination, fresh: true, _shutdown.Token).ConfigureAwait(false) == null)
        {
            await _saved.DeleteUnfinishedAsync(transfer.Info, _shutdown.Token).ConfigureAwait(false);
        }
        _saved.Forget(transfer.Info.Id);
        _files.Forget(transfer.Info.Id);
        await _workFolders.DeleteAsync(transfer.Info.Id, _shutdown.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// What a transfer is doing now, as its engine shows it (<see cref="IEngineTransfer.GetViewAsync"/>); <c>null</c> when its
    /// engine shows none, or it isn't with its engine, as one queued or done before Naqel started.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such transfer</exception>
    public async Task<PluginView?> GetViewAsync(string transferId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transferId);
        var engineTransfer = await _transfers.WhileRunningAsync(() =>
        {
            var transfer = ManagedTransferOf(transferId);
            return Task.FromResult(transfer.Engine is { Capabilities.TransferViews: true } ? transfer.EngineTransfer : null);
        }, cancellationToken).ConfigureAwait(false);
        // Asked again and again, so not while holding up everything else
        return engineTransfer == null ? null : await engineTransfer.GetViewAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The links a transfer gets its content from (<see cref="IEngineTransfer.GetLinksAsync"/>), besides the one it was added with:
    /// what its engine says, or what was kept of a transfer its engine is done with.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such transfer</exception>
    public async Task<IReadOnlyList<TransferFileLinks>> GetLinksAsync(string transferId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transferId);
        var engineTransfer = await _transfers.WhileRunningAsync(() => Task.FromResult(ManagedTransferOf(transferId).EngineTransfer), cancellationToken).ConfigureAwait(false);
        return engineTransfer != null && await engineTransfer.GetLinksAsync(cancellationToken).ConfigureAwait(false) is { Count: > 0 } links ? links : await _links.OfAsync(transferId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes a transfer's own limits, also while it runs.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such transfer</exception>
    /// <exception cref="NotSupportedException">The transfer's engine can't limit single transfers</exception>
    public async Task SetTransferLimitsAsync(string transferId, TransferLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        await WithTransferAsync(transferId, async transfer =>
        {
            if (transfer.Engine is { Capabilities.TransferLimits: false } engine)
            {
                throw new NotSupportedException($"The engine {engine.Name} can't limit single transfers");
            }
            if (transfer.EngineTransfer != null)
            {
                await transfer.EngineTransfer.SetLimitsAsync(limits, _shutdown.Token).ConfigureAwait(false);
            }
            transfer.Info = transfer.Info with { Limits = limits };
            await _transfers.SaveAsync(transfer).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        // Only now does whoever looks at the transfer find its new limits, so none that begins meanwhile keeps the old ones
        _deliveries.Update(transferId);
    }

    /// <summary>
    /// Changes the limits of every engine that can limit its transfers together. Each engine gets the whole limit.
    /// </summary>
    public Task SetEngineLimitsAsync(EngineLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return _transfers.WhileRunningAsync(async () =>
        {
            foreach (var engine in _engines.Where(engine => engine.Capabilities.EngineLimits))
            {
                await engine.SetLimitsAsync(limits, _shutdown.Token).ConfigureAwait(false);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Changes how many transfers may run at once. More start queued transfers at once; fewer let running transfers finish.
    /// </summary>
    public Task SetMaxActiveTransfersAsync(int maxActiveTransfers, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxActiveTransfers);
        return SetMaximumAsync(() => _schedule.MaxActive = maxActiveTransfers, cancellationToken);
    }

    /// <summary>
    /// Changes how many transfers may run at once with one site or server, 0 for no limit, as
    /// <see cref="SetMaxActiveTransfersAsync"/> does for all of them.
    /// </summary>
    public Task SetMaxActiveTransfersPerHostAsync(int maxActiveTransfersPerHost, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxActiveTransfersPerHost);
        return SetMaximumAsync(() => _schedule.MaxActivePerHost = maxActiveTransfersPerHost, cancellationToken);
    }

    /// <summary>
    /// Has transfers work in another folder (<see cref="TransferManagerOptions.WorkFolder"/>), of this manager alone too, or with another
    /// limit (<see cref="TransferManagerOptions.WorkFolderLimit"/>). Those that have content in the folder they're in now finish
    /// there, after which it's deleted.
    /// </summary>
    public async Task SetWorkFolderAsync(string workFolder, long? limit, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(workFolder);
        await _workFolders.ChangeAsync(workFolder, limit, cancellationToken).ConfigureAwait(false);
        await CheckQueueAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>How many bytes transfers have in the folder they work in now.</summary>
    public long MeasureWorkFolder() => _workFolders.Measure();

    /// <summary>
    /// Starts the queued transfers that may start now, such as after a plugin's setting for how many run at once from its host
    /// changed, which the queue otherwise sees only once a transfer ends.
    /// </summary>
    public Task CheckQueueAsync(CancellationToken cancellationToken = default) => SetMaximumAsync(() => { }, cancellationToken);

    private Task SetMaximumAsync(Action set, CancellationToken cancellationToken) => _transfers.WhileRunningAsync(async () =>
    {
        set();
        await _schedule.StartQueuedAsync().ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>
    /// Replaces a transfer's labels.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such transfer</exception>
    public Task SetLabelsAsync(string transferId, IEnumerable<string> labels, CancellationToken cancellationToken = default) => WithTransferAsync(transferId, async transfer =>
    {
        ArgumentNullException.ThrowIfNull(labels);
        await _transfers.ChangeDataAsync(transfer, transfer.Info with { Labels = new HashSet<string>(labels, StringComparer.Ordinal) }).ConfigureAwait(false);
    }, cancellationToken);

    // Keeps something with a transfer that was learned since it was added
    internal Task NoteAsync(string transferId, Func<TransferInfo, TransferInfo> note, CancellationToken cancellationToken) =>
        WithTransferAsync(transferId, transfer => _transfers.ChangeDataAsync(transfer, note(transfer.Info)), cancellationToken);

    /// <summary>
    /// Adds an engine while the manager runs, such as a plugin's. It's offered new transfers before the engines the manager
    /// has, and takes back the transfers it ran before, which were waiting for it.
    /// </summary>
    /// <exception cref="InvalidOperationException">An engine of that name is there already</exception>
    public Task AddEngineAsync(ITransferEngine engine, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(engine);
        return _transfers.WhileRunningAsync(async () =>
        {
            if (_engines.Any(known => known.Name == engine.Name))
            {
                throw new InvalidOperationException($"There's an engine {engine.Name} already");
            }
            await StartEngineAsync(engine, cancellationToken).ConfigureAwait(false);
            _engines = [engine, .. _engines];
            foreach (var transfer in _transfers.All.Where(transfer => transfer.Engine == null && transfer.Info.Engine == engine.Name))
            {
                transfer.Engine = engine;
                await AttachAsync(transfer, engine, cancellationToken).ConfigureAwait(false);
            }
            await _schedule.StartQueuedAsync().ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>
    /// Removes an engine while the manager runs, such as when its plugin unloads, and stops it. Its transfers stay, waiting
    /// for it to come back: paused ones can't be resumed, and queued ones fail, until it does.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such engine</exception>
    /// <exception cref="PluginInUseException">A transfer of the engine runs</exception>
    public async Task RemoveEngineAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        var stopping = await _transfers.WhileRunningAsync(() =>
        {
            var engine = _engines.FirstOrDefault(known => known.Name == name) ?? throw new KeyNotFoundException($"There's no engine {name}");
            var running = _transfers.All.Where(transfer => transfer.Engine == engine && transfer.Info.State.IsRunning()).Select(transfer => transfer.Info).ToList();
            if (running.Count > 0)
            {
                throw new PluginInUseException($"The engine {name} runs {running.Count} transfer(s)", running);
            }
            _engines = [.. _engines.Where(known => known != engine)];
            foreach (var transfer in _transfers.All.Where(transfer => transfer.Engine == engine))
            {
                transfer.Engine = null;
                transfer.EngineTransfer = null;
            }
            return Task.FromResult(engine);
        }, cancellationToken).ConfigureAwait(false);
        // Not under the lock, as one that hangs would hold up every transfer
        await StopEngineAsync(stopping, UnloadsWithin).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds an observer while the manager runs; it hears the events from now on.
    /// </summary>
    public Task AddObserverAsync(ITransferObserver observer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observer);
        return _transfers.WhileRunningAsync(() =>
        {
            _observers.Add(new ObserverQueue(observer, OnObserverFailed, _shutdown.Token));
            return Task.CompletedTask;
        }, cancellationToken);
    }

    /// <summary>
    /// Removes an observer while the manager runs, once it has handled the events it already has.
    /// </summary>
    public async Task RemoveObserverAsync(ITransferObserver observer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observer);
        var queue = await _transfers.UnderLockAsync(() =>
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
    /// Stops the queue, the observers and the engines. The engines keep what they need to continue their transfers, and
    /// the store keeps the transfers as they were, so the next start goes on with them.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (!await _transfers.CloseAsync().ConfigureAwait(false))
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

    // On a thread of its own, on which one that never ends is left behind
    private Task StartEngineAsync(ITransferEngine engine, CancellationToken cancellationToken) =>
        Task.Run(() => engine.StartAsync(_engineHost!, cancellationToken), cancellationToken).WaitAsync(StartsWithin, _time, cancellationToken);

    // Stops an engine, however it fails to: one that throws or hangs keeps neither its plugin nor Naqel from going on
    internal async Task StopEngineAsync(ITransferEngine engine, TimeSpan patience)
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
            PluginGuard.Report(queue.Observer, nameof(ITransferObserver.OnEventAsync), new TimeoutException($"It still hadn't finished after {UnloadsWithin.TotalSeconds:0} seconds"));
        }
    }

    // A command on one transfer, after which another may start
    private Task WithTransferAsync(string transferId, Func<ManagedTransfer, Task> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transferId);
        return _transfers.WhileRunningAsync(async () =>
        {
            await action(ManagedTransferOf(transferId)).ConfigureAwait(false);
            await _schedule.StartQueuedAsync().ConfigureAwait(false);
        }, cancellationToken);
    }

    // A command on several transfers, those that don't run first. The lock is let go every so often, so that what else happens
    // isn't held up by thousands of them, or by files that take long to delete; cancelled, those not reached yet stay as
    // they are
    private async Task<IReadOnlyDictionary<string, Exception>> WithTransfersAsync(IReadOnlyCollection<string> transferIds, Func<ManagedTransfer, Task> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transferIds);
        var running = Transfers.Where(transfer => transfer.State.IsActive()).Select(transfer => transfer.Id).ToHashSet(StringComparer.Ordinal);
        var left = new Queue<string>(transferIds.Distinct(StringComparer.Ordinal).OrderBy(running.Contains));
        var failed = new Dictionary<string, Exception>(StringComparer.Ordinal);
        try
        {
            while (left.Count > 0)
            {
                await _transfers.WhileRunningAsync(() => _transfers.TogetherAsync(async () =>
                {
                    var began = Stopwatch.GetTimestamp();
                    for (var i = 0; i < MostInTurn && Stopwatch.GetElapsedTime(began) < LongestTurn && left.TryDequeue(out var transferId); i++)
                    {
                        try
                        {
                            await action(ManagedTransferOf(transferId)).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (!_shutdown.IsCancellationRequested)
                        {
                            failed[transferId] = ex;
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

    private ManagedTransfer ManagedTransferOf(string transferId) =>
        _transfers.All.Find(transfer => transfer.Info.Id == transferId) ?? throw new KeyNotFoundException($"There's no transfer {transferId}");

    // A transfer that was running when the app stopped waits in the queue again; its engine gets it back paused
    private async Task RestoreAsync(StoredTransfer stored, CancellationToken cancellationToken)
    {
        var engine = _engines.FirstOrDefault(engine => engine.Name == stored.Transfer.Engine);
        var transfer = new ManagedTransfer(stored.Transfer, engine, stored.EngineTransferId, await _passwords.OfAsync(stored.Transfer, cancellationToken).ConfigureAwait(false));
        _transfers.All.Add(transfer);
        TrackPlacement(transfer);

        if (engine == null)
        {
            if (transfer.Info.State is not (TransferStatus.Completed or TransferStatus.Seeding))
            {
                transfer.Info = transfer.Info with
                {
                    State = TransferStatus.Failed,
                    Error = new TransferError(TransferErrorKind.Unsupported, $"The engine {stored.Transfer.Engine} isn't available", IsTransient: false)
                };
                await _transfers.SaveAsync(transfer).ConfigureAwait(false);
            }
            return;
        }

        if (!await AttachAsync(transfer, engine, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var state = transfer.Info.State switch
        {
            TransferStatus.Paused or TransferStatus.Failed or TransferStatus.Completed => transfer.Info.State,
            _ => TransferStatus.Queued
        };
        if (state != transfer.Info.State)
        {
            transfer.Info = transfer.Info with { State = state };
        }
        if (state == TransferStatus.Queued)
        {
            // One that waited to be tried again is tried now
            transfer.Info = transfer.Info with { WaitsUntil = null, Error = null };
        }
        await _transfers.SaveAsync(transfer).ConfigureAwait(false);
    }

    // The engine takes back a transfer it ran before; false when it failed to, and the transfer failed
    private async Task<bool> AttachAsync(ManagedTransfer transfer, ITransferEngine engine, CancellationToken cancellationToken)
    {
        if (transfer.Info.State != TransferStatus.Completed && transfer.EngineTransferId is { } engineTransferId)
        {
            // One that didn't answer isn't waited for again, for each of its transfers
            var attaching = _stuck == engine
                ? Task.FromException<IEngineTransfer?>(new TimeoutException($"The engine {engine.Name} isn't responding"))
                : Task.Run(() => engine.AttachAsync(transfer.Request, engineTransferId, cancellationToken), cancellationToken);
            try
            {
                transfer.EngineTransfer = await attaching.WaitAsync(StartsWithin, _time, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                if (!attaching.IsCompleted)
                {
                    _stuck = engine;
                }
                // One transfer the engine can't take back doesn't keep the others from starting
                transfer.Info = transfer.Info with { State = TransferStatus.Failed, Error = TransferError.From(ex) };
                await _transfers.SaveAsync(transfer).ConfigureAwait(false);
                return false;
            }
            if (transfer.EngineTransfer == null)
            {
                // The engine forgot the transfer; it starts over
                transfer.EngineTransferId = null;
            }
        }
        return true;
    }

    private void TrackPlacement(ManagedTransfer transfer)
    {
        if (transfer.Info.ByRules)
        {
            _byRules[transfer.Info.Id] = transfer;
        }
    }

    /// <summary>
    /// Moves or renames something in a location with <paramref name="move"/>, keeping the transfers in step: completed ones find
    /// their files where they are now, and one that shares them, such as a torrent, stops for the move and goes on after.
    /// </summary>
    /// <typeparam name="T">What moving it answers</typeparam>
    /// <param name="planned">What's to be moved, and where to</param>
    /// <param name="deleting">Whether it's to be deleted there, which it can't be while a transfer shares it</param>
    /// <param name="move">Moves it in its storage, and says where it is then, which may differ from what was planned</param>
    /// <param name="cancellationToken">Stops waiting for the move before</param>
    /// <exception cref="FilesInUseException">A transfer that isn't completed reads or saves it, or one shares it that's to be
    /// deleted; nothing was moved</exception>
    public Task<T> MoveFilesAsync<T>(ItemMove planned, bool deleting, Func<Task<(T Result, string Path)>> move, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentNullException.ThrowIfNull(move);
        return _moves.MoveAsync(planned, deleting, move, cancellationToken);
    }

    /// <summary>
    /// Has something other than a transfer write a file, such as whoever uses Naqel's API, so no transfer writes it at the same time;
    /// transfers that are to replace it wait until <c>Claim</c> is disposed of.
    /// </summary>
    /// <param name="destination">The file's link, as a transfer would have it</param>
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
        // No transfer's id, as whoever this is for doesn't wait in the queue
        var id = $"naqel.{Guid.NewGuid():N}";
        try
        {
            return await _files.ClaimAsync(id, destination, target, about, waits: false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileInUseException or TransferException { Kind: TransferErrorKind.AlreadyExists })
        {
            _files.Forget(id);
            return null;
        }
    }

    // Where a transfer's content goes, now its engine knows what it holds. An engine asks also while it adds the transfer, under the
    // manager's lock, so this takes none: where the transfer goes is kept at once, and the transfer says so with the next messages.
    private async Task<Uri> PlaceAsync(TransferRequest request, TransferContent content, CancellationToken cancellationToken)
    {
        if (!_byRules.TryGetValue(request.TransferId, out var transfer))
        {
            return request.Destination;
        }
        var destination = await _store.GetEngineStateAsync(request.TransferId, PlacedKey, cancellationToken).ConfigureAwait(false) is { } kept ? new Uri(kept) : null;
        if (destination == null)
        {
            destination = transfer.Engine is { } engine && _placement?.Place(transfer.Info, engine, content) is { } placed ? placed : request.Destination;
            if (LinkPasswords.Of(transfer.Info with { Source = request.Source, Destination = destination }) is { } passwords && passwords != transfer.Passwords)
            {
                await _passwords.KeepAsync(request.TransferId, passwords, cancellationToken).ConfigureAwait(false);
                transfer.Passwords = passwords;
            }
            await _store.SetEngineStateAsync(request.TransferId, PlacedKey, LinkPasswords.Without(destination).OriginalString, cancellationToken).ConfigureAwait(false);
            _reports.Writer.TryWrite(new TransferPlaced(request.TransferId, LinkPasswords.Without(destination)));
            return destination;
        }
        _reports.Writer.TryWrite(new TransferPlaced(request.TransferId, destination));
        return LinkPasswords.Whole(destination, transfer.Passwords?.Destination);
    }

    // Where an unfinished transfer was placed, which its message may not have said yet, or never did as Naqel ended before it: what
    // the transfer wrote is there
    private async Task TakeInPlaceAsync(ManagedTransfer transfer)
    {
        if (!transfer.Info.IsCompleted() && _byRules.ContainsKey(transfer.Info.Id)
            && await _store.GetEngineStateAsync(transfer.Info.Id, PlacedKey, _shutdown.Token).ConfigureAwait(false) is { } placed)
        {
            transfer.Info = transfer.Info with { Destination = new Uri(placed) };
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
                    await _transfers.UnderLockAsync(() => TakeInAsync(message), _shutdown.Token).ConfigureAwait(false);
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
        var transfer = _transfers.All.Find(transfer => transfer.Info.Id == message.TransferId);
        if (transfer == null)
        {
            return;
        }
        var before = transfer.Info.State;
        // A report from before the transfer last started, such as that it paused, says nothing about its new run
        if (message is EngineReport report && transfer.EngineTransfer != null && report.Sequence > transfer.StartedAfter)
        {
            await ApplyAsync(transfer, report.Snapshot).ConfigureAwait(false);
        }
        else if (message is TransferPlaced placed && transfer.Info.Destination != placed.Destination)
        {
            await _transfers.ChangeDataAsync(transfer, transfer.Info with { Destination = placed.Destination }).ConfigureAwait(false);
        }
        else if (message is PromptChange)
        {
            await UpdatePromptsAsync(transfer).ConfigureAwait(false);
        }
        // Progress alone, which comes many times a second, changes nothing about what may start
        if (transfer.Info.State != before)
        {
            await _schedule.StartQueuedAsync().ConfigureAwait(false);
        }
    }

    // What an engine reports drives a running transfer's state; for a transfer the manager holds, such as a paused one, only
    // its progress counts
    private async Task ApplyAsync(ManagedTransfer transfer, TransferSnapshot snapshot)
    {
        var info = transfer.Info with { Progress = snapshot };
        if (transfer.Holds > 0)
        {
            // It only stopped for its files to be moved, and goes on after
            transfer.Info = info;
            return;
        }
        transfer.EngineState = snapshot.State;
        if (snapshot is { ContentComplete: true, State: not TransferStatus.Seeding })
        {
            // What's still shared may be read from there
            await _workFolders.DeleteAsync(transfer.Info.Id, _shutdown.Token).ConfigureAwait(false);
        }
        switch (transfer.Info.State)
        {
            case TransferStatus.Queued or TransferStatus.Paused or TransferStatus.Failed:
                transfer.Info = info;
                return;

            case TransferStatus.Completed or TransferStatus.Seeding:
                // After completing, only seeding starting or stopping changes the state
                var after = snapshot.State == TransferStatus.Seeding ? TransferStatus.Seeding : TransferStatus.Completed;
                if (after != transfer.Info.State)
                {
                    await _transfers.ChangeAsync(transfer, info with { State = after }, TransferEventKind.StateChanged).ConfigureAwait(false);
                }
                else
                {
                    transfer.Info = info;
                }
                return;
        }

        if (snapshot.ContentComplete)
        {
            transfer.Info = info;
            // Its engine doesn't take it back after a restart
            await _links.KeepAsync(transfer.Info.Id, transfer.EngineTransfer!.GetLinksAsync, _shutdown.Token).ConfigureAwait(false);
            await CompleteAsync(transfer).ConfigureAwait(false);
        }
        else if (snapshot.State == TransferStatus.Failed)
        {
            transfer.Info = info;
            await _schedule.FailAsync(transfer, snapshot.Error ?? new TransferError(TransferErrorKind.Unknown, "The engine reported a failure without an error", IsTransient: false)).ConfigureAwait(false);
        }
        else if (snapshot.State == TransferStatus.Transferring && snapshot.Total != null && !transfer.HasRoom && await LacksRoomAsync(transfer, info).ConfigureAwait(false))
        {
            // It waits, or failed, before it has written much
        }
        else if (transfer.OpenPrompts > 0)
        {
            // The transfer awaits the user's response, whatever the engine is doing meanwhile
            transfer.Info = info;
        }
        else if (snapshot.State is TransferStatus.Completed or TransferStatus.Seeding or TransferStatus.Queued)
        {
            // Not a state an engine reports without its content being complete; only the progress counts
            transfer.Info = info;
        }
        else if (snapshot.State != transfer.Info.State)
        {
            await _transfers.ChangeAsync(transfer, info with { State = snapshot.State }, TransferEventKind.StateChanged).ConfigureAwait(false);
        }
        else
        {
            transfer.Info = info;
        }
    }

    // Its content is complete; only under the lock
    private async Task CompleteAsync(ManagedTransfer transfer)
    {
        var state = transfer.EngineState == TransferStatus.Seeding ? TransferStatus.Seeding : TransferStatus.Completed;
        // A transfer that completed before, such as a seeding one after a restart, doesn't complete again
        var kind = transfer.Info.Completed == null ? TransferEventKind.Completed : TransferEventKind.StateChanged;
        await _transfers.ChangeAsync(transfer, transfer.Info with { State = state, Completed = transfer.Info.Completed ?? _transfers.Now, Error = null }, kind).ConfigureAwait(false);
        await _schedule.StartQueuedAsync().ConfigureAwait(false);
    }

    // Looks once whether the disk has room for a transfer, as soon as that says how much it is, and stops it where it hasn't
    private async Task<bool> LacksRoomAsync(ManagedTransfer transfer, TransferInfo info)
    {
        (transfer.Info, transfer.HasRoom) = (info, true);
        var looks = new DiskRoom.Looks();
        if (!transfer.Engine!.Capabilities.Pause || await _disks.LackingAsync(transfer, begun: true, looks: looks).ConfigureAwait(false) == null)
        {
            return false;
        }
        // Meanwhile it went on writing, and what it has written since its report is both gone from the disk and not to come any
        // more: by what it has now, a small file may be there already
        transfer.Info = info with { Progress = info.Progress with { Transferred = Math.Max(info.Progress.Transferred, transfer.EngineTransfer!.Snapshot.Transferred) } };
        if (await _disks.LackingAsync(transfer, begun: true, looks: looks).ConfigureAwait(false) is not { } lacking)
        {
            transfer.Info = info;
            return false;
        }
        await transfer.EngineTransfer!.PauseAsync(_shutdown.Token).ConfigureAwait(false);
        await _schedule.FailAsync(transfer, lacking).ConfigureAwait(false);
        return true;
    }

    // A running transfer with an open prompt awaits the response, and goes back to what its engine does once none is open
    private async Task UpdatePromptsAsync(ManagedTransfer transfer)
    {
        transfer.OpenPrompts = _prompts.CountFor(transfer.Info.Id);
        if (transfer.OpenPrompts > 0 && transfer.Info.State.IsActive() && transfer.Info.State != TransferStatus.AwaitingResponse)
        {
            await _transfers.ChangeAsync(transfer, transfer.Info with { State = TransferStatus.AwaitingResponse }, TransferEventKind.StateChanged).ConfigureAwait(false);
        }
        else if (transfer.OpenPrompts == 0 && transfer.Info.State == TransferStatus.AwaitingResponse && transfer.EngineState != TransferStatus.AwaitingResponse)
        {
            var state = transfer.EngineState.IsActive() ? transfer.EngineState : TransferStatus.Preparing;
            await _transfers.ChangeAsync(transfer, transfer.Info with { State = state }, TransferEventKind.StateChanged).ConfigureAwait(false);
        }
    }

    // Hands an event to the observers, which it's emitted for under the lock, so each gets them in order
    private void Dispatch(TransferEvent transferEvent)
    {
        foreach (var observer in _observers)
        {
            observer.Post(transferEvent);
        }
        // Whether a transfer's files continue is decided as it completes
        if (transferEvent.Kind == TransferEventKind.Completed && _startFollowUps)
        {
            _followUps?.Post(transferEvent);
        }
    }

    private void OnObserverFailed(ITransferObserver observer, TransferEvent transferEvent, Exception exception)
    {
        PluginGuard.Report(observer, $"{nameof(ITransferObserver.OnEventAsync)}, {transferEvent.Kind} of transfer {transferEvent.Transfer.Id}", exception);
        try
        {
            ObserverFailed?.Invoke(observer, transferEvent, exception);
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
