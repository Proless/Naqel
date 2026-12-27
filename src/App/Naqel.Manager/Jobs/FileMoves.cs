using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The user's moves of files in the locations, with the jobs kept in step: completed ones find their files where they are
/// then, and one that shares them, such as a torrent, stops for the move and goes on after.
/// </summary>
/// <param name="jobs">The manager's jobs</param>
/// <param name="saved">The files they saved</param>
/// <param name="released">Called when a queued job may start again</param>
/// <param name="faulted">Hears of a job whose files couldn't be followed, and of an engine that couldn't go on after a move</param>
#pragma warning disable CA1001 // As the jobs' lock, it holds nothing the collector doesn't free
internal sealed class FileMoves(JobTable jobs, SavedFiles saved, Action released, Action<Exception> faulted)
#pragma warning restore CA1001
{
    // How long a job's move waits for one that was completed before to be so again, as a torrent is a moment after a restart
    private static readonly TimeSpan s_longestCompleting = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan s_betweenLooks = TimeSpan.FromSeconds(1);

    // One after another, but the storage's part, which may take a while, holds up nothing else
    private readonly SemaphoreSlim _turns = new(1, 1);

    /// <inheritdoc cref="JobManager.MoveFilesAsync"/>
    public async Task<T> MoveAsync<T>(ItemMove planned, bool deleting, Func<Task<(T Result, string Path)>> move, CancellationToken cancellationToken)
    {
        await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var held = new List<ManagedJob>();
            try
            {
                var affected = await jobs.WhileRunningAsync(() => HoldUsersAsync(planned, deleting, held), jobs.Shutdown).ConfigureAwait(false);
                var (result, path) = await move().ConfigureAwait(false);
                await jobs.UnderLockAsync(() => FollowAsync(affected, planned with { To = path }), jobs.Shutdown).ConfigureAwait(false);
                return result;
            }
            finally
            {
                // Also where it never came to the move, as one of them couldn't stop
                await jobs.UnderLockAsync(() => ReleaseAsync(held), jobs.Shutdown).ConfigureAwait(false);
            }
        }
        finally
        {
            _turns.Release();
        }
    }

    /// <summary>
    /// Has the jobs that share what a job moves stop until it's done (<see cref="Hold.DisposeAsync"/>). The job itself, which
    /// isn't completed, keeps everyone else from the files meanwhile.
    /// </summary>
    /// <param name="jobId">The job that moves them</param>
    /// <param name="planned">What it moves, and where to</param>
    /// <param name="cancellationToken">Stops waiting for the jobs; once they stop, it isn't stopped</param>
    /// <exception cref="FilesInUseException">Another job that isn't completed reads or saves it; none was stopped</exception>
    public async Task<Hold> HoldAsync(string jobId, ItemMove planned, CancellationToken cancellationToken)
    {
        for (var waited = TimeSpan.Zero; ; waited += s_betweenLooks)
        {
            await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);
            var held = new List<ManagedJob>();
            try
            {
                var affected = await jobs.WhileRunningAsync(() => HoldUsersAsync(planned, deleting: false, held, jobId), cancellationToken).ConfigureAwait(false);
                return new Hold(this, planned, affected, held);
            }
            catch (FilesInUseException ex) when (ex.Jobs.All(job => job.Completed != null) && waited < s_longestCompleting)
            {
                // A completed one that's about to share again
            }
            catch (Exception)
            {
                Release(held);
                throw;
            }
            finally
            {
                _turns.Release();
            }
            await Task.Delay(s_betweenLooks, cancellationToken).ConfigureAwait(false);
        }
    }

    // Lets go of jobs once their turn comes. The job that moved doesn't wait for that: whoever stops it may have the turn
    private void Release(List<ManagedJob> held)
    {
        if (held.Count > 0)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await jobs.UnderLockAsync(() => ReleaseAsync(held), jobs.Shutdown).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (jobs.Shutdown.IsCancellationRequested)
                {
                    // They go on after the next start
                }
            }, CancellationToken.None);
        }
    }

    // The jobs whose files move, with those files, once none that isn't completed uses them, and those that share them held
    private async Task<List<Affected>> HoldUsersAsync(ItemMove planned, bool deleting, List<ManagedJob> held, string? except = null)
    {
        var affected = new List<Affected>();
        var sharing = new List<ManagedJob>();
        var inUse = new List<JobInfo>();
        foreach (var job in jobs.All.Where(job => job.Info.Id != except))
        {
            var files = planned.PathOf(job.Info.Destination) != null || JobData.LocationsMovedTo(job.Info.Data).Contains(planned.Location)
                ? await FilesOfAsync(job, planned.Location).ConfigureAwait(false) : [];
            var saves = planned.PathOf(job.Info.Destination) is { } folder && planned.Moves(folder);
            // What a job copies or uploads, or a folder that's in
            var reads = planned.PathOf(job.Info.Reference) is { } source && (planned.Moves(source) || source.Length == 0 || planned.From.StartsWith(source + "/", StringComparison.Ordinal));
            var has = files.Any(planned.Moves);
            // One that waits to share again, after a restart, has done all it writes
            var completed = job.Info.IsCompleted() || job.Info is { Completed: not null, State: JobState.Queued };
            if (!completed && (saves || reads || has))
            {
                inUse.Add(job.Info);
            }
            else if (saves || has)
            {
                affected.Add(new Affected(job, files));
                // Also one just starting to again, as after another move, which only its engine knows yet
                if (has && (job.Info.State is JobState.Seeding or JobState.Queued || job.EngineJob is { } live && live.Snapshot.State.IsRunning()))
                {
                    sharing.Add(job);
                }
            }
        }
        if (inUse.Count > 0)
        {
            throw new FilesInUseException($"{planned.From} is used by {inUse.Count} job(s) that aren't completed", inUse);
        }
        if (deleting && sharing.Count > 0)
        {
            throw new FilesInUseException($"{planned.From} is shared by {sharing.Count} job(s)", [.. sharing.Select(job => job.Info)]) { Sharing = true };
        }
        // Noted before anything moves, so that it's known whatever happens then
        foreach (var (job, _) in affected.Where(each => planned.ToLocation is { } to && !JobData.LocationsMovedTo(each.Job.Info.Data).Contains(to)))
        {
            var places = string.Join(',', JobData.LocationsMovedTo(job.Info.Data).Append(planned.ToLocation));
            await jobs.ChangeDataAsync(job, job.Info with { Data = JobData.With(job.Info.Data, [new(JobData.MovedTo, places)]) }).ConfigureAwait(false);
        }
        foreach (var job in sharing)
        {
            job.Holds++;
            held.Add(job);
            if (job.EngineJob != null && job.Info.State != JobState.Queued)
            {
                await job.EngineJob.PauseAsync(jobs.Shutdown).ConfigureAwait(false);
            }
        }
        return affected;
    }

    // What a job saved in a location, and what only its engine knows of
    private async Task<IReadOnlyList<string>> FilesOfAsync(ManagedJob job, string location)
    {
        var files = (await saved.OfAsync(job.Info.Id, jobs.Shutdown).ConfigureAwait(false)).Where(file => SavedFiles.LocationOf(file, job.Info) == location).Select(file => file.StoragePath).OfType<string>().ToList();
        if (job is { Engine: { } engine, EngineJobId: { } engineJobId } && job.Info.Destination is { IsAbsoluteUri: true, Scheme: StorageLocations.Scheme } destination && destination.Host == location)
        {
            files.AddRange(await engine.FilesOfAsync(job.Request, engineJobId, jobs.Shutdown).ConfigureAwait(false));
        }
        return files;
    }

    private async Task FollowAsync(List<Affected> affected, ItemMove moved)
    {
        foreach (var (job, files) in affected.Where(each => jobs.All.Contains(each.Job)))
        {
            await FollowAsync(job, moved).ConfigureAwait(false);
            await jobs.ChangeDataAsync(job, Moved(job.Info, files, moved)).ConfigureAwait(false);
        }
    }

    // It's moved already: one job that couldn't follow mustn't keep the others from it
    private async Task<IReadOnlyDictionary<string, string>> FollowAsync(ManagedJob job, ItemMove moved)
    {
        try
        {
            return await saved.FollowAsync(job.Info, moved, jobs.Shutdown).ConfigureAwait(false);
        }
        catch (Exception ex) when (!jobs.Shutdown.IsCancellationRequested)
        {
            faulted(ex);
            return new Dictionary<string, string>();
        }
    }

    private async Task ReleaseAsync(List<ManagedJob> held)
    {
        foreach (var job in held)
        {
            job.Holds--;
        }
        foreach (var job in held.Where(job => job.Holds == 0 && jobs.All.Contains(job)))
        {
            if (job.Info.State == JobState.Queued)
            {
                released();
            }
            // Unless the user paused it meanwhile
            else if (job.EngineJob != null && job.Info.State is JobState.Seeding or JobState.Completed)
            {
                try
                {
                    await job.EngineJob!.ResumeAsync(jobs.Shutdown).ConfigureAwait(false);
                }
                catch (Exception ex) when (!jobs.Shutdown.IsCancellationRequested)
                {
                    // The others go on
                    faulted(ex);
                }
            }
        }
    }

    // A job as it says where it saved after a move of some of its files
    private static JobInfo Moved(JobInfo job, IReadOnlyList<string> files, ItemMove move) => job with
    {
        Destination = move.Of(job.Destination),
        Progress = job.Progress with
        {
            Files = [.. job.Progress.Files.Select(file => files.Where(move.Moves).Select(path => move.Shown(file.Location, path)).FirstOrDefault(shown => shown != file.Location) is { } shown
                ? file with { Location = shown }
                : file)]
        }
    };

    /// <summary>A job with files in what moves, or that saved there, and those files by their paths in the location.</summary>
    internal sealed record Affected(ManagedJob Job, IReadOnlyList<string> Files);

    /// <summary>
    /// The jobs that share what a job moves, stopped until it's done, and those that saved it, which follow each file.
    /// </summary>
    public sealed class Hold : IAsyncDisposable
    {
        private readonly FileMoves _moves;
        private readonly ItemMove _planned;
        private readonly List<ManagedJob> _held;
        private readonly Dictionary<string, List<ManagedJob>> _byFile = new(StringComparer.Ordinal);
        private readonly List<ManagedJob> _affected;
        // What the jobs have to say of themselves once it's done: where their files are, by where they were
        private readonly Dictionary<ManagedJob, Dictionary<string, string>> _shown = [];
        private ItemMove? _whole;

        internal Hold(FileMoves moves, ItemMove planned, List<Affected> affected, List<ManagedJob> held)
        {
            (_moves, _planned, _held, _affected) = (moves, planned, held, [.. affected.Select(each => each.Job)]);
            foreach (var (job, files) in affected)
            {
                foreach (var file in files.Where(planned.Moves))
                {
                    if (!_byFile.TryGetValue(file, out var having))
                    {
                        _byFile[file] = having = [];
                    }
                    having.Add(job);
                }
            }
        }

        /// <summary>
        /// Has the jobs that saved a file find it where its copy is from now on, whatever becomes of the original. It can be
        /// told again, as after a restart.
        /// </summary>
        public async Task FollowAsync(string from, string to)
        {
            foreach (var job in _byFile.GetValueOrDefault(from) ?? [])
            {
                await FollowAsync(job, _planned with { From = from, To = to }).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Has the jobs that saved into the folder, or a file in it, find it where all of it is now.
        /// </summary>
        public async Task FollowAllAsync(string to)
        {
            _whole = _planned with { To = to };
            foreach (var job in _affected)
            {
                await FollowAsync(job, _whole).ConfigureAwait(false);
            }
        }

        // Without the manager's lock, as whoever stops the job that moves has it, and waits for the job
        private async Task FollowAsync(ManagedJob job, ItemMove move)
        {
            if (_moves.IsThere(job))
            {
                var shown = await _moves.FollowAsync(job, move).ConfigureAwait(false);
                if (!_shown.TryGetValue(job, out var all))
                {
                    _shown[job] = all = new Dictionary<string, string>(StringComparer.Ordinal);
                }
                foreach (var (was, now) in shown)
                {
                    all[was] = now;
                }
            }
        }

        /// <summary>Has the jobs say where their files are, and those that were stopped go on.</summary>
        public ValueTask DisposeAsync()
        {
            _moves.Finish(_held, _shown, _whole);
            return ValueTask.CompletedTask;
        }
    }

    private bool IsThere(ManagedJob job) => jobs.Find(job.Info.Id) != null;

    private void Finish(List<ManagedJob> held, Dictionary<ManagedJob, Dictionary<string, string>> shown, ItemMove? whole)
    {
        if (held.Count == 0 && shown.Count == 0)
        {
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await jobs.UnderLockAsync(async () =>
                {
                    foreach (var (job, now) in shown.Where(each => jobs.All.Contains(each.Key)))
                    {
                        var info = job.Info with { Destination = whole?.Of(job.Info.Destination) ?? job.Info.Destination };
                        var files = info.Progress.Files.Select(file => file.Location is { } was && now.TryGetValue(was, out var at) ? file with { Location = at } : file);
                        await jobs.ChangeDataAsync(job, info with { Progress = info.Progress with { Files = [.. files] } }).ConfigureAwait(false);
                    }
                    await ReleaseAsync(held).ConfigureAwait(false);
                }, jobs.Shutdown).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (jobs.Shutdown.IsCancellationRequested)
            {
                // They go on after the next start
            }
        }, CancellationToken.None);
    }
}
