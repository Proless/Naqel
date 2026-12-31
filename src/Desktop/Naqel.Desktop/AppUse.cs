using System.Text.Json;
using Naqel.Data;

namespace Naqel.Desktop;

/// <summary>
/// How the app is used: with this computer's own Naqel beside the servers, or with only the servers. It's kept in
/// <c>desktop.json</c> in the data folder, not among Naqel's settings, as it's read before a Naqel starts, if one does.
/// </summary>
internal sealed class AppUse(string dataDirectory)
{
    public const string FileName = "desktop.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _path = Path.Combine(dataDirectory, FileName);

    /// <summary>
    /// Whether only the servers are used, or <c>null</c> until the user has chosen. Whoever has used Naqel on this computer already
    /// has chosen it.
    /// </summary>
    public bool? OnlyServers => Read()?.OnlyServers ?? (File.Exists(Path.Combine(dataDirectory, NaqelDatabase.FileName)) ? false : null);

    /// <summary>Keeps the user's choice, which counts from the next start.</summary>
    public void Choose(bool onlyServers)
    {
        Directory.CreateDirectory(dataDirectory);
        // Through a file beside it, so a crash leaves the old choice or the new one
        var temporary = _path + ".new";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Kept(onlyServers), Json));
        File.Move(temporary, _path, overwrite: true);
    }

    private Kept? Read()
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<Kept>(File.ReadAllText(_path), Json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Kept(bool? OnlyServers);
}
