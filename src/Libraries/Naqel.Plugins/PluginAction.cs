namespace Naqel.Plugins;

/// <summary>
/// Something the user can have a plugin do from its settings, such as sending a test notification: a button the UIs show
/// with its settings, or with an entry's, which runs with the values typed, saved or not, so a setting can be tried
/// before it's kept. Its title and description are English: the plugin's catalogs word them as
/// <c>actions.&lt;key&gt;.title</c> and <c>.description</c>, or for a kind of entry's,
/// <c>entryKinds.&lt;kind&gt;.actions.&lt;key&gt;.title</c> and <c>.description</c>.
/// </summary>
/// <param name="Key">The action's stable key, such as <c>test</c></param>
/// <param name="Title">What it does, to show on its button, such as <c>Send a test notification</c></param>
public sealed record PluginAction(string Key, string Title)
{
    /// <summary>What it does, at more length, or <c>null</c>.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// The kind of entry whose entries it acts on (<see cref="EntryKind.Kind"/>), with an entry's values, or <c>null</c>
    /// for one on the plugin's own settings.
    /// </summary>
    public string? EntryKind { get; init; }

    /// <summary>
    /// The key of the group of settings it's shown with (<see cref="SettingGroup.Key"/>), or <c>null</c> for those in
    /// none. Only for an action on the plugin's own settings.
    /// </summary>
    public string? Group { get; init; }
}
