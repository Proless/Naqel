namespace Naqel.Plugins;

/// <summary>
/// The categories a plugin can say it's in, by what it's mostly for (<see cref="PluginManifest.Category"/>), which the
/// UIs group plugins by. A plugin's project names one as <c>NaqelPluginCategory</c>; one that names none, or one Naqel
/// doesn't know, is shown as uncategorized.
/// </summary>
/// <remarks>The package's build targets have the same list, to refuse any other when a plugin is built.</remarks>
public static class PluginCategories
{
    /// <summary>Adds a way to transfer, such as FTP or BitTorrent.</summary>
    public const string Protocol = "protocol";

    /// <summary>Gets videos, music, podcasts or pictures from sites.</summary>
    public const string Media = "media";

    /// <summary>Downloads from file hosts, or through a service for them.</summary>
    public const string FileHost = "file-host";

    /// <summary>Adds a kind of storage for locations, such as SFTP or WebDAV.</summary>
    public const string Storage = "storage";

    /// <summary>Has a page to find something to transfer.</summary>
    public const string Search = "search";

    /// <summary>Adds transfers by itself, such as links another program hands over.</summary>
    public const string Automation = "automation";

    /// <summary>Does something with files once they're transferred, such as unpacking them.</summary>
    public const string Processing = "processing";

    /// <summary>Tells the user or a service what happened.</summary>
    public const string Notification = "notification";

    /// <summary>Connects Naqel to another app, such as a media server.</summary>
    public const string Integration = "integration";

    /// <summary>
    /// Every category, in the order the UIs show them.
    /// </summary>
    public static IReadOnlyList<string> All { get; } = [Protocol, Media, FileHost, Storage, Search, Automation, Processing, Notification, Integration];
}
