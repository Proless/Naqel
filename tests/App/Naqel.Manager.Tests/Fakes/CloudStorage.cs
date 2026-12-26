using Naqel.Files;
using Naqel.Storage;

namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// A storage that takes whole files and is no folder of this computer to Naqel, such as a cloud drive, kept in one for the
/// test.
/// </summary>
public sealed class CloudStorage(FileStorage folder) : IStorage, IStorageDelete, IStorageFolders
{
    /// <summary>Replaces the target a file is written to, to see or change what happens with it.</summary>
    public Func<ITransferTarget, ITransferTarget> Wrap { get; init; } = target => target;

    public StorageCapabilities Capabilities => folder.Capabilities;

    public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) => folder.GetAsync(path, cancellationToken);

    public IAsyncEnumerable<StorageItem> ListAsync(string folderPath, bool recursive, CancellationToken cancellationToken) =>
        folder.ListAsync(folderPath, recursive, cancellationToken);

    public ITransferSource OpenRead(StorageItem file) => folder.OpenRead(file);

    public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => Wrap(folder.OpenWrite(path, mode, info));

    public Task DeleteAsync(StorageItem item, CancellationToken cancellationToken) => folder.DeleteAsync(item, cancellationToken);

    public Task<StorageItem> CreateFolderAsync(string path, CancellationToken cancellationToken) => folder.CreateFolderAsync(path, cancellationToken);

    public Task<bool> DeleteEmptyFolderAsync(string path, CancellationToken cancellationToken) => folder.DeleteEmptyFolderAsync(path, cancellationToken);
}
