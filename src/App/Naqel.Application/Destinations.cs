using Naqel.Contracts;
using Naqel.Manager;

namespace Naqel.Application;

/// <summary>
/// Where transfers may save to, for a destination the user gives: a transfer's, the default, or a rule's.
/// </summary>
/// <param name="locations">The storage locations</param>
/// <param name="plugins">What the plugins bring now, such as where they upload to</param>
/// <param name="localFiles">Whether transfers save to paths of this computer</param>
internal sealed class Destinations(StorageLocations locations, Func<PluginSet> plugins, bool localFiles)
{
    /// <summary>
    /// Refuses a destination nothing can be saved to: a location that isn't there, a local path where Naqel doesn't save to
    /// local paths, or a link no plugin uploads to; now rather than when a transfer starts. A server uploads to links as the
    /// desktop app does; only its own files are out of reach, except through its locations.
    /// </summary>
    /// <param name="destination">The destination</param>
    /// <param name="resolver">The resolver of the transfer that's to save there, which may upload there itself</param>
    /// <exception cref="NaqelException">Nothing can be saved there, saying why</exception>
    public void Check(Uri destination, CatalogResolver? resolver = null)
    {
        if (!destination.IsAbsoluteUri)
        {
            throw Errors.Invalid("transfers.destinationNotAbsolute", ("destination", destination));
        }
        if (destination.Scheme == StorageLocations.Scheme)
        {
            if (destination.Host == StoredFiles.Location || !locations.TryLocate(destination, out var storage, out _) || storage is DeviceStorage)
            {
                throw Errors.Invalid("transfers.noSuchLocation", ("name", destination.Host));
            }
        }
        else if (destination.IsFile && !localFiles)
        {
            throw Errors.Invalid("transfers.locationsOnly", ("destination", destination));
        }
        else if (resolver?.Added?.Targets?.Takes(destination) != true && !plugins().TargetResolvers.Any(known => known.Takes(destination)))
        {
            throw ErrorMessages.Create(NaqelErrorCode.UnsupportedLink, "transfers.noDestinationFor", ("destination", destination), ("scheme", destination.Scheme));
        }
    }

    /// <summary>
    /// A folder in a destination, which is a folder itself then; the destination as it is for none. In a folder of this
    /// computer, it's named as the system allows, as what's saved in it is.
    /// </summary>
    public static Uri FolderIn(Uri destination, string folder) => folder.Length == 0
        ? destination
        : new Uri(AsFolder(destination).AbsoluteUri + string.Join('/', folder.Split('/').Select(name => Uri.EscapeDataString(destination.IsFile ? SafeNames.Of(name) : name))) + "/");

    /// <summary>A destination as a folder, which ends in a slash.</summary>
    public static Uri AsFolder(Uri destination) => destination.AbsoluteUri.EndsWith('/') ? destination : new Uri(destination.AbsoluteUri + "/");
}
