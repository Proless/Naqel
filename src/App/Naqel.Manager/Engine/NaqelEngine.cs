using System.Collections.Concurrent;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// Naqel's own engine: a transfer resolves its reference with the source resolvers into one or more files, and moves each
/// to the target the destination resolves to, as a <see cref="TransferOperation"/>, with everything the transfer engine
/// does. It handles every reference its resolvers handle, so it goes after engines for particular protocols.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A link to a site shows its files before its transfer is added (<see cref="InspectAsync"/>), from what its resolver
/// says while resolving it, and the transfer moves only those chosen.</item>
/// <item>A transfer whose resolver is a plugin's <see cref="TransferResolver"/> is resolved by that one alone, and its destination
/// by that one first.</item>
/// <item>A transfer moves its files one after another; each file uses parallel parts as the transfer options allow. One that's
/// gone at its source doesn't keep the others from moving: the transfer fails once they have, and trying it again asks only
/// for what's missing. One its resolver could only place, not name, takes its name from its source.</item>
/// <item>Two transfers never write the same file at once (<see cref="WrittenFiles"/>): the later one keeps both under the next
/// name, waits in the queue to replace it, or fails.</item>
/// <item>What a transfer needs to continue lives in the manager's engine state: which files are done, and the current
/// file's checkpoint. Pausing, a failure or a restart therefore continue where the transfer stopped.</item>
/// <item>The engine's limit is one <see cref="BandwidthLimiter"/> all its transfers share; a transfer's own limits apply to its
/// current transfer on top.</item>
/// <item>Removing a transfer discards what an unfinished file's target kept, through the target's own abort, and with its data
/// it deletes finished files in storages that can delete them (<see cref="Storage.IStorageDelete"/>) and in a folder of the
/// computer, a <c>file:</c> destination. Finished files elsewhere, such as uploaded to a link, stay. The folders made for
/// what's deleted go too, once they're empty, but not the destination.</item>
/// </list>
/// </remarks>
public sealed class NaqelEngine : ITransferEngine
{
    /// <summary>
    /// The engine's name, which the manager keeps with its transfers.
    /// </summary>
    public const string EngineName = "naqel";

    private readonly ConcurrentDictionary<string, NaqelTransfer> _transfers = new();
    private readonly BandwidthLimiter _limiter = new(0);
    private volatile ResolverSet _resolvers;
    private IEngineHost? _host;
    private WrittenFiles _files = new(() => { });

    /// <summary>
    /// An engine with the resolvers and transfer settings in <paramref name="options"/>.
    /// </summary>
    public NaqelEngine(NaqelEngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _resolvers = new ResolverSet([.. options.SourceResolvers], [.. options.TargetResolvers], [.. options.ShownResolvers], [.. options.AddedResolvers]);
        TransferOptions = options.TransferOptions ?? throw new ArgumentException("The engine needs transfer options", nameof(options));
        Client = new TransferClient(TransferOptions, _limiter);
    }

    /// <inheritdoc />
    public string Name => EngineName;

    /// <inheritdoc />
    public string Title => "Direct";

    /// <inheritdoc />
    public EngineCapabilities Capabilities { get; } = new() { Pause = true, TransferLimits = true, EngineLimits = true, DeleteData = true };

    /// <inheritdoc />
    /// <remarks>The files of a link to download (<see cref="InspectAsync"/> offers them), all of them where none is chosen.</remarks>
    public IReadOnlyList<SettingDefinition> TransferSettings { get; } = [LinkFiles.Definition];

    /// <summary>
    /// The source resolvers, in the order the engine asks them.
    /// </summary>
    public IReadOnlyList<ISourceResolver> SourceResolvers => _resolvers.Sources;

    /// <summary>
    /// The target resolvers, in the order the engine asks them.
    /// </summary>
    public IReadOnlyList<ITargetResolver> TargetResolvers => _resolvers.Targets;

    /// <summary>
    /// The resolvers the user can choose by name, whose transfers the engine runs beside its own.
    /// </summary>
    public IReadOnlyList<TransferResolver> AddedResolvers => _resolvers.Added;

    internal TransferOptions TransferOptions { get; }

    internal TransferClient Client { get; }

    internal IEngineHost Host => _host ?? throw new InvalidOperationException("The engine hasn't started");

    /// <summary>Whether what a transfer that starts now writes is read back and compared.</summary>
    internal bool ReadBack => TransferOptions.ReadBack || _host is EngineHost { CheckSavedFiles: true };

