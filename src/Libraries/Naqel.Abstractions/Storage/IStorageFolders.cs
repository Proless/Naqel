using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Storage;

/// <summary>
/// A storage that can make an empty folder. Every storage makes the folders on the way to what's written; one without
/// folders of their own, which are only in its files' names, can't make one with nothing in it.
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
}
