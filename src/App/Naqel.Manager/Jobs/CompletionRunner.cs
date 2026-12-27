using System.Collections.Concurrent;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Finishes the jobs whose content is complete: runs the completion steps, each once for a job, and completes it after the
/// last. The steps run outside the jobs' lock, so other jobs go on meanwhile; what they did is kept under it.
/// </summary>
/// <param name="jobs">The manager's jobs</param>
/// <param name="steps">The steps, in order</param>
/// <param name="schedule">Starts what may start once a job completed, under the lock</param>
/// <param name="faulted">Hears why what became of a job couldn't be kept</param>
internal sealed class CompletionRunner(JobTable jobs, IEnumerable<ICompletionStep> steps, Func<Task> schedule, Action<Exception> faulted)
{
    private const string StepDataPrefix = "naqel.step.";

    private readonly ConcurrentDictionary<Task, bool> _running = new();
    private readonly Lock _changes = new();
    private volatile ICompletionStep[] _steps = [.. steps];

    /// <summary>Adds a step after the others; jobs that finish from now on run it.</summary>
    public void Add(ICompletionStep step)
    {
        lock (_changes)
        {
            _steps = [.. _steps, step];
        }
    }

    /// <summary>Removes a step; jobs finishing meanwhile finish the step if they began it.</summary>
    public void Remove(ICompletionStep step)
    {
        lock (_changes)
        {
            _steps = [.. _steps.Where(known => known != step)];
        }
    }

    /// <summary>Has a job whose content is complete finish; only under the lock.</summary>
    public async Task BeginAsync(ManagedJob job)
    {
        await jobs.ChangeAsync(job, job.Info with { State = JobState.Finishing, Error = null }, JobEventKind.StateChanged).ConfigureAwait(false);
        Start(job);
    }

    /// <summary>Starts the steps of a job that's finishing already, as after a restart; only under the lock.</summary>
    public void Start(ManagedJob job)
    {
        var finishing = CancellationTokenSource.CreateLinkedTokenSource(jobs.Shutdown);
        job.Finishing = finishing;
        var run = Task.Run(() => RunAsync(job, finishing), CancellationToken.None);
        _running[run] = true;
        _ = run.ContinueWith(done => _running.TryRemove(done, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Waits until no steps run, once the manager shut down.</summary>
    public Task StoppedAsync() => Task.WhenAll(_running.Keys);

    private async Task RunAsync(ManagedJob job, CancellationTokenSource finishing)
    {
        try
        {
            foreach (var step in _steps)
            {
                if (!await RunStepAsync(job, step, finishing.Token).ConfigureAwait(false))
                {
                    return;
                }
            }

            await jobs.UnderLockAsync(async () =>
            {
                var state = job.EngineState == JobState.Seeding ? JobState.Seeding : JobState.Completed;
                // A job that completed before, such as a seeding one after a restart, doesn't complete again
                var kind = job.Info.Completed == null ? JobEventKind.Completed : JobEventKind.StateChanged;
                await jobs.ChangeAsync(job, job.Info with { State = state, Completed = job.Info.Completed ?? jobs.Now }, kind).ConfigureAwait(false);
                await schedule().ConfigureAwait(false);
            }, finishing.Token).ConfigureAwait(false);
        }
        // Shutting down cancels finishing a moment after the saves see it, as CancelAsync tells linked sources later
        catch (OperationCanceledException) when (finishing.IsCancellationRequested || jobs.Shutdown.IsCancellationRequested)
        {
            // Removed, or shutting down: a step that didn't finish runs again on the next start
        }
#pragma warning disable CA1031 // Whatever it is, nothing else hears of it
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // Such as a store that couldn't save: it goes on finishing with the next start
            faulted(ex);
        }
        finally
        {
            if (job.Finishing == finishing)
            {
                job.Finishing = null;
            }
            finishing.Dispose();
        }
    }

    // Runs one step, unless the job ran it before; false when it failed, and the job with it
    private async Task<bool> RunStepAsync(ManagedJob job, ICompletionStep step, CancellationToken cancellationToken)
    {
        var before = await jobs.UnderLockAsync(() => Task.FromResult(job.Info), cancellationToken).ConfigureAwait(false);
        if (before.Data.ContainsKey(StepDataPrefix + step.Name))
        {
            return true;
        }

        var context = new CompletionContext(before);
        Exception? failure = null;
        try
        {
            await step.RunAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        return await jobs.UnderLockAsync(async () =>
        {
            var changes = context.TakeChanges().ToList();
            if (failure == null)
            {
                changes.Add(new(StepDataPrefix + step.Name, "done"));
            }
            job.Info = job.Info with { Data = JobData.With(job.Info.Data, changes) };
            if (failure != null)
            {
                // Its content is complete, so there's nothing to wait for in the queue
                await jobs.ChangeAsync(job, job.Info with { State = JobState.Failed, Error = JobError.From(failure) }, JobEventKind.Failed).ConfigureAwait(false);
                return false;
            }
            await jobs.SaveAsync(job).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }
}
