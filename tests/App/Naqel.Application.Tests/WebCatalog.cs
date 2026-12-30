using System.Text.Json;

namespace Naqel.Application.Tests;

/// <summary>
/// The web UI's English, which has to say what Naqel itself says. The server's tests use it too.
/// </summary>
internal static class WebCatalog
{
    /// <summary>The texts of a section of it, by their keys below that.</summary>
    public static Dictionary<string, string> Of(params string[] section)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Naqel.slnx")))
        {
            folder = folder.Parent;
        }
        Assert.NotNull(folder);
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder.FullName, "src", "Server", "Naqel.Web", "src", "locales", "en.json")));
        var messages = new Dictionary<string, string>(StringComparer.Ordinal);
        Flatten(section.Aggregate(json.RootElement, (element, name) => element.GetProperty(name)), "", messages);
        return messages;
    }

    private static void Flatten(JsonElement element, string prefix, Dictionary<string, string> into)
    {
        foreach (var property in element.EnumerateObject())
        {
            var key = prefix.Length == 0 ? property.Name : $"{prefix}.{property.Name}";
            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                Flatten(property.Value, key, into);
            }
            else
            {
                into[key] = property.Value.GetString()!;
            }
        }
    }
}
