namespace Naqel.Storage;

/// <summary>
/// The keys a storage's targets set in their sessions' <see cref="ITargetSession.Metadata"/>.
/// </summary>
public static class StorageMetadata
{
    /// <summary>
    /// The path in the storage of the file a target from <see cref="IStorage.OpenWrite"/> wrote, once its session
    /// completed. It differs from the path asked for when the write kept both files (<see cref="WriteMode.KeepBoth"/>)
    /// or the storage had to change a name, so what the write made can be found again, such as to delete it.
    /// </summary>
    public const string Path = "path";

    /// <summary>
    /// The path in the storage of the partial file (<see cref="StorageFileNames.CreatePartial"/>) a target from
    /// <see cref="IStorage.OpenWrite"/> writes, from when its session is opened until it completes, for one that writes the
    /// content into a file of its own first. Whoever keeps it can delete the file (<see cref="IStorageDelete"/>) where the
    /// session couldn't, such as after a crash, as nothing else shows it.
    /// </summary>
    public const string PartialPath = "partialPath";
}
