using Naqel.Plugins;

namespace Naqel.Contracts;

/// <summary>
/// Plugins: those loaded, the catalog that installs more, and their settings. Installing, updating, removing and turning
/// plugins off and on take effect at once; only a plugin whose files stay in use, such as a native library, changes
/// when Naqel starts next. A plugin a running job uses can't be taken away until the job stops running.
/// </summary>
public interface IPluginOperations
{
    /// <summary>
    /// The plugins: those loaded, those turned off, those that failed to load, and those waiting for the next start.
    /// </summary>
    Task<IReadOnlyList<PluginInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The sources the catalog searches, in order: the folder of plugins that come with Naqel first, where there is one
    /// (<see cref="PluginSource.BuiltIn"/>), then <see cref="NaqelSettings.PluginSources"/>, those turned off included.
    /// </summary>
    Task<IReadOnlyList<PluginSource>> ListSourcesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Searches the catalog's sources that are turned on for plugins.
    /// </summary>
    Task<IReadOnlyList<PluginPackage>> SearchAsync(string query = "", CancellationToken cancellationToken = default);

    /// <summary>
    /// The updates the catalog's sources have for the plugins installed: for each, its newest version built for this
    /// Naqel, where that's newer than the one installed or waiting for the next start.
    /// </summary>
    Task<IReadOnlyList<PluginPackage>> GetUpdatesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Installs a plugin from the catalog and loads it, or updates it. A plugin that's turned off stays off.
    /// </summary>
    /// <param name="pluginId">The plugin's id</param>
    /// <param name="version">The version, or <c>null</c> for the newest built for this Naqel</param>
    /// <param name="cancellationToken">Stops installing</param>
    /// <exception cref="NaqelException">Running jobs use the plugin, which the message names
    /// (<see cref="NaqelErrorCode.InvalidState"/>)</exception>
    Task InstallAsync(string pluginId, string? version = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Unloads a plugin and removes it. Its data folder, settings and accounts stay, for when it's installed again.
    /// </summary>
    /// <exception cref="NaqelException">Running jobs use the plugin, which the message names
    /// (<see cref="NaqelErrorCode.InvalidState"/>)</exception>
    Task RemoveAsync(string pluginId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Turns a plugin that's turned off on again, and loads it.
    /// </summary>
    Task EnableAsync(string pluginId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Turns a plugin off: it's unloaded and stays installed, with its settings and accounts, until turned on.
    /// </summary>
    /// <exception cref="NaqelException">Running jobs use the plugin, which the message names
    /// (<see cref="NaqelErrorCode.InvalidState"/>)</exception>
    Task DisableAsync(string pluginId, CancellationToken cancellationToken = default);

    /// <summary>
    /// A loaded plugin's settings, with their values. Secret values aren't shown, only whether they're set.
    /// </summary>
    Task<IReadOnlyList<SettingValue>> GetSettingsAsync(string pluginId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes a loaded plugin's setting, or resets it to its default with <c>null</c>.
    /// </summary>
    /// <exception cref="NaqelException">The plugin has no such setting, or the value isn't valid for it
    /// (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task SetSettingAsync(string pluginId, string key, string? value, CancellationToken cancellationToken = default);

    /// <summary>
    /// A loaded plugin's entries, of each kind it keeps a list of (<see cref="PluginInfo.EntryKinds"/>), in the order
    /// they were added. Secret values aren't shown, only which are set.
    /// </summary>
    /// <exception cref="NaqelException">The plugin isn't loaded (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<IReadOnlyList<PluginEntryInfo>> ListEntriesAsync(string pluginId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds an entry to one of a loaded plugin's lists, such as a webhook. A setting not given has its default; one
    /// that doesn't apply (<see cref="SettingDefinition.ShownWhen"/>) isn't kept.
    /// </summary>
    /// <exception cref="NaqelException">The plugin isn't loaded (<see cref="NaqelErrorCode.NotFound"/>); it has no
    /// such kind of entry, the name is empty, a setting is unknown, missing or not valid for it
    /// (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task<PluginEntryInfo> AddEntryAsync(string pluginId, AddPluginEntryRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes an entry: its name and settings, which replace those it had. A secret setting that applies and isn't
    /// given keeps its value; one given as empty has none.
    /// </summary>
    /// <exception cref="NaqelException">The plugin isn't loaded or has no such entry (<see cref="NaqelErrorCode.NotFound"/>);
    /// the name is empty, a setting is unknown, missing or not valid for it (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task<PluginEntryInfo> UpdateEntryAsync(string pluginId, string entryId, UpdatePluginEntryRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes an entry from a loaded plugin's list.
    /// </summary>
    /// <exception cref="NaqelException">The plugin isn't loaded or has no such entry (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task RemoveEntryAsync(string pluginId, string entryId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The loaded plugins' translations into a language, for the UIs to translate what the plugins say:
    /// each plugin's catalog for it, by plugin id, its messages by key, such as <c>settings.port.title</c>. A plugin
    /// without one isn't there, and shows in its English.
    /// </summary>
    /// <param name="language">A language tag, such as <c>ar</c>; a plugin with only <c>de</c> answers for <c>de-AT</c></param>
    /// <param name="cancellationToken">Stops the call</param>
    Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> GetTranslationsAsync(string language, CancellationToken cancellationToken = default);
}

/// <summary>
/// A plugin.
/// </summary>
/// <param name="Id">Its id</param>
/// <param name="Name">What the UIs call it</param>
/// <param name="Version">Its version, empty for one built into Naqel</param>
public sealed record PluginInfo(string Id, string Name, string Version)
{
    /// <summary>What it does.</summary>
    public string? Description { get; init; }

    /// <summary>Who made it.</summary>
    public string? Authors { get; init; }

    /// <summary>Whether it's part of Naqel, rather than installed.</summary>
    public bool BuiltIn { get; init; }

    /// <summary>Whether it's loaded.</summary>
    public PluginStatus Status { get; init; }

    /// <summary>Why it didn't load, or <c>null</c>.</summary>
    public string? Problem { get; init; }

    /// <summary>The key of <see cref="Problem"/>'s message, for the UIs to translate it, or <c>null</c> for one only in English.</summary>
    public string? ProblemKey { get; init; }

    /// <summary>The values in <see cref="Problem"/>'s message, by name.</summary>
    public IReadOnlyDictionary<string, string>? ProblemArguments { get; init; }

    /// <summary>The version it's updated to on the next start, as its files are in use, or <c>null</c>.</summary>
    public string? PendingVersion { get; init; }

    /// <summary>Whether it's removed on the next start, as its files are in use.</summary>
    public bool PendingRemoval { get; init; }

    /// <summary>
    /// The kinds of entry a loaded plugin keeps lists of, such as webhooks, whose entries
    /// <see cref="IPluginOperations.ListEntriesAsync"/> lists.
    /// </summary>
    public IReadOnlyList<EntryKind> EntryKinds { get; init; } = [];

    /// <summary>
    /// Whether a loaded plugin has settings or lists of its own, for the UIs to give it a page in the settings.
    /// </summary>
    public bool HasSettings { get; init; }
}

/// <summary>
/// Whether a plugin is loaded.
/// </summary>
public enum PluginStatus
{
    /// <summary>Loaded, and in use.</summary>
    Loaded,

    /// <summary>It didn't load; <see cref="PluginInfo.Problem"/> says why.</summary>
    Failed,

    /// <summary>Installed, and loaded on the next start, as the files of an earlier version are in use.</summary>
    Pending,

    /// <summary>Turned off by the user: installed, and loaded once turned on.</summary>
    Disabled
}

/// <summary>
/// A plugin package in the catalog.
/// </summary>
/// <param name="Id">The plugin's id</param>
/// <param name="Version">The package's version</param>
/// <param name="Title">What the UIs call it</param>
public sealed record PluginPackage(string Id, string Version, string Title)
{
    /// <summary>What it does.</summary>
    public string? Description { get; init; }

    /// <summary>Who made it.</summary>
    public string? Authors { get; init; }

    /// <summary>The source it's from.</summary>
    public string Source { get; init; } = "";

    /// <summary>Whether it's built for this Naqel, so it can be installed.</summary>
    public bool Compatible { get; init; }
}

/// <summary>
/// A setting and its value.
/// </summary>
/// <param name="Definition">What the setting is</param>
public sealed record SettingValue(SettingDefinition Definition)
{
    /// <summary>Its value, the default when it isn't set; always <c>null</c> for a secret setting.</summary>
    public string? Value { get; init; }

    /// <summary>Whether it's set, rather than at its default.</summary>
    public bool IsSet { get; init; }
}

/// <summary>
/// An entry of one of a plugin's lists, such as a webhook.
/// </summary>
/// <param name="Id">Its stable id</param>
/// <param name="Kind">Its kind, one of the plugin's <see cref="PluginInfo.EntryKinds"/></param>
/// <param name="Name">The name the user gave it</param>
public sealed record PluginEntryInfo(string Id, string Kind, string Name)
{
    /// <summary>Its values for the settings that aren't secret, by key, those that apply.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>The keys of its secret settings that have a value, which isn't shown.</summary>
    public IReadOnlyList<string> Secrets { get; init; } = [];
}

/// <summary>
/// An entry to add to one of a plugin's lists.
/// </summary>
/// <param name="Kind">Its kind, one of the plugin's <see cref="PluginInfo.EntryKinds"/></param>
/// <param name="Name">Its name, to show</param>
public sealed record AddPluginEntryRequest(string Kind, string Name)
{
    /// <summary>Its values for the kind's settings, by key, secret ones too.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// What an entry of a plugin's list becomes.
/// </summary>
/// <param name="Name">Its name, to show</param>
public sealed record UpdatePluginEntryRequest(string Name)
{
    /// <summary>Its values for its kind's settings, by key; a secret one not given keeps its value, and one given as
    /// empty has none.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();
}
