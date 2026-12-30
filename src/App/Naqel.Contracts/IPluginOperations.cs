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
    /// Searches the catalog's sources that are turned on for plugins. One that can't be reached doesn't fail the search, unless
    /// none can.
    /// </summary>
    Task<PluginSearch> SearchAsync(string query = "", CancellationToken cancellationToken = default);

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
    /// <param name="source">The source to take it from (<see cref="PluginPackage.Source"/>), or <c>null</c> for the first that has
    /// it, where a plugin installed from the catalog is only updated from who it's from</param>
    /// <param name="cancellationToken">Stops installing</param>
    /// <exception cref="NaqelException">Running jobs use the plugin, which the message names
    /// (<see cref="NaqelErrorCode.InvalidState"/>)</exception>
    Task InstallAsync(string pluginId, string? version = null, string? source = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Installs a plugin the user has as a file and loads it, in place of one with the same id, whoever that's from; a plugin
    /// that's turned off stays off. No source updates it from then on.
    /// </summary>
    /// <param name="content">Its NuGet package, or a ZIP file of its folder, such as the one its project is built into or an
    /// extracted package; the folder itself may be in it, or what's in the folder</param>
    /// <param name="cancellationToken">Stops installing</param>
    /// <returns>The plugin as it is then, which may have failed to load, or wait for the next start</returns>
    /// <exception cref="NaqelException">It isn't a plugin this Naqel can load (<see cref="NaqelErrorCode.InvalidArgument"/>);
    /// running jobs use the plugin (<see cref="NaqelErrorCode.InvalidState"/>)</exception>
    Task<PluginInfo> InstallFileAsync(Stream content, CancellationToken cancellationToken = default);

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
    /// Changes some of a loaded plugin's settings together, each to a value or to its default with <c>null</c>; those
    /// not given stay as they are. The plugin checks every setting's value as it would be before any is kept.
    /// </summary>
    /// <param name="pluginId">The plugin's id</param>
    /// <param name="values">The settings to change, by key</param>
    /// <param name="cancellationToken">Stops the change</param>
    /// <exception cref="NaqelException">The plugin isn't loaded (<see cref="NaqelErrorCode.NotFound"/>); it has no such
    /// setting, a value isn't valid for it, or the plugin refuses the values (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task SetSettingsAsync(string pluginId, IReadOnlyDictionary<string, string?> values, CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs one of a loaded plugin's actions (<see cref="PluginInfo.Actions"/>), such as sending a test notification,
    /// with the values typed, saved or not, and answers what happened.
    /// </summary>
    /// <param name="pluginId">The plugin's id</param>
    /// <param name="action">The action's key</param>
    /// <param name="request">The values to run it with, and for an action on an entry, its kind and which entry</param>
    /// <param name="cancellationToken">Stops it</param>
    /// <exception cref="NaqelException">The plugin isn't loaded, or has no such action or entry
    /// (<see cref="NaqelErrorCode.NotFound"/>); a value isn't valid, or the plugin refuses them
    /// (<see cref="NaqelErrorCode.InvalidArgument"/>); it failed, which the message says (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<PluginActionResult> RunActionAsync(string pluginId, string action, RunPluginActionRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// A loaded plugin's entries, of each kind it keeps a list of (<see cref="PluginInfo.EntryKinds"/>), in the order
    /// they were added. Secret values aren't shown, only which are set.
    /// </summary>
    /// <exception cref="NaqelException">The plugin isn't loaded (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<IReadOnlyList<PluginEntryInfo>> ListEntriesAsync(string pluginId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds an entry to one of a loaded plugin's lists, such as a webhook. A setting not given has its default; one
    /// that doesn't apply (<see cref="SettingDefinition.VisibleWhen"/>) isn't kept.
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
    /// Asks one of a loaded plugin's pages (<see cref="PluginInfo.Pages"/>) to show itself, with what's typed in its
    /// fields, or to do what one of its buttons says, and answers its view as it is then, links for the user to add, or
    /// what happened.
    /// </summary>
    /// <param name="pluginId">The plugin's id</param>
    /// <param name="page">The page's key</param>
    /// <param name="request">What's typed, and the button pressed and on which row, if any</param>
    /// <param name="cancellationToken">Stops it</param>
    /// <exception cref="NaqelException">The plugin isn't loaded, or has no such page (<see cref="NaqelErrorCode.NotFound"/>);
    /// the plugin refuses what's typed (<see cref="NaqelErrorCode.InvalidArgument"/>); it failed, which the message says
    /// (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<PageResponse> ShowPageAsync(string pluginId, string page, PageRequest request, CancellationToken cancellationToken = default);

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

    /// <summary>Its home page, where it names one on the web, or <c>null</c>.</summary>
    public Uri? HomePage { get; init; }

    /// <summary>The licence it's under, such as <c>MIT</c>, or <c>null</c> where it doesn't say.</summary>
    public string? License { get; init; }

    /// <summary>
    /// What it's mostly for, one of <see cref="PluginCategories"/>, by which the UIs group plugins; <c>null</c>, or one the
    /// UI doesn't know, is uncategorized.
    /// </summary>
    public string? Category { get; init; }

    /// <summary>What it can use of the user's, each one of <see cref="PluginUses"/>, such as their website accounts.</summary>
    public IReadOnlyList<string> Uses { get; init; } = [];

    /// <summary>Whether it's part of Naqel, rather than installed.</summary>
    public bool BuiltIn { get; init; }

    /// <summary>Whether it came with Naqel, or from Naqel's account on nuget.org.</summary>
    public bool Official { get; init; }

    /// <summary>Whether it was installed from a file or a folder of the user's, so no source updates it.</summary>
    public bool Local { get; init; }

    /// <summary>Whether it's loaded.</summary>
    public PluginStatus Status { get; init; }

    /// <summary>Why it didn't load, or <c>null</c>.</summary>
    public string? Problem { get; init; }

    /// <summary>The key of <see cref="Problem"/>'s message, for the UIs to translate it, or <c>null</c> for one only in English.</summary>
    public string? ProblemKey { get; init; }

    /// <summary>The values in <see cref="Problem"/>'s message, by name.</summary>
    public IReadOnlyDictionary<string, string>? ProblemArguments { get; init; }

    /// <summary>
    /// What went wrong last in a loaded plugin's code since it loaded, which Naqel went on without, or <c>null</c>.
    /// </summary>
    public PluginFaultInfo? LastFault { get; init; }

    /// <summary>
    /// Whether a loaded plugin didn't answer what Naqel asked it last, and hasn't since, so Naqel goes on without it.
    /// </summary>
    public bool Unresponsive { get; init; }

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
    /// The groups a loaded plugin's settings are shown in, each a section of its own, in order.
    /// </summary>
    public IReadOnlyList<SettingGroup> SettingGroups { get; init; } = [];

    /// <summary>
    /// What the user can have a loaded plugin do from its settings and its entries', such as sending a test
    /// notification, which <c>RunActionAsync</c> runs.
    /// </summary>
    public IReadOnlyList<PluginAction> Actions { get; init; } = [];

    /// <summary>
    /// A loaded plugin's pages of its own, such as a search, which the UIs list with their sections and
    /// <c>ShowPageAsync</c> shows; one about a service's accounts only while there's one of them.
    /// </summary>
    public IReadOnlyList<PluginPage> Pages { get; init; } = [];

    /// <summary>
    /// Whether a loaded plugin has settings, lists or actions of its own, for the UIs to give it a page in the settings.
    /// </summary>
    public bool HasSettings { get; init; }
}

