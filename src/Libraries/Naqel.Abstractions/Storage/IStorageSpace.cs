using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Storage;

/// <summary>
/// A storage that can say how much room it has, such as a disk or a cloud drive's quota.
/// </summary>
public interface IStorageSpace
{
    /// <summary>
    /// How much room the storage has now, or <c>null</c> when it can't say, such as a server that doesn't tell.
    /// </summary>
    /// <exception cref="TransferException">The storage couldn't be asked</exception>
    Task<StorageSpace?> GetSpaceAsync(CancellationToken cancellationToken);
}

/// <summary>
/// How much room a storage has.
/// </summary>
/// <param name="Available">How many bytes can still be written</param>
public sealed record StorageSpace(long Available)
{
    /// <summary>How many bytes it holds in all, used and free, when it says.</summary>
    public long? Total { get; init; }
}
