using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A plugin Naqel loaded, or one built into the host, with what it registered.
/// </summary>
public sealed class LoadedPlugin
{
    internal LoadedPlugin(PluginManifest manifest, string? directory, PluginSettings settings, PluginRegistrations registrations, PluginLoadContext? context)
    {
        Manifest = manifest;
        Directory = directory;
        Translations = directory == null ? PluginTranslations.None : PluginTranslations.Read(directory);
        Settings = settings;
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
    /// Its translations into the languages it brings, read as it loaded (ADR-0028).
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
