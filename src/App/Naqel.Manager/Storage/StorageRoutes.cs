using System.Diagnostics.CodeAnalysis;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// How the content of an engine's jobs gets to a destination.
/// </summary>
internal enum StorageRoute
{
    /// <summary>The engine writes it into the destination's storage as it comes.</summary>
    Direct,

    /// <summary>The engine writes it into a folder of the job's own, from which each file is saved once it's whole.</summary>
    WorkFolder
}

/// <summary>
/// The ways from engines to the storages jobs save to: the storage a link stands for, a folder of this computer being one
/// as a location is, and whether there's a way from what an engine needs to what that storage can do.
/// </summary>
/// <param name="locations">The storage locations</param>
/// <param name="localFiles">Whether jobs save to and read from paths of this computer</param>
internal sealed class StorageRoutes(StorageLocations locations, bool localFiles)
{
    /// <summary>
    /// The storage and the path in it that <paramref name="reference"/> stands for: a link into a location, or, where jobs
    /// use local paths, a <c>file:</c> link, whose storage is the folder it names or the one the file it names is in.
    /// <c>false</c> for anything else, such as a link to upload to.
    /// </summary>
    public bool TryLocate(Uri reference, [NotNullWhen(true)] out IStorage? storage, [NotNullWhen(true)] out string? path)
    {
        if (!reference.IsAbsoluteUri || !reference.IsFile)
        {
            return locations.TryLocate(reference, out storage, out path);
        }
        (storage, path) = (null, null);
        if (localFiles)
        {
            var local = reference.LocalPath;
            var name = reference.AbsolutePath.EndsWith('/') ? "" : Path.GetFileName(local);
            (storage, path) = (new FileStorage(name.Length == 0 ? Path.TrimEndingDirectorySeparator(local) : Path.GetDirectoryName(local)!), name);
        }
        return storage != null;
    }

    /// <summary>
    /// How an engine with <paramref name="needs"/> saves to <paramref name="destination"/>, or <c>null</c> where it can't.
    /// </summary>
    public StorageRoute? Find(StorageNeeds needs, Uri destination)
    {
        var storage = TryLocate(destination, out var located, out _) ? located : null;
        return needs switch
        {
            StorageNeeds.Transfers => StorageRoute.Direct,
            StorageNeeds.LocalFolder when storage != null => StorageRoute.WorkFolder,
            StorageNeeds.RandomAccess when storage != null && StorageAbilities.Of(storage).RandomAccess => StorageRoute.Direct,
            _ => null
        };
    }
}
