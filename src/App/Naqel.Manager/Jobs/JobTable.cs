using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The manager's jobs, and the lock that guards them. Every part of the manager looks at them and changes them only under it
/// (<see cref="UnderLockAsync(Func{Task}, CancellationToken)"/>); anyone else gets them as they were when it was last let go,
/// or an event was last emitted (<see cref="Published"/>).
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
    private Together? _together;
    private bool _open;
    private bool _closed;

    /// <summary>The jobs, in the order they were added; only under the lock.</summary>
    public List<ManagedJob> All { get; } = [];

    /// <summary>The jobs as they were when the lock was last let go or an event was last emitted, from any thread.</summary>
    public IReadOnlyList<JobInfo> Published => _published;

    /// <summary>Cancelled as the manager stops.</summary>
    public CancellationToken Shutdown => shutdown;

    /// <summary>What time it is.</summary>
    public DateTimeOffset Now => time.GetUtcNow();

    /// <summary>What happened to a job, as it happens, under the lock; <see cref="Published"/> has it already.</summary>
    public event Action<JobEvent>? Emitted;

    /// <summary>The job with <paramref name="jobId"/> as <see cref="Published"/> has it, or <c>null</c>.</summary>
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
            Publish();
            _lock.Release();
        }
    }

    private void Publish() => _published = [.. All.Select(job => job.Info)];

    /// <inheritdoc cref="UnderLockAsync{T}(Func{Task{T}}, CancellationToken)"/>
    public Task UnderLockAsync(Func<Task> action, CancellationToken cancellationToken) => UnderLockAsync(async () =>
    {
        await action().ConfigureAwait(false);
        return true;
    }, cancellationToken);

    /// <summary>
    /// Does something as <see cref="UnderLockAsync{T}(Func{Task{T}}, CancellationToken)"/> does, once the manager has started
    /// and until it stops.
    /// </summary>
    /// <exception cref="InvalidOperationException">The manager hasn't started</exception>
    /// <exception cref="ObjectDisposedException">The manager stopped</exception>
    public Task<T> WhileRunningAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken) => UnderLockAsync(() =>
    {
        ThrowIfClosed();
        return _open ? action() : throw new InvalidOperationException("Start the manager first");
    }, cancellationToken);

    /// <inheritdoc cref="WhileRunningAsync{T}(Func{Task{T}}, CancellationToken)"/>
    public Task WhileRunningAsync(Func<Task> action, CancellationToken cancellationToken) => WhileRunningAsync(async () =>
    {
        await action().ConfigureAwait(false);
        return true;
    }, cancellationToken);

    /// <summary>
    /// Has the manager start with <paramref name="start"/>, once, after which it runs.
    /// </summary>
    /// <exception cref="InvalidOperationException">It started already</exception>
    /// <exception cref="ObjectDisposedException">It stopped</exception>
    public Task OpenAsync(Func<Task> start, CancellationToken cancellationToken) => UnderLockAsync(async () =>
    {
        ThrowIfClosed();
        if (_open)
        {
            throw new InvalidOperationException("The manager already started");
        }
        await start().ConfigureAwait(false);
        _open = true;
    }, cancellationToken);

    /// <summary>
    /// Has the manager stop taking commands, for good.
    /// </summary>
    /// <returns>Whether it still did</returns>
    public Task<bool> CloseAsync() => UnderLockAsync(() =>
    {
        var before = _closed;
        _closed = true;
        return Task.FromResult(!before);
    }, CancellationToken.None);

    private void ThrowIfClosed() => ObjectDisposedException.ThrowIf(_closed, typeof(JobManager));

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
    public Task SaveAsync(ManagedJob job)
    {
        if (_together is { } together)
        {
            together.Changed.Add(job);
            return Task.CompletedTask;
        }
        return store.SaveAsync([job.Stored], shutdown);
    }

    /// <summary>Forgets a job that <see cref="All"/> no longer has, and emits that it's gone; only under the lock.</summary>
    public async Task ForgetAsync(ManagedJob job)
    {
        if (_together is { } together)
        {
            together.Changed.Remove(job);
            together.Removed.Add(job.Info.Id);
        }
        else
        {
            await store.DeleteAsync([job.Info.Id], shutdown).ConfigureAwait(false);
        }
        Emit(JobEventKind.Removed, job);
    }

    /// <summary>Emits what happened to a job; only under the lock, so the events are in order.</summary>
    public void Emit(JobEventKind kind, ManagedJob job, JobState? previous = null)
    {
        var happened = new JobEvent(kind, job.Info, Now) { PreviousState = previous };
        if (_together is { } together)
        {
            together.Events.Add(happened);
        }
        else
        {
            // First, as whoever is told may look at the jobs at once, such as for whether another has the file of one removed
            Publish();
            Emitted?.Invoke(happened);
        }
    }

    /// <summary>
    /// Makes changes to several jobs that are kept in one step once all are made, as keeping each by itself waits for the disk
    /// each time, and only then emits what happened; only under the lock.
    /// </summary>
    public async Task TogetherAsync(Func<Task> change)
    {
        var together = _together = new Together([], [], []);
        try
        {
            await change().ConfigureAwait(false);
        }
        finally
        {
            _together = null;
            if (together.Changed.Count > 0)
            {
                await store.SaveAsync([.. together.Changed.Select(job => job.Stored)], shutdown).ConfigureAwait(false);
            }
            if (together.Removed.Count > 0)
            {
                await store.DeleteAsync(together.Removed, shutdown).ConfigureAwait(false);
            }
            Publish();
            together.Events.ForEach(happened => Emitted?.Invoke(happened));
        }
    }

    // What changes made together leave to do at their end
    private sealed record Together(HashSet<ManagedJob> Changed, List<string> Removed, List<JobEvent> Events);
}
