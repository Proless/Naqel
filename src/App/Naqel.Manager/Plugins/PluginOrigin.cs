using System.Text.Json;

namespace Naqel.Manager;

/// <summary>
/// Where an installed plugin is from, kept in its folder. Anyone can give a plugin any id, so this, not its id, says which
/// packages are newer versions of it and whether it's one of Naqel's own.
/// </summary>
public sealed record PluginOrigin
{
    /// <summary>
    /// The file in a plugin's folder that has it. Only the catalog writes it: one in a package or a file isn't taken over.
    /// </summary>
    internal const string FileName = ".origin.json";

    /// <summary>Whether it came with Naqel, or from Naqel's own account on nuget.org.</summary>
    public bool Official { get; init; }

    /// <summary>Whether the user installed it from a file or a folder, so no source has newer versions of it.</summary>
    public bool Local { get; init; }

    /// <summary>Who it's from, as <see cref="CatalogEntry.Publishers"/> says.</summary>
    public IReadOnlyList<string> Publishers { get; init; } = [];

    /// <summary>
    /// Whether two plugins of the same id are from the same: only then is one a newer version of the other.
    /// </summary>
    public bool IsSameAs(PluginOrigin other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return !Local && !other.Local && (Official ? other.Official : !other.Official && Publishers.Any(other.Publishers.Contains));
    }

    // Null where there's none to read, such as for a plugin's folder copied there by hand
    internal static PluginOrigin? Read(string directory)
    {
        try
        {
            return JsonSerializer.Deserialize<PluginOrigin>(File.ReadAllText(Path.Combine(directory, FileName)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal Task WriteAsync(string directory, CancellationToken cancellationToken) =>
        File.WriteAllTextAsync(Path.Combine(directory, FileName), JsonSerializer.Serialize(this), cancellationToken);
}
