using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Contracts;

/// <summary>
/// Adding jobs, and what can be done with them.
/// </summary>
public interface IJobOperations
{
    /// <summary>
    /// Every job, in the order they were added.
    /// </summary>
    Task<IReadOnlyList<JobInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// One job.
    /// </summary>
    /// <exception cref="NaqelException">There's no such job (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<JobInfo> GetAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// How fast all jobs together went over the last five minutes, for a graph that isn't empty when it opens; what comes
    /// after it is in the progress the events report (<see cref="JobsProgressed"/>).
    /// </summary>
    /// <returns>The speeds, the oldest first, each until the next one; none while nothing was transferred. They aren't kept
    /// through a restart.</returns>
    Task<IReadOnlyList<SpeedSample>> GetSpeedHistoryAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a job, which waits in the queue until it may start.
    /// </summary>
    /// <returns>The job, as it was added</returns>
    /// <exception cref="NaqelException">Nothing handles its link (<see cref="NaqelErrorCode.UnsupportedLink"/>), or
    /// its destination isn't one this Naqel saves to (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task<JobInfo> AddAsync(AddJobRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds several jobs in one step, such as for every link pasted. Each is checked by itself: one that can't be added
    /// keeps none of the others from it. Cancelled before that step, it adds none.
    /// </summary>
    /// <returns>For each request, in their order, the job as it was added, still waiting in the queue, or why it wasn't</returns>
    Task<IReadOnlyList<AddJobResult>> AddManyAsync(IReadOnlyList<AddJobRequest> requests, CancellationToken cancellationToken = default);

