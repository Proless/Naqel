namespace Naqel.Plugins;

/// <summary>
/// One job of an engine. A job isn't one transfer: it can have many files, such as a folder or a torrent, and keep
/// running after its content is complete, such as a torrent that seeds.
/// </summary>
public interface IEngineJob
{
    /// <summary>
    /// The engine's own id for the job, which the manager keeps to find it again with
    /// <see cref="ITransferEngine.AttachAsync"/>.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// What the job is doing now. Safe to read from any thread.
    /// </summary>
    JobSnapshot Snapshot { get; }

    /// <summary>
    /// Stops the job so it can continue later where it stopped. Completes once it has stopped.
    /// </summary>
    Task PauseAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Continues a paused or failed job.
    /// </summary>
    Task ResumeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Stops the job for good and forgets it, deleting what it transferred when <paramref name="deleteData"/> is set and
    /// the engine can (<see cref="EngineCapabilities.DeleteData"/>), with the folders it made for that, once they're empty,
    /// but not the job's destination. What nothing could use once the job is gone, such as part of a file under a name of
    /// the engine's own, it deletes either way.
    /// </summary>
    Task RemoveAsync(bool deleteData, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the job's own limits, also while it runs.
    /// </summary>
    Task SetLimitsAsync(JobLimits limits, CancellationToken cancellationToken);

    /// <summary>
    /// What the job is doing now, in more detail than its snapshot, as a view of its own, such as a torrent's peers and
    /// trackers; <c>null</c> for none, as unless the engine says otherwise. While a UI shows it, it asks again every few
    /// seconds, so it answers quickly, from what the engine knows. It's to look at: a UI leaves out its fields and items
    /// to choose from, as what's chosen in it isn't kept. Its engine says it has views
    /// (<see cref="EngineCapabilities.JobViews"/>).
    /// </summary>
    Task<PluginView?> GetViewAsync(CancellationToken cancellationToken) => Task.FromResult<PluginView?>(null);

    /// <summary>
    /// The links the job gets its content from, as far as they're known now, for the user to copy: what its own link led to,
    /// such as the one a file host's file is downloaded from, or a torrent file's magnet link. None, as unless the engine says
    /// otherwise.
    /// </summary>
    Task<IReadOnlyList<JobFileLinks>> GetLinksAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<JobFileLinks>>([]);
}
