using System.Text.Json;

namespace Naqel.Plugins.Testing;

/// <summary>
/// A plugin's <c>locales/&lt;language&gt;.json</c>, each flat, by whole key. Unlike the app, which shows English instead, it
/// refuses one that isn't valid, so a test says so.
/// </summary>
internal sealed class PluginCatalogs
{
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _languages = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> Languages => _languages.Keys;

    public static PluginCatalogs Read(string folder)
    {
        var catalogs = new PluginCatalogs();
        foreach (var file in Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json") : [])
        {
            var messages = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllBytes(file));
                Flatten(json.RootElement, "", messages);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{file} isn't valid JSON: {ex.Message}", ex);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"{file} isn't a catalog: {ex.Message}", ex);
            }
            catalogs._languages[Path.GetFileNameWithoutExtension(file)] = messages;
        }
        return catalogs;
    }

    // The language's, such as de-AT's, or the general one's, de's
    public IReadOnlyDictionary<string, string> ForLanguage(string language) =>
        _languages.TryGetValue(language, out var messages) || _languages.TryGetValue(language.Split('-')[0], out messages)
            ? messages : new Dictionary<string, string>();

    private static void Flatten(JsonElement element, string prefix, Dictionary<string, string> into)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{(prefix.Length == 0 ? "it" : prefix)} is neither a text nor an object of texts");
        }
        foreach (var property in element.EnumerateObject())
        {
            var key = prefix.Length == 0 ? property.Name : $"{prefix}.{property.Name}";
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                into[key] = property.Value.GetString()!;
            }
            else
            {
                Flatten(property.Value, key, into);
            }
        }
    }
}
