namespace Naqel.Data;

/// <summary>
/// A storage location as the database keeps it: the kind of storage and the settings it's made from. The secret
/// settings, such as a password, are kept encrypted.
/// </summary>
/// <param name="Name">The location's name, as in <c>location://name/</c></param>
/// <param name="Kind">The kind of storage, such as <c>folder</c></param>
public sealed record StoredLocation(string Name, string Kind)
{
    /// <summary>What the user calls it.</summary>
    public string Title { get; init; } = Name;

    /// <summary>How many transfers may use it at once, 0 for any number, or <c>null</c> for what the settings say.</summary>
    public int? MaxActiveTransfers { get; init; }

    /// <summary>The settings that aren't secret, by key.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>The secret settings, by key.</summary>
    public IReadOnlyDictionary<string, string> Secrets { get; init; } = new Dictionary<string, string>();
}
