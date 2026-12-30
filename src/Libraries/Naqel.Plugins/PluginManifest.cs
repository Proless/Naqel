namespace Naqel.Plugins;

/// <summary>
/// What a plugin is, from the <c>plugin.json</c> file in its package, which the package's build targets write
/// for a project with <c>NaqelPlugin</c> set: read before the plugin loads, so Naqel can
/// refuse one built for contracts it doesn't have without running its code.
/// </summary>
public sealed record PluginManifest
{
    /// <summary>
    /// The file name of a manifest in a plugin's package and folder.
    /// </summary>
    public const string FileName = "plugin.json";

    /// <summary>The plugin's stable id, such as <c>Naqel.Plugin.Ntfy</c>, its package id.</summary>
    public string Id { get; init; } = "";

    /// <summary>The plugin's name, to show.</summary>
    public string Name { get; init; } = "";

    /// <summary>The plugin's version, such as <c>1.2.0</c>.</summary>
    public string Version { get; init; } = "";

    /// <summary>
    /// The version of the plugin contracts, <c>Naqel.Plugins</c>, the plugin was built against, such as <c>1.0.0</c>:
    /// the oldest it needs. Naqel loads it if <see cref="PluginContract.Supports(string)"/> says so.
    /// </summary>
    public string ApiVersion { get; init; } = "";

    /// <summary>
    /// The one system the plugin runs on, <c>windows</c> or <c>linux</c>, or <c>null</c> where it runs on both.
    /// </summary>
    public string? OnlyOn { get; init; }

    /// <summary>The file name of the plugin's main assembly, such as <c>Naqel.Plugin.Ntfy.dll</c>.</summary>
    public string Assembly { get; init; } = "";

    /// <summary>What the plugin does, to show.</summary>
    public string? Description { get; init; }

    /// <summary>Who made it, to show.</summary>
    public string? Authors { get; init; }

    /// <summary>The address of its home page, such as <c>https://example.com/plugin</c>, or <c>null</c>.</summary>
    public string? HomePage { get; init; }

    /// <summary>The licence it's under, to show, such as <c>MIT</c>, or <c>null</c> where it doesn't say.</summary>
    public string? License { get; init; }

    /// <summary>
    /// What the plugin is mostly for, one of <see cref="PluginCategories"/>, by which the UIs group plugins; <c>null</c>,
    /// or one this Naqel doesn't know, is uncategorized.
    /// </summary>
    public string? Category { get; init; }

    /// <summary>
    /// What the plugin uses of the user's, each one of <see cref="PluginUses"/>, which the user is told before they install it;
    /// it gets nothing that isn't named here.
    /// </summary>
    public IReadOnlyList<string> Uses { get; init; } = [];
}
