namespace Naqel.Plugins;

/// <summary>
/// One entry the user added to a plugin's list of a kind, such as one webhook.
/// </summary>
/// <param name="Id">Its stable id, which Naqel gave it</param>
/// <param name="Name">The name the user gave it</param>
/// <param name="Values">Its settings' values by key, secret ones too, with their kind's defaults for those not set; a
/// setting shown only for another choice (<see cref="SettingDefinition.VisibleWhen"/>) has none</param>
public sealed record PluginEntry(string Id, string Name, IReadOnlyDictionary<string, string> Values)
{
    /// <summary>A setting's value, or <c>null</c> when it has none or only spaces.</summary>
    public string? GetValue(string key) => Values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
}
