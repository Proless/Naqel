using System;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Storage;

/// <summary>
/// A storage whose folders are there on their own, so it can make an empty one and delete one that's empty. Every storage
/// makes the folders on the way to what's written; one without folders of their own, which are only in its files' names,
/// has none with nothing in it.
/// </summary>
public interface IStorageFolders
{
    /// <summary>
    /// Makes the folder <paramref name="path"/>, and the folders on the way as needed.
    /// </summary>
    /// <returns>The folder</returns>
    /// <exception cref="TransferException">Something is at <paramref name="path"/> already
    /// (<see cref="TransferErrorKind.AlreadyExists"/>), or it couldn't be made</exception>
    Task<StorageItem> CreateFolderAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the folder <paramref name="path"/> only when nothing is in it, not even what the storage doesn't list, such
    /// as a file that's still being written. The storage's own folder stays.
    /// </summary>
    /// <returns>Whether there's no such folder now, also when there was none</returns>
    /// <exception cref="TransferException">It's empty, but couldn't be deleted</exception>
    Task<bool> DeleteEmptyFolderAsync(string path, CancellationToken cancellationToken);
}

/// <summary>
/// What's done with the folders of any storage that has them.
/// </summary>
public static class StorageFoldersExtensions
{
    /// <summary>
    /// Deletes the folder <paramref name="folder"/> and then those it's in, as long as nothing is in them, such as the
    /// folders made for files that were deleted.
    /// </summary>
    /// <param name="storage">The storage</param>
    /// <param name="folder">The innermost folder</param>
    /// <param name="within">The folder they're in, which stays; empty for the storage's own</param>
    /// <param name="cancellationToken">Stops deleting</param>
    /// <exception cref="TransferException">One is empty, but couldn't be deleted</exception>
    public static async Task DeleteEmptyFoldersAsync(this IStorageFolders storage, string folder, string within, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(within);
        while (folder.Length > 0 && (within.Length == 0 || folder.StartsWith(within + "/", StringComparison.Ordinal)) &&
            await storage.DeleteEmptyFolderAsync(folder, cancellationToken).ConfigureAwait(false))
        {
            var parent = folder.LastIndexOf('/');
            folder = parent < 0 ? "" : folder.Substring(0, parent);
        }
    }
}
