using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The user's moves of files in the locations, with the jobs kept in step: completed ones find their files where they are
/// then, and one that shares them, such as a torrent, stops for the move and goes on after.
/// </summary>
/// <param name="jobs">The manager's jobs</param>
/// <param name="saved">The files they saved</param>
/// <param name="faulted">Hears of an engine that couldn't follow a move, or go on after it</param>
#pragma warning disable CA1001 // As the jobs' lock, it holds nothing the collector doesn't free
internal sealed class FileMoves(JobTable jobs, SavedFiles saved, Action<Exception> faulted)
#pragma warning restore CA1001
{
    // One after another, but the storage's part, which may take a while, holds up nothing else
    private readonly SemaphoreSlim _turns = new(1, 1);

    /// <inheritdoc cref="JobManager.MoveFilesAsync"/>
    public async Task<T> MoveAsync<T>(ItemMove planned, bool deleting, Func<Task<(T Result, string Path)>> move, CancellationToken cancellationToken)
    {
        await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var stopped = new List<ManagedJob>();
            try
            {
                var affected = await jobs.WhileRunningAsync(() => StopUsersAsync(planned, deleting, stopped), jobs.Shutdown).ConfigureAwait(false);
                var (result, path) = await move().ConfigureAwait(false);
                await jobs.UnderLockAsync(() => FollowAsync(affected, planned with { To = path }), jobs.Shutdown).ConfigureAwait(false);
                return result;
            }
            finally
            {
                // Also where it never came to the move, as one of them couldn't stop
                await jobs.UnderLockAsync(() => ResumeAsync(stopped), jobs.Shutdown).ConfigureAwait(false);
            }
        }
        finally
        {
            _turns.Release();
        }
    }

    // The jobs whose files move, with those files, once none that isn't completed uses them, and those that share them stopped
    private async Task<List<(ManagedJob Job, IReadOnlyList<string> Files)>> StopUsersAsync(ItemMove planned, bool deleting, List<ManagedJob> stopped)
    {
        var affected = new List<(ManagedJob Job, IReadOnlyList<string> Files)>();
        var sharing = new List<ManagedJob>();
        var inUse = new List<JobInfo>();
        foreach (var job in jobs.All)
        {
            var files = planned.PathOf(job.Info.Destination) != null ? await FilesOfAsync(job).ConfigureAwait(false) : [];
            var saves = planned.PathOf(job.Info.Destination) is { } folder && planned.Moves(folder);
            // What a job copies or uploads, or a folder that's in
            var reads = planned.PathOf(job.Info.Reference) is { } source && (planned.Moves(source) || source.Length == 0 || planned.From.StartsWith(source + "/", StringComparison.Ordinal));
            var has = files.Any(planned.Moves);
            if (!job.Info.IsCompleted() && (saves || reads || has))
            {
                inUse.Add(job.Info);
            }
            else if (saves || has)
            {
                affected.Add((job, files));
                // Also one just starting to again, as after another move, which only its engine knows yet
                if (has && (job.Info.State == JobState.Seeding || job.EngineJob is { } live && live.Snapshot.State.IsRunning()))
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
        foreach (var job in sharing.Where(job => job.EngineJob != null))
        {
            stopped.Add(job);
            await job.EngineJob!.PauseAsync(jobs.Shutdown).ConfigureAwait(false);
        }
        return affected;
    }

    // What a job saved, and what only its engine knows of
    private async Task<IReadOnlyList<string>> FilesOfAsync(ManagedJob job)
    {
        var files = (await saved.OfAsync(job.Info.Id, jobs.Shutdown).ConfigureAwait(false)).Select(file => file.StoragePath).OfType<string>().ToList();
        if (job is { Engine: { } engine, EngineJobId: { } engineJobId })
        {
            files.AddRange(await engine.FilesOfAsync(job.Request, engineJobId, jobs.Shutdown).ConfigureAwait(false));
        }
        return files;
    }

    private async Task FollowAsync(List<(ManagedJob Job, IReadOnlyList<string> Files)> affected, ItemMove moved)
    {
        foreach (var (job, files) in affected.Where(each => jobs.All.Contains(each.Job)))
        {
            try
            {
                await saved.FollowAsync(job.Info.Id, moved, jobs.Shutdown).ConfigureAwait(false);
                if (job is { Engine: { } engine, EngineJobId: { } engineJobId })
                {
                    await engine.FilesMovedAsync(job.Request, engineJobId, moved, jobs.Shutdown).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (!jobs.Shutdown.IsCancellationRequested)
            {
                // It's moved already: one job that couldn't follow mustn't keep the others from it
                faulted(ex);
            }
            await jobs.ChangeDataAsync(job, Moved(job.Info, files, moved)).ConfigureAwait(false);
        }
    }

    private async Task ResumeAsync(List<ManagedJob> stopped)
    {
        foreach (var job in stopped.Where(job => jobs.All.Contains(job) && job.EngineJob != null))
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
}
