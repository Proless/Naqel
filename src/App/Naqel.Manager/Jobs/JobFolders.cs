using System.Diagnostics;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// The folders jobs were given of their own in their destination (<see cref="JobData.Folder"/>), such as one for a
/// playlist's videos, each a job: their engines save into them as wherever the user has jobs go, so it's the manager that
/// deletes one with the last of its jobs, once nothing is in it.
/// </summary>
/// <param name="locations">The storage locations</param>
/// <param name="localFiles">Whether jobs save to paths of this computer</param>
internal sealed class JobFolders(StorageLocations locations, bool localFiles)
{
    // How long it may take, as the jobs wait meanwhile, such as in a location that's offline
    private static readonly TimeSpan s_longest = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Deletes the folder of a job that's being removed, if it's empty and none of the <paramref name="others"/> may still
    /// save there. One that can't be deleted stays: it's only a folder.
    /// </summary>
    public async Task DeleteEmptyAsync(JobInfo job, IEnumerable<JobInfo> others, CancellationToken cancellationToken)
    {
        if (job.Data.GetValueOrDefault(JobData.Folder) is not { Length: > 0 } folder || others.Any(other => other.Destination == job.Destination && !other.IsCompleted()))
        {
            return;
        }
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limited.CancelAfter(s_longest);
        try
        {
            if (Find(job.Destination, folder) is var (storage, path, within))
            {
                await storage.DeleteEmptyFoldersAsync(path, within, limited.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Trace.TraceWarning($"The empty folder {folder} of the job {job.Id} couldn't be deleted: {ex.Message}");
        }
    }

    // Where the folder is, and the one the user or the rules had it made in; null where the job doesn't go there anymore, as
    // the user renamed it, or its storage has no folders of their own
    private (IStorageFolders Storage, string Path, string Within)? Find(Uri destination, string folder)
    {
        if (destination.IsFile)
        {
            var local = destination.LocalPath.Replace('\\', '/').TrimEnd('/');
            return localFiles && local.EndsWith("/" + folder, StringComparison.Ordinal) ? (new FileStorage(local[..^folder.Length]), folder, "") : null;
        }
        if (!locations.TryLocate(destination, out var storage, out var path) || storage is not IStorageFolders folders)
        {
            return null;
        }
        return path == folder ? (folders, path, "")
            : path.EndsWith("/" + folder, StringComparison.Ordinal) ? (folders, path, path[..^(folder.Length + 1)])
            : null;
    }
}