/// <summary>
/// Something that went wrong in a plugin's code, which Naqel went on without.
/// </summary>
/// <param name="Time">When</param>
/// <param name="Doing">What Naqel had it do, in the plugin contracts' words, such as <c>CanHandle</c></param>
/// <param name="Reason">What it said, in the plugin's words</param>
public sealed record PluginFaultInfo(DateTimeOffset Time, string Doing, string Reason);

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

    /// <summary>What it's mostly for, one of <see cref="PluginCategories"/>, or <c>null</c>.</summary>
    public string? Category { get; init; }

    /// <summary>What it can use of the user's, each one of <see cref="PluginUses"/>, for the UIs to say before it's installed.</summary>
    public IReadOnlyList<string> Uses { get; init; } = [];

    /// <summary>The source it's from.</summary>
    public string Source { get; init; } = "";

    /// <summary>Whether it's built for this Naqel, so it can be installed.</summary>
    public bool Compatible { get; init; }

    /// <summary>Whether it comes with Naqel, or is another of Naqel's own plugins, from Naqel's account on nuget.org.</summary>
    public bool Official { get; init; }

    /// <summary>
    /// The accounts on nuget.org that own it; none from another source, where nobody checks who made what.
    /// </summary>
    public IReadOnlyList<string> Owners { get; init; } = [];

    /// <summary>Whether nuget.org keeps the start of its id for its owners alone, so it's from who it says.</summary>
    public bool Verified { get; init; }

    /// <summary>
    /// Whether nothing was installed yet from who offers it, its owners on nuget.org or another source as a whole, so the
    /// UIs warn before it's installed: a plugin can do whatever Naqel can.
    /// </summary>
    public bool NewPublisher { get; init; }

    /// <summary>
    /// Whether a plugin with the same id is installed that isn't from who offers this one, so the UIs warn before it's
    /// replaced: this one gets its settings and accounts.
    /// </summary>
    public bool ReplacesAnother { get; init; }

    /// <summary>Its home page, where it names one on the web, or <c>null</c>.</summary>
    public Uri? HomePage { get; init; }

    /// <summary>The licence it's under, such as <c>MIT</c>, or <c>null</c> where the source doesn't say.</summary>
    public string? License { get; init; }

    /// <summary>Where its licence can be read, or <c>null</c>.</summary>
    public Uri? LicensePage { get; init; }
}

/// <summary>
/// What a search of the catalog found.
/// </summary>
/// <param name="Packages">The plugins, those of the first source first</param>
public sealed record PluginSearch(IReadOnlyList<PluginPackage> Packages)
{
    /// <summary>The addresses of the sources that couldn't be searched, so there may be more.</summary>
    public IReadOnlyList<string> UnreachableSources { get; init; } = [];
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

/// <summary>
/// What to run one of a plugin's actions with.
/// </summary>
public sealed record RunPluginActionRequest
{
    /// <summary>
    /// The values typed, by key, saved or not: the plugin's settings for an action on them, or an entry's for one on
    /// its kind of entry. A setting not given is as it's kept, a secret too, and one given as empty has none.
    /// </summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// For an action on a kind of entry, the entry whose kept secrets count where they aren't typed again, or <c>null</c>
    /// for one not added yet.
    /// </summary>
    public string? EntryId { get; init; }

    /// <summary>
    /// For an action on a kind of entry, the kind (<see cref="PluginAction.EntryKind"/>), or <c>null</c> for one on the
    /// plugin's own settings.
    /// </summary>
    public string? EntryKind { get; init; }
}

/// <summary>
/// What one of a plugin's actions did.
/// </summary>
/// <param name="Message">What happened, in Naqel's language, such as <c>Sent</c></param>
public sealed record PluginActionResult(string Message);