    /// <summary>
    /// Has the resolver a job for a link would go to look at it first, such as for a video's title and the qualities it
    /// has, without adding a job.
    /// </summary>
    /// <returns>The resolver, and what it found, if it has anything to say before a job runs</returns>
    /// <exception cref="NaqelException">Nothing takes the link, or its resolver can't read it
    /// (<see cref="NaqelErrorCode.UnsupportedLink"/>, or as the resolver says), such as for want of an account at the
    /// service its plugin signs in to (<see cref="NaqelErrorCode.SignInNeeded"/>)</exception>
    Task<InspectedLink> InspectAsync(InspectLinkRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores a small file from the user's own device, such as a torrent file, which a server can't read by itself, so a job
    /// can be added for it by the link this answers. It's deleted once its job is removed, or after a day without one.
    /// </summary>
    /// <param name="name">The file's name, such as <c>ubuntu.torrent</c></param>
    /// <param name="content">What's in it, of 20 MB at most</param>
    /// <param name="cancellationToken">Stops storing it</param>
    /// <exception cref="NaqelException">No resolver takes such a file (<see cref="NaqelErrorCode.UnsupportedLink"/>), or it's
    /// too big or not a file's name (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task<StoredFile> StoreFileAsync(string name, Stream content, CancellationToken cancellationToken = default);

    /// <summary>
    /// What a job is doing now, in more detail than its progress, as its engine shows it, such as a torrent's peers and
    /// trackers. A UI asks again every few seconds while it shows it, where its engine has views
    /// (<see cref="EngineCapabilities.JobViews"/>).
    /// </summary>
    /// <exception cref="NaqelException">There's no such job (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<JobView> GetViewAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The links a job gets its files from, as far as they're known now, besides the one it was added with, such as the one a
    /// file host's file is downloaded from. They're kept with the job; a direct one may expire.
    /// </summary>
    /// <exception cref="NaqelException">There's no such job (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<IReadOnlyList<JobFileLinks>> GetLinksAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pauses a job, so it continues where it stopped when resumed.
    /// </summary>
    Task PauseAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pauses several jobs, each by itself: one that can't be paused keeps none of the others from it. Cancelled, those not
    /// reached yet stay as they are.
    /// </summary>
    /// <returns>Those that couldn't be paused, and why; none when all are</returns>
    Task<IReadOnlyList<JobFailure>> PauseManyAsync(IReadOnlyCollection<string> jobIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Continues a paused job, or tries a failed one again; it waits in the queue for its turn.
    /// </summary>
    Task ResumeAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Continues several jobs, or tries them again, each by itself, as <see cref="PauseManyAsync"/> pauses them.
    /// </summary>
    /// <returns>Those that couldn't be continued, and why; none when all are</returns>
    Task<IReadOnlyList<JobFailure>> ResumeManyAsync(IReadOnlyCollection<string> jobIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Has a job that doesn't run go to another resolver, such as one that failed with the first: it starts over in the
    /// queue, without what it transferred before and the settings chosen for the first.
    /// </summary>
    /// <exception cref="NaqelException">It runs or completed (<see cref="NaqelErrorCode.InvalidState"/>), or the resolver
    /// doesn't take its link (<see cref="NaqelErrorCode.UnsupportedLink"/>)</exception>
    Task SetResolverAsync(string jobId, string resolver, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops a job for good and forgets it. With <paramref name="deleteData"/>, what it transferred is deleted too, but never
    /// what it moved (<see cref="JobInfo.Move"/>).
    /// </summary>
    Task RemoveAsync(string jobId, bool deleteData = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops several jobs for good and forgets them, each by itself, as <see cref="PauseManyAsync"/> pauses them. With
    /// <paramref name="deleteData"/>, what they transferred is deleted too, but never what they moved.
    /// </summary>
    /// <returns>Those that couldn't be removed, and why; none when all are</returns>
    Task<IReadOnlyList<JobFailure>> RemoveManyAsync(IReadOnlyCollection<string> jobIds, bool deleteData = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes a job's own limits, also while it runs.
    /// </summary>
    Task SetLimitsAsync(string jobId, JobLimits limits, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces a job's labels.
    /// </summary>
    Task SetLabelsAsync(string jobId, IReadOnlyCollection<string> labels, CancellationToken cancellationToken = default);
}

/// <summary>
/// How fast all jobs together went at a time.
/// </summary>
/// <param name="Time">When it was</param>
/// <param name="BytesPerSecond">The speeds of the jobs that were transferring, together</param>
public sealed record SpeedSample(DateTimeOffset Time, double BytesPerSecond);

/// <summary>
/// What became of one of several jobs added together.
/// </summary>
/// <param name="Job">The job, as it was added, or <c>null</c> when it wasn't</param>
/// <param name="Error">Why it wasn't added, or <c>null</c> when it was</param>
public sealed record AddJobResult(JobInfo? Job, NaqelError? Error);

/// <summary>
/// One of several jobs that something couldn't be done with.
/// </summary>
/// <param name="JobId">The job</param>
/// <param name="Error">Why it couldn't</param>
public sealed record JobFailure(string JobId, NaqelError Error);

/// <summary>
/// A link to look at before a job is added for it.
/// </summary>
/// <param name="Reference">The link</param>
public sealed record InspectLinkRequest(Uri Reference)
{
    /// <summary>
    /// The name of the resolver to look at it, as in <see cref="AddJobRequest.Resolver"/>; <c>null</c> for the first that
    /// takes it.
    /// </summary>
    public string? Resolver { get; init; }

    /// <summary>What's chosen for the job so far, by the keys of the resolver's settings for a job; empty the first time.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// What the resolver a job for a link would go to found out about it.
/// </summary>
/// <param name="Resolver">The resolver's name (<see cref="ResolverInfo.Name"/>)</param>
/// <param name="View">What it found, and how a job for the link can download it, or <c>null</c> when it has nothing to say
/// before the job runs: then <see cref="ResolverInfo.JobSettings"/> are those it can have</param>
public sealed record InspectedLink(string Resolver, PluginView? View);

/// <summary>
/// Which resolver a job is to go to.
/// </summary>
/// <param name="Resolver">The resolver's name (<see cref="ResolverInfo.Name"/>)</param>
public sealed record SetResolverRequest(string Resolver);

/// <summary>
/// A file stored from the user's own device.
/// </summary>
/// <param name="Link">The link to add a job for it by</param>
public sealed record StoredFile(Uri Link);

/// <summary>
/// What a job is doing now, as its engine shows it.
/// </summary>
/// <param name="View">The engine's view of the job, or <c>null</c> where it shows none, as for an engine without views
/// or a job it doesn't run now</param>
public sealed record JobView(PluginView? View);

/// <summary>
/// A job to add.
/// </summary>
/// <param name="Reference">What to transfer, such as a link</param>
public sealed record AddJobRequest(Uri Reference)
{
    /// <summary>
    /// Where to put it, such as <c>location://downloads/</c>, or <c>null</c> for where the user's rules say
    /// (<see cref="NaqelSettings.Rules"/>), or else <see cref="NaqelSettings.DefaultDestination"/>.
    /// </summary>
    public Uri? Destination { get; init; }

    /// <summary>
    /// The folder in the destination, the rules' too, to put it in, as a <see cref="RelativePath"/>, which keeps the jobs
    /// for each of what one link holds together (<see cref="ViewItem.Folder"/>); empty for none.
    /// </summary>
    public string Folder { get; init; } = "";

    /// <summary>
    /// Whether to move what <see cref="Reference"/> leads to, a file or folder in a location, to <see cref="Destination"/>, in
    /// the same location or another, rather than copy it: each original is deleted once its copy is there and was compared with
    /// it. Removing the job never deletes what it moved.
    /// </summary>
    public bool Move { get; init; }

    /// <summary>What to call it until its files say, such as <see cref="ViewItem.Title"/>, or <c>null</c>.</summary>
    public string? Title { get; init; }

    /// <summary>Labels for the job.</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];

    /// <summary>The job's own limits, or <c>null</c> for none.</summary>
    public JobLimits? Limits { get; init; }

    /// <summary>
    /// What the job's writes do when a file is there already, or <c>null</c> for <see cref="NaqelSettings.WriteMode"/>.
    /// </summary>
    public WriteMode? WriteMode { get; init; }

    /// <summary>
    /// The name of the resolver for it (<see cref="ResolverInfo.Name"/>): one that takes the link, or one that can be
    /// chosen for any link (<see cref="ResolverInfo.AcceptsAnyLink"/>), such as the video engine's for a page; <c>null</c>
    /// for the first that takes it, in the user's order (<see cref="NaqelSettings.ResolverOrder"/>).
    /// </summary>
    public string? Resolver { get; init; }

    /// <summary>
    /// The job's own settings (<see cref="ResolverInfo.JobSettings"/>) for each resolver it may go to, by the resolver's
    /// name, such as a video's quality; the job keeps those of the one it goes to, and its engine decides the rest.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Settings { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();
}
