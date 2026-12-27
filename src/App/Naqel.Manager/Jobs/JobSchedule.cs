using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Which queued jobs start, and when: in the order they were added, while fewer than allowed transfer, at all and from one
/// host; those that wait for a time, or for another from their host to end, are passed over until then. Everything but the
/// maximums is only under the jobs' lock.
/// </summary>
/// <param name="jobs">The manager's jobs</param>
/// <param name="resolvers">Say where a job's content comes from</param>
/// <param name="locations">Say whether what a job reads from and saves to is there</param>
/// <param name="files">Say whether another job writes the file one is to replace</param>
/// <param name="workFolders">Say whether the folder jobs work in is there, and has room</param>
/// <param name="disks">Say whether the disk a job saves to has room for it</param>
/// <param name="routes">Say whether a job needs that</param>
/// <param name="time">The clock</param>
/// <param name="waited">Called when the first of the jobs that wait may be tried again</param>
internal sealed class JobSchedule(JobTable jobs, ResolverCatalog resolvers, StorageLocations locations, WrittenFiles files, WorkFolders workFolders, DiskRoom disks, StorageRoutes routes, TimeProvider time, Action waited) : IAsyncDisposable
{
    /// <summary>How often a location whose storage is missing is looked at again, while jobs wait for it.</summary>
    internal static readonly TimeSpan LooksAgain = TimeSpan.FromSeconds(30);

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
        var looks = new DiskRoom.Looks();
        if (active < MaxActive || jobs.All.Exists(IsHeld))
        {
            await HoldAsync(now, looks).ConfigureAwait(false);
        }
        Dictionary<string, int>? activeByHost = null;
        // Once for all, as thousands can wait for the same host
        IReadOnlyList<JobResolver>? known = null;
        foreach (var job in jobs.All.Where(job => IsDue(job, now) && !IsHeld(job)).ToList())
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
            // Beside those just started
            if (await disks.LackingAsync(job, looks: looks).ConfigureAwait(false) is { } lacking)
            {
                await FailAsync(job, lacking).ConfigureAwait(false);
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
            if (jobs.All.Exists(IsHeld) && !(next < now + LooksAgain))
            {
                next = now + LooksAgain;
            }
            // Rounded up, as a timer that goes off a moment early would find the job still waiting
            _waits.Change(next is { } until ? until - now + TimeSpan.FromMilliseconds(1) : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private static bool IsDue(ManagedJob job, DateTimeOffset now) => job.Info.State == JobState.Queued && job.Holds == 0 && !(job.Info.WaitsUntil > now);

    // A queued job has an error only while it waits: for a time, or, without one, for a location's storage, for a file or for
    // room in the work folder or on the disk
    private static bool IsHeld(ManagedJob job) => job.Info is { State: JobState.Queued, Error: not null, WaitsUntil: null };

    // Has the queued jobs whose storage is missing, or whose file another job writes, wait for it, and those that have it
    // again wait for their turn
    private async Task HoldAsync(DateTimeOffset now, DiskRoom.Looks looks)
    {
        var asked = new Dictionary<string, JobError?>(StringComparer.Ordinal);
        // The first of those that wait for a file has it next, and may be on its way to it already
        var given = jobs.All.Where(job => job.Info.State.IsActive()).Select(job => files.WaitOf(job.Info.Id)?.Key).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var changed = new List<(ManagedJob Job, JobError? Missing)>();
        foreach (var job in jobs.All.Where(job => IsDue(job, now)))
        {
            var missing = await MissingAsync(job, asked, fresh: false).ConfigureAwait(false);
            if (missing == null && files.WaitOf(job.Info.Id) is { } wait && (files.IsWritten(wait.Key) || !given.Add(wait.Key)))
            {
                missing = FileInUse.ErrorFor(wait.Name);
            }
            missing ??= workFolders.WaitOf(job.Info.Id);
            // One that can never have the room fails once it's its turn
            if (missing == null && await disks.LackingAsync(job, looks: looks).ConfigureAwait(false) is { IsTransient: true } lacking)
            {
                missing = lacking;
            }
            // By its words, as an error is equal only to itself
            if (missing == null ? IsHeld(job) : missing.Message != job.Info.Error?.Message || !IsHeld(job))
            {
                changed.Add((job, missing));
            }
        }
        if (changed.Count > 0)
        {
            await jobs.TogetherAsync(async () =>
            {
                foreach (var (job, missing) in changed)
                {
                    await jobs.ChangeAsync(job, job.Info with { Error = missing, WaitsUntil = null }, JobEventKind.StateChanged).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }
    }

    // Each location asked once for all of the jobs, as thousands can use the same
    private async Task<JobError?> MissingAsync(ManagedJob job, Dictionary<string, JobError?> asked, bool fresh)
    {
        foreach (var reference in new[] { job.Info.Destination, job.Info.Reference })
        {
            if (!locations.CanResolve(reference))
            {
                continue;
            }
            if (!asked.TryGetValue(reference.Host, out var missing))
            {
                asked[reference.Host] = missing = await locations.MissingAsync(reference, fresh, jobs.Shutdown).ConfigureAwait(false);
            }
            // What it's from isn't needed anymore once all of it is in its work folder
            if (missing != null && (reference == job.Info.Destination || !await HasCollectedAsync(job).ConfigureAwait(false)))
            {
                return missing;
            }
        }
        if (job.Engine is not { } engine || routes.Find(engine.Needs, job.Info.Destination) is not (StorageRoute.WorkFolder or StorageRoute.InOrder))
        {
            return null;
        }
        if (engine.Needs == StorageNeeds.LocalFolder && routes.FolderOf(job.Info.Destination) is { } folder)
        {
            await workFolders.WorkWithinAsync(job.Info.Id, folder, jobs.Shutdown).ConfigureAwait(false);
        }
        return await workFolders.MissingAsync(job.Info.Id, fresh, jobs.Shutdown).ConfigureAwait(false);
    }

    private async Task<bool> HasCollectedAsync(ManagedJob job) =>
        job.Engine is NaqelEngine && await workFolders.MissingAsync(job.Info.Id, fresh: false, jobs.Shutdown).ConfigureAwait(false) == null && CollectedFiles.HasAll(workFolders.Of(job.Info.Id));

    /// <summary>
    /// Takes in that a job failed: one whose location's storage, or the folder it works in, is missing waits in the queue until
    /// it's back, one that's to replace a file another job writes until that's done, and one that has no room to work, or on the disk, until
    /// it has; one asked to come back later waits there, unless it has only been waiting for too long; any other failed.
    /// </summary>
    public async Task FailAsync(ManagedJob job, JobError error)
    {
        if (await MissingAsync(job, new Dictionary<string, JobError?>(StringComparer.Ordinal), fresh: true).ConfigureAwait(false) is { } missing
            || FileInUse.Is(missing = error) || missing.Key is WorkFolderErrors.FullKey or DiskErrors.FullKey
            || error is { Kind: TransferErrorKind.InsufficientStorage, Key: null } && await disks.LackingAsync(job, full: true).ConfigureAwait(false) is { IsTransient: true } full && (missing = full) != null)
        {
            if (missing.Key == WorkFolderErrors.FullKey)
            {
                workFolders.Wait(job.Info.Id, missing);
            }
            job.WaitingSince = null;
            await jobs.ChangeAsync(job, job.Info with { State = JobState.Queued, Error = missing, WaitsUntil = null }, JobEventKind.StateChanged).ConfigureAwait(false);
            return;
        }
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
                await jobs.ChangeAsync(job, job.Info with { State = JobState.Queued, Error = error, WaitsUntil = now + delay }, JobEventKind.StateChanged).ConfigureAwait(false);
                return;
            }
        }
        await jobs.ChangeAsync(job, job.Info with { State = JobState.Failed, Error = error }, JobEventKind.Failed).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _waits.DisposeAsync();

    private async Task StartAsync(ManagedJob job)
    {
        try
        {
            job.StartedAfter = ManagerMessage.Last;
            // One that said before how much it is was looked at just now, by what it had when it stopped, which an engine may not
            // say again at once as it goes on
            job.HasRoom = job.Info.Progress.Total != null;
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
