using System.Diagnostics.CodeAnalysis;
using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// What the manager offers an engine: a way to report changes, and a place to keep state.
/// </summary>
public interface IEngineHost
{
    /// <summary>
    /// Tells the manager what a job is doing now: its state, its progress, its files. Call it from any thread and as
    /// often as something changes; the manager keeps the latest, and only the job's state changes are kept for good.
    /// </summary>
    /// <param name="jobId">The manager's id for the job, from <see cref="JobRequest.JobId"/></param>
    /// <param name="snapshot">What the job is doing now</param>
    void Report(string jobId, JobSnapshot snapshot);

    /// <summary>
    /// Where the engine keeps what it needs to continue its jobs after a restart, such as checkpoints, for an engine
    /// that has no store of its own. The manager deletes a job's state when the job is removed.
    /// </summary>
    IEngineState State { get; }

    /// <summary>
    /// Prompts the user about a job, such as for a password its link needs; the job awaits the response
    /// (<see cref="JobState.AwaitingResponse"/>) until the user gives it.
    /// </summary>
    /// <param name="jobId">The manager's id for the job</param>
    IUserPrompt PromptFor(string jobId);

    /// <summary>
    /// Where a job's content goes, now its engine knows what it holds: into the folder the user's rules say for it, such as
    /// videos into one of their own, or where the job goes already, as when the user chose a destination themselves. An
    /// engine asks once it knows its files' names, before it saves any, and saves into the answer from then on, as it
    /// stays the same for the job; its request has it too after a restart.
    /// </summary>
    /// <param name="request">The job, as the engine has it</param>
    /// <param name="content">What it holds, as far as the engine knows</param>
    /// <param name="cancellationToken">Stops waiting</param>
    Task<Uri> PlaceAsync(JobRequest request, JobContent content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult(request.Destination);
    }

    /// <summary>
    /// A job's files: a folder of its own on this computer to work in, and those it saves, which Naqel keeps, deletes with
    /// the job and finds where the user moves them. Asked again, such as after a restart or once the job was placed
    /// (<see cref="PlaceAsync"/>), it answers the same files.
    /// </summary>
    /// <param name="request">The job, with the destination it saves to</param>
    /// <param name="cancellationToken">Stops looking what the destination is</param>
    /// <exception cref="TransferException">The destination's storage can't say what's there</exception>
    Task<IJobFiles> OpenFilesAsync(JobRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// The storage and the path in it that <paramref name="reference"/> stands for, for an engine that reads or writes files
    /// through Naqel's storages itself: a link into a storage location, such as <c>location://nas/films/</c>, or a
    /// <c>file:</c> link where Naqel may use local files, as on the desktop, whose storage is a folder of this computer
    /// (<see cref="ILocalStorage"/>) as a location's may be. <c>false</c> for anything else, such as a <c>file:</c> link on a
    /// server.
    /// </summary>
    /// <param name="reference">A link to a file or a folder</param>
    /// <param name="storage">The storage it's in</param>
    /// <param name="path">The path in it</param>
    bool TryLocate(Uri reference, [NotNullWhen(true)] out IStorage? storage, [NotNullWhen(true)] out string? path)
    {
        storage = null;
        path = null;
        return false;
    }

    /// <summary>
    /// Checks that what holds a location is there now, such as the share mounted on its folder, for an engine that saves
    /// there only at its end: Naqel checks as a job starts, and what's saved while the share is gone would be on the disk
    /// below it. A job that fails so waits in the queue until it's back. Any other link has nothing to check.
    /// </summary>
    /// <param name="reference">A link into a location, such as the job's destination</param>
    /// <param name="cancellationToken">Stops checking</param>
    /// <exception cref="TransferException">It isn't there</exception>
    Task CheckStorageAsync(Uri reference, CancellationToken cancellationToken) => Task.CompletedTask;
}
