using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// A job as the manager knows it, at a moment: what was added, where it stands, and what's kept with it.
/// </summary>
public sealed record JobInfo
{
    /// <summary>The manager's id for the job.</summary>
    public required string Id { get; init; }

    /// <summary>What to transfer, as it was added.</summary>
    public required Uri Reference { get; init; }

    /// <summary>Where to put it.</summary>
    public required Uri Destination { get; init; }

    /// <summary>The name of the engine that runs the job (<see cref="ITransferEngine.Name"/>).</summary>
    public required string Engine { get; init; }

    /// <summary>
    /// The name of the resolver that says how to get at what the job transfers (<see cref="TransferResolver.Name"/>), or the
    /// engine's, when it takes the link itself.
    /// </summary>
    public string Resolver { get; init; } = "";

    /// <summary>Where the job stands.</summary>
    public JobState State { get; init; } = JobState.Queued;

    /// <summary>What the engine last reported: progress, files, and the error of a failed job.</summary>
    public JobSnapshot Progress { get; init; } = JobSnapshot.Empty;

    /// <summary>The job's own limits.</summary>
    public JobLimits Limits { get; init; } = JobLimits.None;

    /// <summary>What the job's writes do when a file is there already.</summary>
    public WriteMode WriteMode { get; init; } = WriteMode.KeepBoth;

    /// <summary>
    /// The job's own settings, by key, among its engine's <see cref="ITransferEngine.JobSettings"/>, as they were chosen when
    /// it was added; one that isn't here is the engine's to decide.
    /// </summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>Labels the user gave the job, such as <c>work</c>, for grouping and filtering.</summary>
    public IReadOnlySet<string> Labels { get; init; } = new HashSet<string>();

    /// <summary>
    /// What it's called until its files say: what its engine learned (<see cref="JobSnapshot.Title"/>), or what it was called
    /// as it was added (<see cref="GivenTitle"/>); <c>null</c> where neither is known.
    /// </summary>
    public string? Title => Progress.Title ?? GivenTitle;

    /// <summary>What it was called as it was added, such as a video's title from the playlist it's from, or <c>null</c>.</summary>
    public string? GivenTitle { get; init; }

    /// <summary>The id of the plugin that added the job (<see cref="IJobs"/>), or <c>null</c> for one the user added.</summary>
    public string? AddedBy { get; init; }

    /// <summary>
    /// Whether it was added without a destination while the user had rules, which say where it goes, rather than the user
    /// for this one.
    /// </summary>
    public bool ByRules { get; init; }

    /// <summary>
    /// The folder it was given of its own in its destination, such as one for all of a playlist's videos, or empty: also in
    /// the destination the rules say, and deleted, once empty, with the last of its jobs.
    /// </summary>
    public string Folder { get; init; } = "";

    /// <summary>
    /// Whether it moves files from one storage location to another, or within one, rather than copying them: each original is
    /// deleted once its copy is there and was compared with it. What it moved may be the only copy, so removing the job never
    /// deletes it.
    /// </summary>
    public bool Move { get; init; }

    /// <summary>
    /// The names of the locations the user may have moved its files to since it completed, beside the one it saved to
    /// (<see cref="SavedFile.LocationName"/>).
    /// </summary>
    public IReadOnlyList<string> MovedTo { get; init; } = [];

    /// <summary>The ids of the jobs its finished files continued as, such as a torrent's once its torrent file was there.</summary>
    public IReadOnlyList<string> ContinuedAs { get; init; } = [];

    /// <summary>The id of the job whose finished file it continues, such as the download of its torrent file, or <c>null</c>.</summary>
    public string? ContinuedFrom { get; init; }

    /// <summary>Why a finished file another engine takes couldn't be continued, a line for each, or <c>null</c>.</summary>
    public string? FollowUpProblem { get; init; }

    /// <summary>
    /// Whether its link or its destination has a user name and password in it, which only its engine gets: they're left out of
    /// <see cref="Reference"/> and <see cref="Destination"/>.
    /// </summary>
    public bool HasLinkPasswords { get; init; }

    /// <summary>When the job was added.</summary>
    public DateTimeOffset Added { get; init; }

    /// <summary>When the job completed, or <c>null</c>.</summary>
    public DateTimeOffset? Completed { get; init; }

    /// <summary>
    /// Why the job failed, when its state is <see cref="JobState.Failed"/>, or why it waits in the
    /// queue: until a time (<see cref="WaitsUntil"/>), or, without one, until what holds its location is there, such as a
    /// network share that isn't mounted.
    /// </summary>
    public JobError? Error { get; init; }

    /// <summary>
    /// When a <see cref="JobState.Queued"/> job is tried again, as the other side asked it to come back later
    /// (<see cref="JobError.RetryDelay"/>); it holds no place meanwhile, and resuming it tries it at once. <c>null</c>
    /// for a job that waits only for its turn, or for its location (<see cref="Error"/>). A job isn't kept waiting through a restart, but tried again.
    /// </summary>
    public DateTimeOffset? WaitsUntil { get; init; }
}
