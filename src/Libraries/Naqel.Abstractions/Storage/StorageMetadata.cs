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
}
