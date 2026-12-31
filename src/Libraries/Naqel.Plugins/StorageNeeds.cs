using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// What an engine needs of the storage its transfers save to (<see cref="ITransferEngine.Needs"/>). The manager finds the way from
/// it to each storage, and refuses a transfer for one there's no way to.
/// </summary>
public enum StorageNeeds
{
    /// <summary>
    /// Nothing but writing whole files, as every storage and upload link takes them (<see cref="IStorage.OpenWrite"/>).
    /// </summary>
    Transfers,

    /// <summary>
    /// Reading and writing anywhere in files, in any order, such as a torrent's pieces (<see cref="IStorageRandomAccess"/>).
    /// Where the destination takes files only from their start to their end, as a WebDAV server and a link that's uploaded to
    /// do, the engine has its content come in that order (<see cref="ITransferFiles.RandomAccess"/>).
    /// </summary>
    RandomAccess,

    /// <summary>
    /// A folder of this computer, such as for a program that writes files itself. Where the destination isn't one, the engine
    /// has a folder of its own, and what's whole in it is saved to the destination.
    /// </summary>
    LocalFolder
}
