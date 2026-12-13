using System.Globalization;
using System.Text.Json;
using Jeffijoe.MessageFormat;

namespace Naqel.Desktop.Localization;

/// <summary>
/// Localizes what the desktop app shows outside the web UI: its tray, notifications, servers and problems (ADR-0027,
/// ADR-0028). Its catalogs are <c>Localization/Locales/&lt;language&gt;.json</c>, ICU MessageFormat nested by key as the
/// web UI's are, embedded in the app and formatted with MessageFormat.NET for CLDR's plural rules. The language is
/// Naqel's setting, as in the web UI, or the system's until one is chosen; a message missing from a language falls back
/// to English.
/// </summary>
internal static class Localizer
{
    // The languages the app is translated into, as the web UI is
    private static readonly string[] SupportedLanguages = ["en", "ar", "de"];
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Catalogs =
        SupportedLanguages.ToDictionary(language => language, LoadCatalog, StringComparer.Ordinal);
    private static readonly Lock Lock = new();
    private static MessageFormatter _formatter = new(true, CultureInfo.GetCultureInfo("en"));

    /// <summary>The language the app is shown in now.</summary>
    public static string CurrentLanguage { get; private set; } = "en";

    /// <summary>Whether the current language is written right to left, as Arabic is.</summary>
    public static bool IsRightToLeft => CurrentLanguage == "ar";

    /// <summary>Raised when the language changes, so what's shown is formatted again.</summary>
    public static event Action? LanguageChanged;

    /// <summary>A language's catalog, its messages by key, for the tests.</summary>
    internal static IReadOnlyDictionary<string, string> GetCatalog(string language) => Catalogs[language];

    /// <summary>
    /// Sets the language: Naqel's setting, a tag such as <c>ar</c> or <c>de-AT</c>, or <c>null</c> for the system's UI
    /// culture; English when the app isn't translated into it.
    /// </summary>
    public static void SetLanguage(string? languageTag)
    {
        var language = Supported(languageTag) ?? Supported(CultureInfo.CurrentUICulture.Name) ?? "en";
        lock (Lock)
        {
            if (language == CurrentLanguage)
            {
                return;
            }
            CurrentLanguage = language;
            _formatter = new MessageFormatter(true, CultureInfo.GetCultureInfo(language));
        }
        LanguageChanged?.Invoke();
    }

    /// <summary>
    /// Formats the message <paramref name="key"/> in the current language with its arguments. In a right-to-left
    /// language, a text argument, such as a server's address, is wrapped in Unicode's first-strong isolate (FSI…PDI) so
    /// it keeps its own direction. An unknown key returns the key.
    /// </summary>
    public static string Format(string key, params (string Name, object? Value)[] arguments)
    {
        string language;
        MessageFormatter formatter;
        lock (Lock)
        {
            language = CurrentLanguage;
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

    // The supported language a tag names, by its primary subtag, or null
    private static string? Supported(string? languageTag)
    {
        if (string.IsNullOrEmpty(languageTag))
        {
            return null;
        }
        var language = languageTag.Split('-')[0].ToLowerInvariant();
        return SupportedLanguages.Contains(language, StringComparer.Ordinal) ? language : null;
    }

    private static IReadOnlyDictionary<string, string> LoadCatalog(string language)
    {
        using var stream = typeof(Localizer).Assembly.GetManifestResourceStream($"Naqel.Desktop.Localization.Locales.{language}.json")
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
