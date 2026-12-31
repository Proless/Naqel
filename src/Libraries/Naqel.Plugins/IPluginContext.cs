namespace Naqel.Plugins;

/// <summary>
/// What a plugin gets while it registers: what it is, its settings and the entries of its lists, the accounts of its
/// services, the websites the user signed in to, a way to add transfers, downloads over HTTP, a folder of its own, Naqel's version and language, and its own messages in that language.
/// </summary>
public interface IPluginContext
{
    /// <summary>
    /// The plugin's manifest.
    /// </summary>
    PluginManifest Manifest { get; }

    /// <summary>
    /// The plugin's settings, as the user set them, or else as their definitions default them.
    /// </summary>
    IPluginSettings Settings { get; }

    /// <summary>
    /// The entries the user added to the plugin's lists, such as its webhooks.
    /// </summary>
    IPluginEntries Entries { get; }

    /// <summary>
    /// The user's accounts for the services the plugin signs in to, and their tokens.
    /// </summary>
    IAccounts Accounts { get; }

    /// <summary>
    /// The websites the user signed in to, for a plugin that asks sites something itself and says that it uses them
    /// (<see cref="PluginUses.WebsiteAccounts"/>).
    /// </summary>
    IWebsites Websites { get; }

    /// <summary>
    /// Adds transfers, for a plugin that has some of its own, such as a feed's new episodes.
    /// </summary>
    ITransfers Transfers { get; }

    /// <summary>
    /// Downloads over HTTP, for a plugin whose service hands out links to its files. Those of a website the user signed in to
    /// are signed in.
    /// </summary>
    IDownloads Downloads { get; }

    /// <summary>
    /// A folder of the plugin's own for data it keeps, such as a cache, which stays when the plugin is updated.
    /// </summary>
    string DataDirectory { get; }

    /// <summary>
    /// Naqel as the plugin runs in it: its version and its language.
    /// </summary>
    IAppEnvironment Environment { get; }

    /// <summary>
    /// The plugin's own messages, from its catalogs, in Naqel's language.
    /// </summary>
    IPluginLocalizer Localizer { get; }
}
