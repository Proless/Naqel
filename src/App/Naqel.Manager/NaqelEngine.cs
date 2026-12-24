using System.Collections.Concurrent;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Naqel's own engine: a job resolves its reference with the source resolvers into one or more files, and moves each
/// to the target the destination resolves to, as a <see cref="TransferOperation"/>, with everything the transfer engine
/// does. It handles every reference its resolvers handle, so it goes after engines for particular protocols.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A link to a site shows its files before its job is added (<see cref="InspectAsync"/>), from what its resolver
/// says while resolving it, and the job moves only those chosen.</item>
/// <item>A job whose resolver is a plugin's <see cref="TransferResolver"/> is resolved by that one alone, and its destination
/// by that one first.</item>
/// <item>A job moves its files one after another; each file uses parallel parts as the transfer options allow. One that's
/// gone at its source doesn't keep the others from moving: the job fails once they have, and trying it again asks only
/// for what's missing. One its resolver could only place, not name, takes its name from its source.</item>
/// <item>What a job needs to continue lives in the manager's engine state: which files are done, and the current
/// file's checkpoint. Pausing, a failure or a restart therefore continue where the job stopped.</item>
/// <item>The engine's limit is one <see cref="BandwidthLimiter"/> all its jobs share; a job's own limits apply to its
/// current transfer on top.</item>
/// <item>Removing a job with its data discards what an unfinished file's target kept, through the target's own abort,
/// and deletes finished files in storages that can delete them (<see cref="Storage.IStorageDelete"/>). Finished files
/// elsewhere, such as in a folder given by a plain <c>file:</c> destination, stay.</item>
/// </list>
/// </remarks>
public sealed class NaqelEngine : ITransferEngine
{
    /// <summary>
    /// The engine's name, which the manager keeps with its jobs.
    /// </summary>
    public const string EngineName = "naqel";

    private readonly ConcurrentDictionary<string, NaqelJob> _jobs = new();
    private readonly BandwidthLimiter _limiter = new(0);
    private volatile ISourceResolver[] _sources;
    private volatile ITargetResolver[] _targets;
    private volatile ISourceResolver[] _shown;
    private volatile TransferResolver[] _added;
    private IEngineHost? _host;

    /// <summary>
    /// An engine with the resolvers and transfer settings in <paramref name="options"/>.
    /// </summary>
    public NaqelEngine(NaqelEngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _sources = [.. options.SourceResolvers];
        _targets = [.. options.TargetResolvers];
        _shown = [.. options.ShownResolvers];
        _added = [.. options.AddedResolvers];
        TransferOptions = options.TransferOptions ?? throw new ArgumentException("The engine needs transfer options", nameof(options));
        Client = new TransferClient(TransferOptions, _limiter);
    }

    /// <inheritdoc />
    public string Name => EngineName;

    /// <inheritdoc />
    public string Title => "Direct";

    /// <inheritdoc />
    public EngineCapabilities Capabilities { get; } = new() { Pause = true, JobLimits = true, EngineLimits = true, DeleteData = true };

    /// <inheritdoc />
    /// <remarks>The files of a link to download (<see cref="InspectAsync"/> offers them), all of them where none is chosen.</remarks>
    public IReadOnlyList<SettingDefinition> JobSettings { get; } = [LinkFiles.Definition];

    /// <summary>
    /// The source resolvers, in the order the engine asks them.
    /// </summary>
    public IReadOnlyList<ISourceResolver> SourceResolvers => _sources;

    /// <summary>
    /// The target resolvers, in the order the engine asks them.
    /// </summary>
    public IReadOnlyList<ITargetResolver> TargetResolvers => _targets;

    /// <summary>
    /// The resolvers the user can choose by name, whose jobs the engine runs beside its own.
    /// </summary>
    public IReadOnlyList<TransferResolver> AddedResolvers => _added;

    internal TransferOptions TransferOptions { get; }

    internal TransferClient Client { get; }

    internal IEngineHost Host => _host ?? throw new InvalidOperationException("The engine hasn't started");

