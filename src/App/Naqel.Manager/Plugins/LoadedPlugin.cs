using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A plugin Naqel loaded, or one built into the host, with what it registered.
/// </summary>
public sealed class LoadedPlugin
{
    internal LoadedPlugin(PluginManifest manifest, string? directory, PluginTranslations translations, PluginSettings settings, PluginEntries entries, PluginRegistrations registrations, PluginLoadContext? context, INaqelPlugin? instance)
    {
        Manifest = manifest;
        Directory = directory;
        Translations = translations;
        Settings = settings;
        Entries = entries;
        Registrations = registrations;
        Context = context;
        Life = new PluginLife(instance, [.. registrations.WorkList]);
    }

    /// <summary>
    /// What the plugin is.
    /// </summary>
    public PluginManifest Manifest { get; }

    /// <summary>
    /// Where it's installed, or <c>null</c> for what the host built in.
    /// </summary>
    public string? Directory { get; }

    /// <summary>
    /// Its translations into the languages it brings, read as it loaded.
    /// </summary>
    public PluginTranslations Translations { get; }

    /// <summary>
    /// Its settings, as the user set them.
    /// </summary>
    public IPluginSettings Settings { get; }

    /// <summary>
    /// What its settings are, for the UIs to show.
    /// </summary>
    public IReadOnlyList<SettingDefinition> SettingDefinitions => ((PluginSettings)Settings).Definitions;

    /// <summary>
    /// The groups its settings are shown in, in the order it added them.
    /// </summary>
    public IReadOnlyList<SettingGroup> SettingGroups => ((PluginSettings)Settings).Groups;

    /// <summary>
    /// Every setting's value as it would be with <paramref name="changes"/>, by key: a value, or <c>null</c> for the
    /// default; those not changed as they're set, or their defaults.
    /// </summary>
    public IReadOnlyDictionary<string, string> SettingValuesWith(IReadOnlyDictionary<string, string?> changes) => ((PluginSettings)Settings).With(changes);

    /// <summary>
    /// Has the plugin check its settings' values together, as they'd be kept, before they are.
    /// </summary>
    /// <exception cref="ArgumentException">The plugin refuses them, and says why</exception>
    public void CheckSettings(IReadOnlyDictionary<string, string> values) => ((PluginSettings)Settings).Check(values);

    /// <summary>
    /// What the user can have it do from its settings and its entries'.
    /// </summary>
    public IReadOnlyList<PluginAction> Actions => Registrations.Actions;

    /// <summary>
    /// Runs one of its <see cref="Actions"/> with these values, and answers what happened, in Naqel's language.
    /// </summary>
    /// <exception cref="KeyNotFoundException">It has no such action</exception>
    /// <exception cref="Exception">The action failed, and says why</exception>
    public Task<string> RunActionAsync(PluginAction action, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        var run = Registrations.ActionList.FirstOrDefault(known => known.Action == action).Run ?? throw new KeyNotFoundException($"No action {action.Key}");
        return run(values, cancellationToken);
    }

    /// <summary>
    /// Its pages, which the UIs list with their sections.
    /// </summary>
    public IReadOnlyList<PluginPage> Pages => Registrations.Pages;

    /// <summary>
    /// Asks one of its <see cref="Pages"/> to show itself, or to do what one of its buttons says.
    /// </summary>
    /// <exception cref="KeyNotFoundException">It has no such page</exception>
    /// <exception cref="Exception">The page failed, and says why</exception>
    public Task<PageResponse> ShowPageAsync(string page, PageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(request);
        var show = Registrations.PageList.FirstOrDefault(known => known.Page.Key == page).Show ?? throw new KeyNotFoundException($"No page {page}");
        return show(request, cancellationToken);
    }

    /// <summary>
    /// The entries the user added to its lists, as it reads them.
    /// </summary>
    public IPluginEntries Entries { get; }

    /// <summary>
    /// The kinds of entry it keeps lists of.
    /// </summary>
    public IReadOnlyList<EntryKind> EntryKinds => ((PluginEntries)Entries).Kinds;

    /// <summary>
    /// The entries of its lists as they're kept, of the kinds it registered, in the order they were added.
    /// </summary>
    public IReadOnlyList<StoredPluginEntry> StoredEntries => ((PluginEntries)Entries).Stored;

    /// <summary>
    /// Has the plugin check an entry's values, as they'd be kept, before they are.
    /// </summary>
    /// <exception cref="ArgumentException">The plugin refuses them, and says why</exception>
    public void CheckEntry(string kind, IReadOnlyDictionary<string, string> values) => ((PluginEntries)Entries).Check(kind, values);

    /// <summary>
    /// What it registered.
    /// </summary>
    public PluginRegistrations Registrations { get; }

    /// <summary>
    /// Whether a native library of the plugin loaded, whose file stays in use until Naqel ends, so the plugin's folder
    /// can't change before then.
    /// </summary>
    public bool UsesNativeFiles => Context?.UsesNativeFiles ?? false;

    /// <summary>What went wrong last in its code since it loaded, which Naqel went on without, or <c>null</c>.</summary>
    public PluginFault? LastFault => Context?.LastFault;

    /// <summary>
    /// Whether it didn't answer what it was asked last, and hasn't since, so Naqel goes on without it: its links go to the
    /// others.
    /// </summary>
    public bool Unresponsive => Context?.Unresponsive ?? false;

    internal PluginLoadContext? Context { get; }

    internal PluginLife Life { get; }
}
