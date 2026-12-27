using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Storage;

/// <summary>
/// A storage that can move and rename items within itself, and take them from another where both are on one disk or server,
/// without moving their bytes through the app.
/// </summary>
public interface IStorageMove
{
    /// <summary>
    /// Moves <paramref name="item"/> to <paramref name="path"/>, creating the folders on the way as needed.
    /// </summary>
    /// <returns>The item where it is now</returns>
    /// <exception cref="TransferException">Something is at <paramref name="path"/> already
    /// (<see cref="TransferErrorKind.AlreadyExists"/>), or the move failed</exception>
    Task<StorageItem> MoveAsync(StorageItem item, string path, CancellationToken cancellationToken);

    /// <summary>
    /// Moves an item of <paramref name="from"/> to <paramref name="path"/> here by renaming it, a folder with everything in
    /// it, creating the folders on the way as needed.
    /// </summary>
    /// <param name="from">The storage it's in, which may be this one</param>
    /// <param name="item">The item</param>
    /// <param name="path">Where it goes in this one</param>
    /// <param name="cancellationToken">Stops moving it</param>
    /// <returns>The item where it is now, or <c>null</c> where it can't be renamed to here, as it's on another disk, share or
    /// server, or someone else's: it's where it was then, and has to be copied</returns>
    /// <exception cref="TransferException">Something is at <paramref name="path"/> already
    /// (<see cref="TransferErrorKind.AlreadyExists"/>), or the move failed</exception>
    Task<StorageItem?> TryMoveFromAsync(IStorage from, StorageItem item, string path, CancellationToken cancellationToken);
}
