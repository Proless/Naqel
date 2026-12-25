namespace Naqel.Manager;

/// <summary>
/// An entry of a plugin's list as it's kept: its non-secret values apart from its secret ones, which the store keeps as
/// the app keeps secrets.
/// </summary>
/// <param name="Id">Its stable id</param>
/// <param name="Kind">Its kind, one the plugin registered</param>
/// <param name="Name">The name the user gave it</param>
public sealed record StoredPluginEntry(string Id, string Kind, string Name)
{
    /// <summary>Its values for settings that aren't secret.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>Its values for secret settings.</summary>
    public IReadOnlyDictionary<string, string> Secrets { get; init; } = new Dictionary<string, string>();

    /// <summary>All its values, secret ones too.</summary>
    public IReadOnlyDictionary<string, string> AllValues()
    {
        var all = new Dictionary<string, string>(Settings, StringComparer.Ordinal);
        foreach (var (key, value) in Secrets)
        {
            all[key] = value;
        }
        return all;
    }
}