    /// <summary>
    /// Replaces the resolvers while the engine runs, such as when a plugin loads or unloads. Jobs that start after use
    /// the new ones; a job resolving meanwhile goes on with those it began with.
    /// </summary>
    /// <param name="sources">The source resolvers, in the order to ask them</param>
    /// <param name="targets">The target resolvers, in the order to ask them</param>
    /// <param name="shown">Those of <paramref name="sources"/> whose links are shown before a job is added
    /// (<see cref="NaqelEngineOptions.ShownResolvers"/>)</param>
    /// <param name="added">The resolvers the user can choose by name</param>
    public void SetResolvers(IEnumerable<ISourceResolver> sources, IEnumerable<ITargetResolver> targets, IEnumerable<ISourceResolver> shown, IEnumerable<TransferResolver> added)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(targets);
        _sources = [.. sources];
        _targets = [.. targets];
        _shown = [.. shown];
        _added = [.. added];
    }

    /// <summary>What resolves the link of a job with the resolver <paramref name="name"/>.</summary>
    /// <exception cref="TransferException">There's no such resolver now, such as while its plugin is off</exception>
    internal IReadOnlyList<ISourceResolver> SourcesFor(string name) =>
        name is "" or EngineName ? _sources
        : Array.Find(_added, resolver => resolver.Name == name) is { } added ? added.Sources is { } sources ? [sources] : _sources
        : throw new TransferException($"The resolver {name} isn't available", TransferErrorKind.Unsupported, side: TransferSide.Source);

    /// <summary>What resolves the destination of a job with the resolver <paramref name="name"/>.</summary>
    internal IReadOnlyList<ITargetResolver> TargetsFor(string name) =>
        Array.Find(_added, resolver => resolver.Name == name)?.Targets is { } targets ? [targets, .. _targets] : _targets;

    /// <summary>Reads what a resolver needs of other links, with the engine's own resolvers.</summary>
    internal ILinkReader Reader => new LinkReader(this);

    /// <summary>
    /// The plugins a job's current or last run used: those whose resolvers resolved its reference or destination, and
    /// whose code made its sources, targets and storages (see <see cref="PluginHost.OwnerOf"/>).
    /// </summary>
    public IReadOnlyCollection<string> PluginsUsedBy(string jobId) =>
        _jobs.TryGetValue(jobId, out var job) ? job.UsedPlugins : [];

    /// <inheritdoc />
    public bool CanHandle(Uri reference) => reference != null && SourceResolvers.Any(resolver => resolver.CanResolve(reference));

    /// <inheritdoc />
    public JobHost? HostOf(Uri reference) =>
        (Array.Find(_sources, resolver => resolver.CanResolve(reference)) as ISiteHost)?.HostOf(reference);

    /// <inheritdoc />
    /// <remarks>
    /// A site's link shows what resolving it says, a file's name and size or a folder's files, and asks nothing more of
    /// the files themselves. There's no job yet, so its resolver has no <see cref="JobContext"/> to ask the user through.
    /// </remarks>
    public async Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var sources = _sources;
        return Array.Find(sources, resolver => resolver.CanResolve(reference)) is { } resolver && _shown.Contains(resolver)
            ? await ViewOfAsync(reference, sources, cancellationToken).ConfigureAwait(false)
            : null;
    }

    /// <summary>What a link holds as the resolver chosen for it says.</summary>
    internal Task<PluginView?> InspectWithAsync(ISourceResolver sources, Uri reference, CancellationToken cancellationToken) => ViewOfAsync(reference, [sources], cancellationToken);

    private Task<PluginView?> ViewOfAsync(Uri reference, IReadOnlyList<ISourceResolver> sources, CancellationToken cancellationToken) =>
        LinkFiles.ViewOfAsync(Resolve.SourcesAsync(reference, sources, ResolveContext.Default.With(Reader), cancellationToken: cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task StartAsync(IEngineHost host, CancellationToken cancellationToken)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IEngineJob> AddAsync(JobRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var job = Register(request);
        job.Start();
        return Task.FromResult<IEngineJob>(job);
    }

    /// <inheritdoc />
    /// <remarks>Every job can be found again: what it needs to continue is in the manager's engine state.</remarks>
    public Task<IEngineJob?> AttachAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult<IEngineJob?>(engineJobId == request.JobId ? Register(request) : null);
    }

    /// <inheritdoc />
    public Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        _limiter.BytesPerSecond = limits.MaxBytesPerSecond;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> FilesOfAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken) =>
        Known(request).FilesAsync(cancellationToken);

    /// <inheritdoc />
    public Task FilesMovedAsync(JobRequest request, string engineJobId, ItemMove move, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(move);
        return Known(request).MovedAsync(move, cancellationToken);
    }

    // The job as it runs or ran, or for one that completed before the engine started, only to look at what's kept of it
    private NaqelJob Known(JobRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _jobs.GetValueOrDefault(request.JobId) ?? new NaqelJob(this, request);
    }

    /// <summary>
    /// Stops every job, keeping what they need to continue.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var job in _jobs.Values)
        {
            await job.StopAsync().ConfigureAwait(false);
        }
        _jobs.Clear();
    }

    internal void Forget(NaqelJob job) => _jobs.TryRemove(new KeyValuePair<string, NaqelJob>(job.Id, job));

    private NaqelJob Register(JobRequest request)
    {
        var job = new NaqelJob(this, request);
        _jobs[request.JobId] = job;
        return job;
    }
}
