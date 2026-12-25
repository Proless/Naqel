using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The manager's jobs, and the lock that guards them. Every part of the manager looks at them and changes them only under it
/// (<see cref="UnderLockAsync(Func{Task}, CancellationToken)"/>); anyone else gets them as they were when it was last let go
/// (<see cref="Published"/>).
/// </summary>
/// <param name="store">Where the jobs are kept</param>
/// <param name="time">The clock</param>
/// <param name="shutdown">Cancelled as the manager stops, which is all that stops keeping a change once it's begun</param>
// The lock isn't disposed of: a command that comes after the manager stopped is refused under it, and it holds nothing the
// collector doesn't free
#pragma warning disable CA1001
internal sealed class JobTable(IJobStore store, TimeProvider time, CancellationToken shutdown)
#pragma warning restore CA1001
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile JobInfo[] _published = [];

    /// <summary>The jobs, in the order they were added; only under the lock.</summary>
    public List<ManagedJob> All { get; } = [];

    /// <summary>The jobs as they were when the lock was last let go, from any thread.</summary>
    public IReadOnlyList<JobInfo> Published => _published;

    /// <summary>Cancelled as the manager stops.</summary>
    public CancellationToken Shutdown => shutdown;

    /// <summary>What time it is.</summary>
    public DateTimeOffset Now => time.GetUtcNow();

    /// <summary>What happened to a job, as it happens, under the lock.</summary>
    public event Action<JobEvent>? Emitted;

    /// <summary>The job with <paramref name="jobId"/> as it was when the lock was last let go, or <c>null</c>.</summary>
    public JobInfo? Find(string jobId) => Array.Find(_published, job => job.Id == jobId);

    /// <summary>
    /// Does something with the jobs while nobody else does. It mustn't ask for the lock again, nor wait for anything that
    /// does.
    /// </summary>
    /// <param name="action">What to do</param>
    /// <param name="cancellationToken">Stops waiting for the lock, but not what's done under it</param>
    public async Task<T> UnderLockAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            _published = [.. All.Select(job => job.Info)];
            _lock.Release();
        }
    }

    /// <inheritdoc cref="UnderLockAsync{T}(Func{Task{T}}, CancellationToken)"/>
    public Task UnderLockAsync(Func<Task> action, CancellationToken cancellationToken) => UnderLockAsync(async () =>
    {
        await action().ConfigureAwait(false);
        return true;
    }, cancellationToken);

    /// <summary>Changes a job, keeps it, and emits the event; only under the lock.</summary>
    public async Task ChangeAsync(ManagedJob job, JobInfo changed, JobEventKind kind)
    {
        var previous = job.Info.State;
        job.Info = changed;
        await SaveAsync(job).ConfigureAwait(false);
        Emit(kind, job, previous);
    }

    /// <summary>Changes a job where its state stays as it is, keeps it, and emits the event; only under the lock.</summary>
    public async Task ChangeDataAsync(ManagedJob job, JobInfo changed)
    {
        job.Info = changed;
        await SaveAsync(job).ConfigureAwait(false);
        Emit(JobEventKind.DataChanged, job);
    }

    /// <summary>Keeps a job as it is now; only under the lock.</summary>
    public Task SaveAsync(ManagedJob job) => store.SaveAsync(job.Stored, shutdown);

    /// <summary>Emits what happened to a job; only under the lock, so the events are in order.</summary>
    public void Emit(JobEventKind kind, ManagedJob job, JobState? previous = null) =>
        Emitted?.Invoke(new JobEvent(kind, job.Info, Now) { PreviousState = previous });
}
