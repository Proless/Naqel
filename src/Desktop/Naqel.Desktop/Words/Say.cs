using System.Globalization;
using System.Text.Json;
using Jeffijoe.MessageFormat;

namespace Naqel.Desktop.Words;

/// <summary>
/// What the app itself says, outside the web UI: its tray, notifications, servers and problems (ADR-0027, ADR-0028).
/// Its catalogs are <c>Words/&lt;language&gt;.json</c>, ICU MessageFormat nested by name as the web UI's are, formatted
/// with MessageFormat.NET for CLDR's plurals. The language is Naqel's setting, as in the web UI, or the system's until one
/// is chosen; a message missing from a language is said in English.
/// </summary>
internal static class Say
{
    // The languages the app speaks, as the web UI does
    private static readonly string[] Spoken = ["en", "ar", "de"];
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Catalogs = Spoken.ToDictionary(language => language, Load, StringComparer.Ordinal);
    private static readonly Lock Lock = new();
    private static MessageFormatter _formatter = new(true, CultureInfo.GetCultureInfo("en"));

    /// <summary>The language it speaks now.</summary>
    public static string Language { get; private set; } = "en";

    /// <summary>Whether it writes right to left, as in Arabic.</summary>
    public static bool RightToLeft => Language == "ar";

    /// <summary>Raised when the language changes, so what's shown is said again.</summary>
    public static event Action? Changed;

    /// <summary>The keys of the English catalog, for the tests.</summary>
    internal static IReadOnlyDictionary<string, string> Catalog(string language) => Catalogs[language];

    /// <summary>
    /// Speaks a language: Naqel's setting, a tag such as <c>ar</c> or <c>de-AT</c>, or <c>null</c> for the system's;
    /// English where it speaks neither.
    /// </summary>
    public static void Speak(string? chosen)
    {
        var language = Resolve(chosen) ?? Resolve(CultureInfo.CurrentUICulture.Name) ?? "en";
        lock (Lock)
        {
            if (language == Language)
            {
                return;
            }
            Language = language;
            _formatter = new MessageFormatter(true, CultureInfo.GetCultureInfo(language));
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// A message in the language spoken, with its arguments: a text one is kept whole in its own direction in a
    /// language written right to left, such as a server's address in Arabic.
    /// </summary>
    public static string Text(string key, params (string Name, object? Value)[] arguments)
    {
        string language;
        MessageFormatter formatter;
        lock (Lock)
        {
            language = Language;
            formatter = _formatter;
        }
        if (!Catalogs[language].TryGetValue(key, out var message) && !Catalogs["en"].TryGetValue(key, out message))
        {
            return key;
        }
        var values = arguments.ToDictionary(
            argument => argument.Name,
            argument => argument.Value is string text && language == "ar" ? (object?)$"⁨{text}⁩" : argument.Value,
            StringComparer.Ordinal);
        lock (Lock)
        {
            return formatter.FormatMessage(message, values);
        }
    }

    private static string? Resolve(string? tag)
    {
        if (string.IsNullOrEmpty(tag))
        {
            return null;
        }
        var language = tag.Split('-')[0].ToLowerInvariant();
        return Spoken.Contains(language, StringComparer.Ordinal) ? language : null;
    }

    private static IReadOnlyDictionary<string, string> Load(string language)
    {
        using var stream = typeof(Say).Assembly.GetManifestResourceStream($"Naqel.Desktop.Words.{language}.json")
            ?? throw new InvalidOperationException($"The app has no catalog for {language}");
        using var json = JsonDocument.Parse(stream);
        var messages = new Dictionary<string, string>(StringComparer.Ordinal);
        Flatten(json.RootElement, "", messages);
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
