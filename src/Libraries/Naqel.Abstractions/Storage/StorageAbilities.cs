using System;

namespace Naqel.Storage;

/// <summary>
/// What a storage can do, read in one place from the interfaces it has and the targets it opens (<see cref="Of"/>), so
/// whoever uses storages asks here instead of knowing each: which engine can save into it, and by which route, and what the
/// UIs offer for what's in it.
/// </summary>
public sealed record StorageAbilities
{
    /// <summary>
    /// A file whose writing was interrupted goes on where it stopped (<see cref="TargetCapabilities.Resumable"/>), rather than
    /// from its start.
    /// </summary>
    public bool Resumable { get; init; }

    /// <summary>
    /// Several parts of a file are written at once (<see cref="TargetCapabilities.ParallelParts"/>).
    /// </summary>
    public bool ParallelParts { get; init; }

    /// <summary>
    /// A file can be read and written anywhere in it, in any order (<see cref="IStorageRandomAccess"/>).
    /// </summary>
    public bool RandomAccess { get; init; }

    /// <summary>
    /// It's a folder of this computer, which other programs can use by its path (<see cref="ILocalStorage"/>).
    /// </summary>
    public bool LocalFolder { get; init; }

    /// <summary>
    /// It copies files by itself, without their content passing through the app (<see cref="ICopyingTarget"/>).
    /// </summary>
    public bool Copy { get; init; }

    /// <summary>
    /// It moves and renames items within itself (<see cref="IStorageMove"/>).
    /// </summary>
    public bool Move { get; init; }

    /// <summary>
    /// It deletes items (<see cref="IStorageDelete"/>).
    /// </summary>
    public bool Delete { get; init; }

    /// <summary>
    /// It makes empty folders and deletes them (<see cref="IStorageFolders"/>).
    /// </summary>
    public bool Folders { get; init; }

    /// <summary>
    /// What <paramref name="storage"/> can do, without asking what's behind it.
    /// </summary>
    public static StorageAbilities Of(IStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        // A target says what it supports before it's opened, the same for every file of the storage
        var writer = storage.OpenWrite("file", WriteMode.KeepBoth, null);
        var target = writer.Capabilities;
        return new StorageAbilities
        {
            Resumable = target.Resumable,
            ParallelParts = target.ParallelParts,
            RandomAccess = storage is IStorageRandomAccess,
            LocalFolder = storage is ILocalStorage,
            Copy = writer is ICopyingTarget,
            Move = storage is IStorageMove,
            Delete = storage is IStorageDelete,
            Folders = storage is IStorageFolders
        };
    }
}
