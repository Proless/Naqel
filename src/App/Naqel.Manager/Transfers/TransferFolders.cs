using System.Diagnostics;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// The folders transfers were given of their own in their destination (<see cref="TransferInfo.Folder"/>), such as one for a
/// playlist's videos, each a transfer: their engines save into them as wherever the user has transfers go, so it's the manager that
/// deletes one with the last of its transfers, once nothing is in it.
/// </summary>
/// <param name="locations">The storage locations</param>
/// <param name="localFiles">Whether transfers save to paths of this computer</param>
internal sealed class TransferFolders(StorageLocations locations, bool localFiles)
{
    // How long it may take, as the transfers wait meanwhile, such as in a location that's offline
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Deletes the folder of a transfer that's being removed, if it's empty and none of the <paramref name="others"/> may still
    /// save there. One that can't be deleted stays: it's only a folder.
    /// </summary>
    public async Task DeleteEmptyAsync(TransferInfo transfer, IEnumerable<TransferInfo> others, CancellationToken cancellationToken)
    {
        if (transfer.Folder is not { Length: > 0 } folder || others.Any(other => other.Destination == transfer.Destination && !other.IsCompleted()))
        {
            return;
        }
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limited.CancelAfter(Longest);
        try
        {
            if (Find(transfer.Destination, folder) is var (storage, path, within))
            {
                await storage.DeleteEmptyFoldersAsync(path, within, limited.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Trace.TraceWarning($"The empty folder {folder} of the transfer {transfer.Id} couldn't be deleted: {ex.Message}");
        }
    }

    // Where the folder is, and the one the user or the rules had it made in; null where the transfer doesn't go there anymore, as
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
