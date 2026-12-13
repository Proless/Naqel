using System.Text.Json;

namespace Naqel.Manager;

/// <summary>
/// A plugin's translations into the languages it brings (ADR-0028): its <c>locales/&lt;language&gt;.json</c> catalogs, ICU
/// MessageFormat nested by name as the web UI's are, read flat (<c>settings.port.title</c>). English is the plugin's
/// code, so it needs no catalog.
/// </summary>
public sealed class PluginTranslations
{
    /// <summary>The folder of a plugin's catalogs.</summary>
    public const string FolderName = "locales";

    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _languages;

    private PluginTranslations(Dictionary<string, IReadOnlyDictionary<string, string>> languages) => _languages = languages;

    /// <summary>No translations: the plugin shows in its English.</summary>
    public static PluginTranslations None { get; } = new([]);

    /// <summary>The languages it has catalogs for, by their tags in lowercase.</summary>
    public IReadOnlyCollection<string> Languages => _languages.Keys;

    /// <summary>
    /// Reads the catalogs in a plugin's folder. A catalog that isn't JSON of names and texts is left out, so the
    /// plugin shows in its English there rather than not at all.
    /// </summary>
    public static PluginTranslations Read(string directory)
    {
        var folder = Path.Combine(directory, FolderName);
        if (!Directory.Exists(folder))
        {
            return None;
        }
        var languages = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder, "*.json"))
        {
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllBytes(file));
                var messages = new Dictionary<string, string>(StringComparer.Ordinal);
                Flatten(json.RootElement, "", messages);
                languages[Path.GetFileNameWithoutExtension(file).ToLowerInvariant()] = messages;
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
            {
                // Left out: shown in English
            }
        }
        return new PluginTranslations(languages);
    }

    /// <summary>
    /// Its messages in <paramref name="language"/>, a tag such as <c>ar</c> or <c>de-AT</c>: the catalog of that tag,
    /// or of its language alone (<c>de</c>); none when it has neither.
    /// </summary>
    public IReadOnlyDictionary<string, string> ForLanguage(string language)
    {
        ArgumentNullException.ThrowIfNull(language);
        if (_languages.TryGetValue(language, out var messages))
        {
            return messages;
        }
        var dash = language.IndexOf('-', StringComparison.Ordinal);
        return dash > 0 && _languages.TryGetValue(language[..dash], out var general) ? general : new Dictionary<string, string>();
    }

    private static void Flatten(JsonElement element, string prefix, Dictionary<string, string> into)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("A catalog is an object of names");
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
