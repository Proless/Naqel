namespace Naqel.Plugins;

/// <summary>
/// One setting, described as data so both UIs can show it without code of the plugin's own. Its title and description
/// are English: the plugin's catalogs word them as <c>settings.&lt;key&gt;.title</c> and <c>.description</c>, or for a kind
/// of storage's, <c>storageKinds.&lt;kind&gt;.settings.&lt;key&gt;.title</c> and <c>.description</c>.
/// </summary>
/// <param name="Key">The setting's stable key, such as <c>userAgent</c></param>
/// <param name="Title">Its name, to show</param>
/// <param name="Kind">What kind of value it holds</param>
public sealed record SettingDefinition(string Key, string Title, SettingKind Kind)
{
    /// <summary>What it does, to show.</summary>
    public string? Description { get; init; }

    /// <summary>Its value until the user sets one, or <c>null</c> for none.</summary>
    public string? Default { get; init; }

    /// <summary>The values a <see cref="SettingKind.Choice"/> setting can have.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>
    /// Names to show for some of a <see cref="SettingKind.Choice"/> setting's values, by value, such as <c>Bearer
    /// token</c> for <c>bearer</c>; a value without one is shown as it is.
    /// </summary>
    public IReadOnlyDictionary<string, string> ChoiceTitles { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// What there is to say about some of a <see cref="SettingKind.Choice"/> setting's values, by value, such as a
    /// quality's size: the UIs show each fact's value after the choice's name, as they show values of its kind.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Fact>> ChoiceFacts { get; init; } = new Dictionary<string, IReadOnlyList<Fact>>();

    /// <summary>
    /// Whether a <see cref="SettingKind.Choice"/> setting can have several of its values at once, such as subtitles in
    /// two languages; its value is then those chosen, separated by commas, so no choice has a comma.
    /// </summary>
    public bool Multiple { get; init; }

    /// <summary>
    /// When it applies, or <c>null</c> for always: the UIs show it only then, and Naqel keeps its value, and asks for
    /// one where it's <see cref="Required"/>, only then. Only for the settings of a kind of entry or of storage, which
    /// are set at once.
    /// </summary>
    public SettingCondition? VisibleWhen { get; init; }

    /// <summary>Whether it needs a value before it's used, such as a location's folder.</summary>
    public bool Required { get; init; }

    /// <summary>
    /// Whether a <see cref="SettingKind.Text"/> or <see cref="SettingKind.Secret"/> value has several lines, such as a
    /// private key; the UIs give it a field of several lines.
    /// </summary>
    public bool Multiline { get; init; }

    /// <summary>
    /// Whether it says which server the others are for, such as its name, its port or a URL. Naqel never hands a secret it
    /// keeps to another server than it was given for: once the address changes, the user types the secrets again. Of a URL,
    /// only the server counts, not its path. Only for the settings of a kind of entry or of storage.
    /// </summary>
    public bool IsAddress { get; init; }

    /// <summary>
    /// The key of the group it's shown in (<see cref="SettingGroup.Key"/>, added with
    /// <see cref="IPluginRegistry.AddSettingGroup"/>), or <c>null</c> for none. Only for a plugin's own settings.
    /// </summary>
    public string? Group { get; init; }

    /// <summary>
    /// Whether it's one most leave as it is, such as a video's file name: the UIs show it only once asked for more,
    /// and a transfer is added with it only where it was changed. Only for a transfer's own settings
    /// (<see cref="ITransferEngine.TransferSettings"/>).
    /// </summary>
    public bool Advanced { get; init; }
}
