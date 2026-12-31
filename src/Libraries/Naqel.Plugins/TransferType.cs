namespace Naqel.Plugins;

/// <summary>
/// What a transfer does, by its two ends.
/// </summary>
public enum TransferType
{
    /// <summary>Brings what a link leads to into a location, or a folder of the computer Naqel runs on.</summary>
    Download,

    /// <summary>Sends something in a location to a link, or files of the user's device anywhere.</summary>
    Upload,

    /// <summary>Copies from one location to another, within one, or from a link to a link.</summary>
    Copy,

    /// <summary>Copies from one location to another, or within one, and deletes the original (<see cref="TransferInfo.Move"/>).</summary>
    Move
}

/// <summary>
/// Says a transfer's type.
/// </summary>
public static class TransferTypes
{
    // The locations and the resolver as Naqel names them
    private const string LocationScheme = "location";
    private const string DevicePrefix = "device-";
    private const int DeviceNameLength = 19;
    private const string OwnResolver = "naqel";

    /// <summary>
    /// The type of a transfer from <paramref name="source"/> to <paramref name="destination"/>.
    /// </summary>
    /// <param name="source">What it reads</param>
    /// <param name="destination">Where it goes</param>
    /// <param name="resolver">Its resolver (<see cref="TransferInfo.Resolver"/>): another than Naqel's own gets the content
    /// elsewhere, also for a file in a location, such as a torrent file</param>
    /// <param name="move">Whether it deletes what it read</param>
    public static TransferType Of(Uri source, Uri destination, string resolver, bool move)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        if (move)
        {
            return TransferType.Move;
        }
        var fromHere = IsHere(source) && resolver is (OwnResolver or "");
        if (fromHere && IsOfDevice(source))
        {
            return TransferType.Upload;
        }
        return (fromHere, IsHere(destination)) switch
        {
            (false, true) => TransferType.Download,
            (true, false) => TransferType.Upload,
            _ => TransferType.Copy
        };
    }

    // A file or folder of the user's device, whose location has the id it was announced with; the user's own may be named "device-backup"
    private static bool IsOfDevice(Uri source) => source.Scheme == LocationScheme && source.Host is { Length: DeviceNameLength } name
        && name.StartsWith(DevicePrefix, StringComparison.Ordinal) && name.Skip(DevicePrefix.Length).All(char.IsAsciiHexDigitLower);

    // A location, or a folder of the computer Naqel runs on
    private static bool IsHere(Uri end) => end.IsAbsoluteUri && (end.IsFile || end.Scheme == LocationScheme);
}
