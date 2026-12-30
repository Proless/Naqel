namespace Naqel.Plugins;

/// <summary>
/// A group of a plugin's settings, such as its network's, which the UIs show as a section of its own, in the order the
/// groups were added, after the settings in none. A setting is in a group through <see cref="SettingDefinition.Group"/>.
/// Its title and description are English: the plugin's catalogs word them as <c>settingGroups.&lt;key&gt;.title</c> and
/// <c>.description</c>.
/// </summary>
/// <param name="Key">The group's stable key, such as <c>network</c></param>
/// <param name="Title">Its name, to show</param>
public sealed record SettingGroup(string Key, string Title)
{
    /// <summary>What its settings are about, to show below its title.</summary>
    public string? Description { get; init; }
}
