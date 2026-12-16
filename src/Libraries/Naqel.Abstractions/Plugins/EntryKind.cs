namespace Naqel.Plugins;

/// <summary>
/// A kind of entry a plugin keeps a list of, such as webhooks: the user adds as many as they like, each with a name and
/// its own values for <see cref="Settings"/>, and the plugin reads them through <see cref="IPluginContext.Entries"/>.
/// Its title and description are English: the plugin's catalogs word them as <c>entryKinds.&lt;kind&gt;.title</c> and
/// <c>.description</c>, and its settings as <c>entryKinds.&lt;kind&gt;.settings.&lt;key&gt;.title</c> and so on.
/// </summary>
/// <param name="Kind">The kind's stable name, such as <c>webhook</c></param>
/// <param name="Title">The kind's name, to show, such as <c>Webhook</c></param>
/// <param name="Settings">What each entry of this kind is set up with</param>
public sealed record EntryKind(string Kind, string Title, IReadOnlyList<SettingDefinition> Settings)
{
    /// <summary>What the entries are for, to show above their list.</summary>
    public string? Description { get; init; }
}