    /// <summary>The files its transfers write now, which the manager's queue knows too.</summary>
    internal WrittenFiles Files => _files;

    /// <summary>
    /// Replaces the resolvers while the engine runs, such as when a plugin loads or unloads. Transfers that start after use
    /// the new ones; a transfer resolving meanwhile goes on with those it began with.
    /// </summary>
    /// <param name="sources">The source resolvers, in the order to ask them</param>
    /// <param name="targets">The target resolvers, in the order to ask them</param>
    /// <param name="shown">Those of <paramref name="sources"/> whose links are shown before a transfer is added
    /// (<see cref="NaqelEngineOptions.ShownResolvers"/>)</param>
    /// <param name="added">The resolvers the user can choose by name</param>
    public void SetResolvers(IEnumerable<ISourceResolver> sources, IEnumerable<ITargetResolver> targets, IEnumerable<ISourceResolver> shown, IEnumerable<TransferResolver> added)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(targets);
        _resolvers = new ResolverSet([.. sources], [.. targets], [.. shown], [.. added]);
    }

    /// <summary>What resolves the link of a transfer with the resolver <paramref name="name"/>.</summary>
    /// <exception cref="TransferException">There's no such resolver now, such as while its plugin is off</exception>
    internal IReadOnlyList<ISourceResolver> SourcesFor(string name)
    {
        var resolvers = _resolvers;
        return name is "" or EngineName ? resolvers.Sources
            : Array.Find(resolvers.Added, resolver => resolver.Name == name) is { } added ? added.Sources is { } sources ? [sources] : resolvers.Sources
            : throw new TransferException($"The resolver {name} isn't available", TransferErrorKind.Unsupported, side: TransferSide.Source);
    }

    /// <summary>What resolves the destination of a transfer with the resolver <paramref name="name"/>.</summary>
    internal IReadOnlyList<ITargetResolver> TargetsFor(string name)
    {
        var resolvers = _resolvers;
        return Array.Find(resolvers.Added, resolver => resolver.Name == name)?.Targets is { } targets ? [targets, .. resolvers.Targets] : resolvers.Targets;
    }

    /// <summary>Reads what a resolver needs of other links, with the engine's own resolvers.</summary>
    internal ILinkReader Reader => new LinkReader(this);

    /// <summary>Whether one of its resolvers uploads to a link.</summary>
    internal bool UploadsTo(Uri link) => Array.Exists(_resolvers.Targets, resolver => resolver.Takes(link));

    /// <summary>The target of what a transfer of another engine uploads to the link it goes to.</summary>
    /// <param name="request">The transfer</param>
    /// <param name="path">The content's path within that link, or empty for what the link itself stands for</param>
    /// <param name="info">What's known of the content</param>
    /// <param name="cancellationToken">Stops resolving</param>
    internal Task<ITransferTarget> UploadAsync(TransferRequest request, string path, SourceInfo info, CancellationToken cancellationToken) =>
        Resolve.TargetAsync(request.Destination, path, info, Guarded(TargetsFor(request.Resolver)), ContextOf(request), cancellationToken).AsTask();

    /// <summary>What a transfer's resolvers go by: they can ask the user about the transfer, read other links, and write with its mode.</summary>
    internal ResolveContext ContextOf(TransferRequest request) => ResolveContext.Default
        .With(new TransferContext(request.TransferId, Host.PromptFor(request.TransferId)))
        .With(Reader)
        .With(new StorageResolveOptions { Mode = request.WriteMode })
        .With(new FileResolveOptions
        {
            Conflict = request.WriteMode switch
            {
                WriteMode.Fail => FileConflict.Fail,
                WriteMode.KeepBoth => FileConflict.KeepBoth,
                _ => FileConflict.Overwrite
            }
        });

    /// <summary>
    /// The plugins a transfer's current or last run used: those whose resolvers resolved its reference or destination, and
    /// whose code made its sources, targets and storages (see <see cref="PluginHost.OwnerOf"/>).
    /// </summary>
    public IReadOnlyCollection<string> PluginsUsedBy(string transferId) =>
        _transfers.TryGetValue(transferId, out var transfer) ? transfer.UsedPlugins : [];

    /// <inheritdoc />
    public bool CanHandle(Uri reference) => reference != null && SourceResolvers.Any(resolver => resolver.Takes(reference));

    /// <inheritdoc />
    public TransferHost? HostOf(Uri reference) =>
        Array.Find(_resolvers.Sources, resolver => resolver.Takes(reference)) is ISiteHost site
            ? PluginGuard.Ask(site, nameof(ISiteHost.HostOf), () => site.HostOf(reference), otherwise: null) : null;

    /// <inheritdoc />
    /// <remarks>
    /// A site's link shows what resolving it says, a file's name and size or a folder's files, and asks nothing more of
    /// the files themselves. There's no transfer yet, so its resolver has no <see cref="TransferContext"/> to ask the user through.
    /// </remarks>
    public async Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var resolvers = _resolvers;
        return Array.Find(resolvers.Sources, resolver => resolver.Takes(reference)) is { } resolver && resolvers.Shown.Contains(resolver)
            ? await ViewOfAsync(reference, resolvers.Sources, cancellationToken).ConfigureAwait(false)
            : null;
    }

    /// <summary>What a link holds as the resolver chosen for it says.</summary>
    internal Task<PluginView?> InspectWithAsync(ISourceResolver sources, Uri reference, CancellationToken cancellationToken) => ViewOfAsync(reference, [sources], cancellationToken);

    private Task<PluginView?> ViewOfAsync(Uri reference, IReadOnlyList<ISourceResolver> sources, CancellationToken cancellationToken) =>
        LinkFiles.ViewOfAsync(Resolve.SourcesAsync(reference, Guarded(sources), ResolveContext.Default.With(Reader), cancellationToken: cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task StartAsync(IEngineHost host, CancellationToken cancellationToken)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _files = (host as EngineHost)?.Files ?? _files;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IEngineTransfer> AddAsync(TransferRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var transfer = Register(request);
        transfer.Start();
        return Task.FromResult<IEngineTransfer>(transfer);
    }

    /// <inheritdoc />
    /// <remarks>Every transfer can be found again: what it needs to continue is in the manager's engine state.</remarks>
    public Task<IEngineTransfer?> AttachAsync(TransferRequest request, string engineTransferId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult<IEngineTransfer?>(engineTransferId == request.TransferId ? Register(request) : null);
    }

    /// <inheritdoc />
    public Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        _limiter.BytesPerSecond = limits.MaxBytesPerSecond;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    /// <remarks>Those it goes on with; the manager knows the others.</remarks>
    public Task<IReadOnlyList<string>> FilesOfAsync(TransferRequest request, string engineTransferId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        // One that completed before the engine started isn't here, but what's kept of it is
        return (_transfers.GetValueOrDefault(request.TransferId) ?? new NaqelTransfer(this, request)).UnfinishedFilesAsync(cancellationToken);
    }

    /// <summary>
    /// Stops every transfer, keeping what they need to continue.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var transfer in _transfers.Values)
        {
            await transfer.StopAsync().ConfigureAwait(false);
        }
        _transfers.Clear();
    }

    internal void Forget(NaqelTransfer transfer) => _transfers.TryRemove(new KeyValuePair<string, NaqelTransfer>(transfer.Id, transfer));

    private NaqelTransfer Register(TransferRequest request)
    {
        var transfer = new NaqelTransfer(this, request);
        _transfers[request.TransferId] = transfer;
        return transfer;
    }

    // Resolvers as a link is resolved with them, whose own asks each in turn: one that throws takes nothing
    internal static IReadOnlyList<ISourceResolver> Guarded(IEnumerable<ISourceResolver> resolvers) => [.. resolvers.Select(resolver => new GuardedSource(resolver))];

    internal static IReadOnlyList<ITargetResolver> Guarded(IEnumerable<ITargetResolver> resolvers) => [.. resolvers.Select(resolver => new GuardedTarget(resolver))];

    private sealed class GuardedSource(ISourceResolver inner) : ISourceResolver
    {
        public bool CanResolve(Uri reference) => inner.Takes(reference);

        public IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, CancellationToken cancellationToken) => inner.ResolveAsync(reference, context, cancellationToken);
    }

    private sealed class GuardedTarget(ITargetResolver inner) : ITargetResolver
    {
        public bool CanResolve(Uri destination) => inner.Takes(destination);

        public ValueTask<ITransferTarget> ResolveAsync(Uri destination, string relativePath, SourceInfo? info, ResolveContext context, CancellationToken cancellationToken) =>
            inner.ResolveAsync(destination, relativePath, info, context, cancellationToken);
    }

    // The resolvers of one moment, replaced together, so nobody sees a plugin's half there and half gone
    private sealed record ResolverSet(ISourceResolver[] Sources, ITargetResolver[] Targets, ISourceResolver[] Shown, TransferResolver[] Added);
}
