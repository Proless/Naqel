using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// A job as the manager knows it, at a moment: what was added, where it stands, and the data kept with it.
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
    /// Data plugins keep with the job, such as what a completion step did with it. Keys start with the plugin's name,
    /// such as <c>myplugin.moved</c>; keys starting with <c>naqel.</c> belong to Naqel itself.
    /// </summary>
    public IReadOnlyDictionary<string, string> Data { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// What it's called until its files say: what its engine learned (<see cref="JobSnapshot.Title"/>), or what it was called
    /// as it was added, such as a video's title from the playlist it's from, kept in <see cref="Data"/> as <c>title</c>;
    /// <c>null</c> where neither is known.
    /// </summary>
    public string? Title => Progress.Title ?? (Data.TryGetValue("title", out var title) ? title : null);

    /// <summary>
    /// Whether it moves files from one storage location to another, or within one, rather than copying them: each original is
    /// deleted once its copy is there and was compared with it. What it moved may be the only copy, so removing the job never
    /// deletes it. Kept in <see cref="Data"/> as <c>move</c>.
    /// </summary>
    public bool Move => Data.ContainsKey("move");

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
