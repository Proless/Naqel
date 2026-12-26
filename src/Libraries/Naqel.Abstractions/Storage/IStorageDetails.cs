using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Storage;

/// <summary>
/// A storage that can say where it really is and how much room it has, such as a disk, a network share or a cloud
/// drive. Each kind says it in the same terms, so the UIs show every location alike.
/// </summary>
public interface IStorageDetails
{
    /// <summary>
    /// Where the storage is and how much room it has now, each as far as it can say.
    /// </summary>
    /// <exception cref="TransferException">The storage couldn't be asked</exception>
    Task<StorageDetails> GetDetailsAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Where a storage really is, and how much room it has.
/// </summary>
public sealed record StorageDetails
{
    /// <summary>
    /// The path of its folder on what holds it, such as <c>/downloads</c>, or <c>~</c> for a user's home folder.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// What holds it, as the system or the service names it: a disk, such as <c>/dev/sda1</c> or <c>C:\</c>, a network
    /// share, such as <c>10.0.0.2:/films</c>, or a server, such as <c>nas.example:22</c> or
    /// <c>https://cloud.example.com</c>. It has no user name or password in it. It tells whether a folder is really on the
    /// share meant to be mounted there.
    /// </summary>
    public string? Backend { get; init; }

    /// <summary>
    /// The backend's file system or protocol, such as <c>ext4</c>, <c>nfs4</c>, <c>NTFS</c>, <c>SFTP</c> or <c>WebDAV</c>.
    /// </summary>
    public string? BackendType { get; init; }

    /// <summary>
    /// The folder the backend is mounted on, such as <c>/downloads</c>, or the volume's root on Windows, for a storage the
    /// system mounts; <c>null</c> for any other, or where it can't say. Once the backend is gone, such as a share that
    /// isn't mounted, a folder above it is what's mounted there.
    /// </summary>
    public string? Mount { get; init; }

    /// <summary>How many bytes can still be written, or <c>null</c> when it can't say, or has no limit.</summary>
    public long? Available { get; init; }

    /// <summary>How many bytes it holds in all, used and free, when it says.</summary>
    public long? Total { get; init; }
}
