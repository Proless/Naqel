using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A plugin Naqel loaded, or one built into the host, with what it registered.
/// </summary>
public sealed class LoadedPlugin
{
    internal LoadedPlugin(PluginManifest manifest, string? directory, PluginTranslations translations, PluginSettings settings, PluginEntries entries, PluginRegistrations registrations, PluginLoadContext? context)
    {
        Manifest = manifest;
        Directory = directory;
        Translations = translations;
        Settings = settings;
        Entries = entries;
        Registrations = registrations;
        Context = context;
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

    internal PluginLoadContext? Context { get; }
}
