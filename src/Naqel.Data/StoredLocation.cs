using Naqel.Storage;

namespace Naqel.Data;

/// <summary>
/// A storage location as the database keeps it: the kind of storage and the settings it's made from. The secret
/// settings, such as a password, are kept encrypted.
/// </summary>
/// <param name="Name">The location's name, as in <c>location://name/</c></param>
/// <param name="Kind">The kind of storage, such as <c>folder</c></param>
public sealed record StoredLocation(string Name, string Kind)
{
    /// <summary>What happens when a file is already there.</summary>
    public WriteMode Mode { get; init; } = WriteMode.Overwrite;

    /// <summary>The settings that aren't secret, by key.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>The secret settings, by key.</summary>
    public IReadOnlyDictionary<string, string> Secrets { get; init; } = new Dictionary<string, string>();
}
