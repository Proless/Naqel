using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// Whether the disks that jobs save to have room for them, shared by those that save to the same one: what a job still has to
/// write must fit beside what those that run have, and what stays available. Only for jobs whose engines write there
/// themselves; those that work in a folder of their own ask <see cref="WorkFolders"/>. Only under the jobs' lock.
/// </summary>
/// <param name="jobs">The manager's jobs</param>
/// <param name="routes">Say which folder of this computer a job saves to</param>
/// <param name="workFolders">Say what's still to be written in them, on the same disk</param>
/// <param name="detailsOf">Says what a folder is on, and how much room that has</param>
internal sealed class DiskRoom(JobTable jobs, StorageRoutes routes, WorkFolders workFolders, Func<string, Task<StorageDetails>> detailsOf)
{
    // What a job needs that can't say how much, as its disk filled up
    private const long Some = 1_000_000;

    // How long a disk has to answer, as a share whose server is off may never do
    private static readonly TimeSpan s_answersWithin = TimeSpan.FromSeconds(3);

    // The file systems where a file only takes what's written in it, whatever length it was given. On any other all of it is
    // taken once it's made, so what a job has left there says nothing
    private static readonly HashSet<string> s_sparse = new(StringComparer.Ordinal) { "ext2", "ext3", "ext4", "xfs", "btrfs", "zfs", "f2fs", "bcachefs", "tmpfs", "overlay", "nfs", "nfs4" };

    /// <summary>What disks said in one look at the queue, by the folder.</summary>
    public sealed class Looks : Dictionary<string, StorageDetails?>
    {
        public Looks() : base(StringComparer.Ordinal)
        {
        }
    }

    /// <summary>
    /// What a job lacks on the disk it saves to: it waits with that until there's room, or can never have it
    /// (<see cref="JobError.IsTransient"/>); <c>null</c> where it has room, or nobody can say.
    /// </summary>
    /// <param name="job">The job</param>
    /// <param name="begun">Whether its engine may have made its files since it was last asked</param>
    /// <param name="full">Whether it found the disk full</param>
    /// <param name="looks">What was seen already</param>
    public async Task<JobError?> LackingAsync(ManagedJob job, bool begun = false, bool full = false, Looks? looks = null)
    {
        full |= job.Info.Error?.Key == DiskErrors.FullKey;
        // One that can't say yet how much it is, or has all of it
        if (!full && !(job.Info.Progress.Total > job.Info.Progress.Transferred) || FolderOf(job) is not { } folder)
        {
            return null;
        }
        looks ??= [];
        if (await StaysOnDiskAsync(job, folder, looks).ConfigureAwait(false))
        {
            return null;
        }
        if (await LookAsync(folder, looks).ConfigureAwait(false) is not { Available: { } available, Total: > 0 and { } total } disk)
        {
            return null;
        }
        var left = LeftOf(job, disk, begun);
        left = left == 0 && full ? Some : left;
        var stays = Math.Min(WorkFolders.KeptAvailable, total / 10);
        var size = Math.Max(left, job.Info.Progress.Total ?? 0);
        if (left > 0 && size > total - stays)
        {
            return DiskErrors.TooLargeFor(size, total - stays);
        }
        var room = available - stays;
        foreach (var other in jobs.All.Where(other => other != job && other.Info.State.IsActive()))
        {
            if (FolderOf(other) is { } its && !await StaysOnDiskAsync(other, its, looks).ConfigureAwait(false) && (its == folder || await LookAsync(its, looks).ConfigureAwait(false) is { Backend: { } on } && on == disk.Backend))
            {
                room -= LeftOf(other, disk, begun: true);
            }
        }
        foreach (var (root, coming) in workFolders.Coming())
        {
            room -= await LookAsync(root, looks).ConfigureAwait(false) is { Backend: { } on } && on == disk.Backend ? coming : 0;
        }
        return left > room ? DiskErrors.FullFor(left, Math.Max(0, room)) : null;
    }

    // The folder of this computer a job's engine writes in itself
    private string? FolderOf(ManagedJob job) =>
        job.Engine is { } engine && routes.Find(engine.Needs, job.Info.Destination) == StorageRoute.Direct && routes.TryLocate(job.Info.Destination, out var storage, out _) && storage is FileStorage folder ? folder.Root : null;

    // Whether a job moves files within one disk, where they're only renamed
    private async Task<bool> StaysOnDiskAsync(ManagedJob job, string folder, Looks looks) =>
        job.Info.Move && routes.TryLocate(job.Info.Reference, out var storage, out _) && storage is FileStorage from &&
        (from.Root == folder || await LookAsync(from.Root, looks).ConfigureAwait(false) is { Backend: { } on } && on == (await LookAsync(folder, looks).ConfigureAwait(false))?.Backend);

    private static long LeftOf(ManagedJob job, StorageDetails disk, bool begun)
    {
        var progress = job.Info.Progress;
        return !s_sparse.Contains(disk.BackendType ?? "") && (begun || progress.Transferred > 0) ? 0 : Math.Max(0, (progress.Total ?? 0) - progress.Transferred);
    }

    private async Task<StorageDetails?> LookAsync(string folder, Looks looks)
    {
        if (looks.TryGetValue(folder, out var seen))
        {
            return seen;
        }
        try
        {
            return looks[folder] = await detailsOf(folder).WaitAsync(s_answersWithin).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return looks[folder] = null;
        }
    }
}
