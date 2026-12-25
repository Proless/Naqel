namespace Naqel.Manager;

/// <summary>
/// Where the manager keeps its jobs and the engines' state for them, so they survive a restart.
/// </summary>
/// <remarks>
/// The manager saves a job when its state, limits, labels or data change, not on every bit of progress. Calls can
/// come from several threads at once.
/// </remarks>
public interface IJobStore
{
    /// <summary>
    /// Every job kept, in the order they were added.
    /// </summary>
    Task<IReadOnlyList<StoredJob>> LoadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Keeps new jobs, in their order after those there: all of them, or none when it fails.
    /// </summary>
    Task AddAsync(IReadOnlyCollection<StoredJob> jobs, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps jobs, replacing what was kept for each before, in one step: all of them, or none when it fails.
    /// </summary>
    Task SaveAsync(IReadOnlyCollection<StoredJob> jobs, CancellationToken cancellationToken);

    /// <summary>
    /// Forgets jobs and the engines' state for them, in one step.
    /// </summary>
    Task DeleteAsync(IReadOnlyCollection<string> jobIds, CancellationToken cancellationToken);

    /// <summary>
    /// Forgets all the engine's state for a job, but not the job.
    /// </summary>
    Task ClearEngineStateAsync(string jobId, CancellationToken cancellationToken);

    /// <summary>
    /// The engine's value under <paramref name="key"/> for a job, or <c>null</c>.
    /// </summary>
    Task<string?> GetEngineStateAsync(string jobId, string key, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps the engine's value under <paramref name="key"/> for a job, or deletes it when it's <c>null</c>.
    /// </summary>
    Task SetEngineStateAsync(string jobId, string key, string? value, CancellationToken cancellationToken);
}
