using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// What an engine needs of the storage its jobs save to (<see cref="ITransferEngine.Needs"/>). The manager finds the way from
/// it to each storage, and refuses a job for one there's no way to.
/// </summary>
public enum StorageNeeds
{
    /// <summary>
    /// Nothing but writing whole files, as every storage and upload link takes them (<see cref="IStorage.OpenWrite"/>).
    /// </summary>
    Transfers,

    /// <summary>
    /// Reading and writing anywhere in files, in any order, such as a torrent's pieces (<see cref="IStorageRandomAccess"/>).
    /// </summary>
    RandomAccess,

    /// <summary>
    /// A folder of this computer, such as for a program that writes files itself. Where the destination isn't one, the engine
    /// has a folder of its own, and what's whole in it is saved to the destination.
    /// </summary>
    LocalFolder
}
