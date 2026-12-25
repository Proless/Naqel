using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Which queued jobs start, and when: in the order they were added, while fewer than allowed transfer, at all and from one
/// host; those that wait for a time, or for another from their host to end, are passed over until then. Everything but the
/// maximums is only under the jobs' lock.
/// </summary>
/// <param name="jobs">The manager's jobs</param>
/// <param name="resolvers">Say where a job's content comes from</param>
/// <param name="time">The clock</param>
/// <param name="waited">Called when the first of the jobs that wait may be tried again</param>
internal sealed class JobSchedule(JobTable jobs, ResolverCatalog resolvers, TimeProvider time, Action waited) : IAsyncDisposable
{
    private readonly ITimer _waits = time.CreateTimer(_ => waited(), state: null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    private int _maxActive;
    private int _maxActivePerHost;

    /// <summary>How many jobs may transfer at once.</summary>
    public int MaxActive
    {
        get => Volatile.Read(ref _maxActive);
        set => Volatile.Write(ref _maxActive, value);
    }

    /// <summary>How many jobs may transfer at once from one host, 0 for no limit.</summary>
    public int MaxActivePerHost
    {
        get => Volatile.Read(ref _maxActivePerHost);
        set => Volatile.Write(ref _maxActivePerHost, value);
    }

    /// <summary>Starts the queued jobs that may start now.</summary>
    public async Task StartQueuedAsync()
    {
        var now = jobs.Now;
        var active = jobs.All.Count(job => job.Info.State.IsActive());
        Dictionary<string, int>? activeByHost = null;
        // Once for all, as thousands can wait for the same host
        IReadOnlyList<JobResolver>? known = null;
        foreach (var job in jobs.All.Where(job => job.Info.State == JobState.Queued && !(job.Info.WaitsUntil > now)).ToList())
        {
            if (active >= MaxActive || jobs.Shutdown.IsCancellationRequested)
            {
                break;
            }
            known ??= resolvers.All;
            activeByHost ??= jobs.All.Where(running => running.Info.State.IsActive()).Select(running => HostOf(running, known)?.Name).OfType<string>()
                .CountBy(name => name, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
            var host = HostOf(job, known);
            if (host != null && (host.MaxActiveJobs ?? MaxActivePerHost) is > 0 and var most && activeByHost.GetValueOrDefault(host.Name) >= most)
            {
                continue;
            }
            await StartAsync(job).ConfigureAwait(false);
            if (job.Info.State.IsActive())
            {
                active++;
                if (host != null)
                {
                    activeByHost[host.Name] = activeByHost.GetValueOrDefault(host.Name) + 1;
                }
            }
        }
        if (!jobs.Shutdown.IsCancellationRequested)
        {
            var next = jobs.All.Where(job => job.Info.State == JobState.Queued && job.Info.WaitsUntil > now).Min(job => job.Info.WaitsUntil);
            // Rounded up, as a timer that goes off a moment early would find the job still waiting
            _waits.Change(next is { } until ? until - now + TimeSpan.FromMilliseconds(1) : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Takes in that a job failed: one asked to come back later waits in the queue, unless it has only been waiting for too
    /// long; any other failed.
    /// </summary>
    public Task FailAsync(ManagedJob job, JobError error)
    {
        if (error.RetryDelay is { } delay && delay >= JobManager.ShortestWait && delay <= JobManager.LongestWait)
        {
            var now = jobs.Now;
            if (job.WaitingSince == null || job.Info.Progress.Transferred > job.TransferredWhenWaiting)
            {
                job.WaitingSince = now;
                job.TransferredWhenWaiting = job.Info.Progress.Transferred;
            }
            if (now + delay - job.WaitingSince <= JobManager.LongestWait)
            {
                return jobs.ChangeAsync(job, job.Info with { State = JobState.Queued, Error = error, WaitsUntil = now + delay }, JobEventKind.StateChanged);
            }
        }
        return jobs.ChangeAsync(job, job.Info with { State = JobState.Failed, Error = error }, JobEventKind.Failed);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _waits.DisposeAsync();

    private async Task StartAsync(ManagedJob job)
    {
        try
        {
            job.StartedAfter = ManagerMessage.Last;
            if (job.Engine == null)
            {
                throw new InvalidOperationException($"The engine {job.Info.Engine} isn't available");
            }
            if (job.EngineJob == null)
            {
                job.EngineJob = await job.Engine.AddAsync(job.Request, jobs.Shutdown).ConfigureAwait(false);
                job.EngineJobId = job.EngineJob.Id;
            }
            else
            {
                await job.EngineJob.ResumeAsync(jobs.Shutdown).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (!jobs.Shutdown.IsCancellationRequested)
        {
            await FailAsync(job, JobError.From(ex)).ConfigureAwait(false);
            return;
        }

        // The engine's reports take it from here; until the first arrives, the job is preparing
        job.Info = job.Info with { Progress = job.EngineJob.Snapshot };
        await jobs.ChangeAsync(job, job.Info with { State = JobState.Preparing, WaitsUntil = null, Error = null }, JobEventKind.Started).ConfigureAwait(false);
    }

    // Where a job's content comes from, as its resolver says, or else the host in its link; none for this side's own files
    // and a link without one, such as a magnet link
    private static JobHost? HostOf(ManagedJob job, IReadOnlyList<JobResolver> known)
    {
        var reference = job.Info.Reference;
        try
        {
            if (job.Engine != null && known.FirstOrDefault(resolver => resolver.Name == job.Info.Resolver)?.HostOf(reference) is { Name.Length: > 0 } host)
            {
                return host;
            }
        }
#pragma warning disable CA1031 // A plugin that can't say mustn't stop the queue
        catch (Exception)
#pragma warning restore CA1031
        {
            // The link's own, then
        }
        if (!reference.IsAbsoluteUri || reference.IsFile || reference.Scheme == StorageLocations.Scheme || reference.IdnHost is not { Length: > 0 } name)
        {
            return null;
        }
        return new JobHost(name.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? name[4..] : name);
    }
}
