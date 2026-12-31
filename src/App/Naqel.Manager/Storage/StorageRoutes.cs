using System.Diagnostics.CodeAnalysis;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// How the content of an engine's transfers gets to a destination.
/// </summary>
internal enum StorageRoute
{
    /// <summary>The engine writes it into the destination's storage as it comes.</summary>
    Direct,

    /// <summary>
    /// The engine writes each file from its start to its end, where that's all the destination takes, whatever order its
    /// content comes in.
    /// </summary>
    InOrder,

    /// <summary>The engine writes it into a folder of the transfer's own, from which each file is saved once it's whole.</summary>
    WorkFolder
}

/// <summary>
/// The ways from engines to the storages transfers save to: the storage a link stands for, a folder of this computer being one
/// as a location is, and whether there's a way from what an engine needs to what that storage can do.
/// </summary>
/// <param name="locations">The storage locations</param>
/// <param name="localFiles">Whether transfers save to and read from paths of this computer</param>
/// <param name="engine">Naqel's own engine, whose resolvers upload to links, as it is now</param>
internal sealed class StorageRoutes(StorageLocations locations, bool localFiles, Func<NaqelEngine?> engine)
{
    /// <summary>
    /// The storage and the path in it that <paramref name="reference"/> stands for: a link into a location, or, where transfers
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
    /// Whether <paramref name="destination"/> is the folder <paramref name="reference"/> leads to, or one in it, however each
    /// is said: two folders of this computer by their paths, whether they're in locations or not.
    /// </summary>
    public bool IsWithin(Uri destination, Uri reference)
    {
        if (!TryLocate(reference, out var source, out var from) || !TryLocate(destination, out var target, out var to))
        {
            return false;
        }
        if (source is ILocalStorage read && target is ILocalStorage written)
        {
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var folder = Path.TrimEndingDirectorySeparator(read.LocalPathOf(from));
            var saved = Path.TrimEndingDirectorySeparator(written.LocalPathOf(to));
            return saved.Equals(folder, comparison) || saved.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar, comparison);
        }
        return reference.Scheme == destination.Scheme && reference.Host == destination.Host && (from.Length == 0 || to == from || to.StartsWith(from + "/", StringComparison.Ordinal));
    }

    /// <summary>The folder of this computer that's the location a destination is in, or <c>null</c> where it's in none.</summary>
    public string? FolderOf(Uri destination) => destination.Scheme == StorageLocations.Scheme && TryLocate(destination, out var storage, out _) && storage is FileStorage folder ? folder.Root : null;

    /// <summary>
    /// What uploads to <paramref name="destination"/>, or <c>null</c> where it isn't a link that something uploads to, such as
    /// one to a storage, which <see cref="TryLocate"/> finds.
    /// </summary>
    public NaqelEngine? UploaderTo(Uri destination) =>
        destination is { IsAbsoluteUri: true, IsFile: false } && destination.Scheme != StorageLocations.Scheme && Engine is { } uploader && uploader.UploadsTo(destination) ? uploader : null;

    /// <summary>Naqel's own engine, which moves what other engines have made to where their transfers go, where there is one.</summary>
    public NaqelEngine? Engine => engine();

    /// <summary>
    /// How an engine with <paramref name="needs"/> saves to <paramref name="destination"/>, or <c>null</c> where it can't.
    /// </summary>
    public StorageRoute? Find(StorageNeeds needs, Uri destination)
    {
        var storage = TryLocate(destination, out var located, out _) ? located : null;
        return needs switch
        {
            StorageNeeds.Transfers => StorageRoute.Direct,
            StorageNeeds.LocalFolder when storage != null || UploaderTo(destination) != null => StorageRoute.WorkFolder,
            StorageNeeds.RandomAccess when storage != null => StorageAbilities.Of(storage).RandomAccess ? StorageRoute.Direct : StorageRoute.InOrder,
            StorageNeeds.RandomAccess when UploaderTo(destination) != null => StorageRoute.InOrder,
            _ => null
        };
    }
}
