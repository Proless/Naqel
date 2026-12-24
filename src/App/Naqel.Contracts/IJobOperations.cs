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
    /// Has the engine that would run a job for a link look at it first, such as for a video's title and the qualities it
    /// has, without adding a job.
    /// </summary>
    /// <returns>The engine, and what it found, if it has anything to say before a job runs</returns>
    /// <exception cref="NaqelException">Nothing handles the link, or its engine can't read it
    /// (<see cref="NaqelErrorCode.UnsupportedLink"/>, or as the engine says), such as for want of an account at the
    /// service its plugin signs in to (<see cref="NaqelErrorCode.SignInNeeded"/>)</exception>
    Task<InspectedLink> InspectAsync(InspectLinkRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// What a job is doing now, in more detail than its progress, as its engine shows it, such as a torrent's peers and
    /// trackers. A UI asks again every few seconds while it shows it, where its engine has views
    /// (<see cref="EngineCapabilities.JobViews"/>).
    /// </summary>
    /// <exception cref="NaqelException">There's no such job (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<JobView> GetViewAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pauses a job, so it continues where it stopped when resumed.
    /// </summary>
    Task PauseAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Continues a paused job, or tries a failed one again; it waits in the queue for its turn.
    /// </summary>
    Task ResumeAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops a job for good and forgets it. With <paramref name="deleteData"/>, what it transferred is deleted too.
    /// </summary>
    Task RemoveAsync(string jobId, bool deleteData = false, CancellationToken cancellationToken = default);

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
/// What became of one of several jobs added together.
/// </summary>
/// <param name="Job">The job, as it was added, or <c>null</c> when it wasn't</param>
/// <param name="Error">Why it wasn't added, or <c>null</c> when it was</param>
public sealed record AddJobResult(JobInfo? Job, NaqelError? Error);

/// <summary>
/// A link to look at before a job is added for it.
/// </summary>
/// <param name="Reference">The link</param>
public sealed record InspectLinkRequest(Uri Reference)
{
    /// <summary>
    /// The name of the engine to look at it, as in <see cref="AddJobRequest.Engine"/>; <c>null</c> for the first engine
    /// that handles it.
    /// </summary>
    public string? Engine { get; init; }

    /// <summary>What's chosen for the job so far, by the keys of the engine's settings for a job; empty the first time.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// What the engine that would run a job for a link found out about it.
/// </summary>
/// <param name="Engine">The engine's name (<see cref="EngineInfo.Name"/>)</param>
/// <param name="View">What it found, and how a job for the link can download it, as the engine shows it, or <c>null</c> when
/// it has nothing to say before the job runs: then <see cref="EngineInfo.JobSettings"/> are those it can have</param>
public sealed record InspectedLink(string Engine, PluginView? View);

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

    /// <summary>Labels for the job.</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];

    /// <summary>The job's own limits, or <c>null</c> for none.</summary>
    public JobLimits? Limits { get; init; }

    /// <summary>
    /// What the job's writes do when a file is there already, or <c>null</c> for <see cref="NaqelSettings.WriteMode"/>.
    /// </summary>
    public WriteMode? WriteMode { get; init; }

    /// <summary>
    /// The name of the engine to run it (<see cref="EngineInfo.Name"/>): one that handles the link, or one that can be
    /// chosen for any link (<see cref="EngineCapabilities.AnyLink"/>), such as the video engine for a page; <c>null</c>
    /// for the first engine that handles it.
    /// </summary>
    public string? Engine { get; init; }

    /// <summary>
    /// The job's own settings (<see cref="EngineInfo.JobSettings"/>) for each engine that may run it, by the engine's
    /// name, such as a video's quality; the job keeps those of the engine that runs it, and the engine decides the rest.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Settings { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();
}
