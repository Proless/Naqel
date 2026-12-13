using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop.Tests;

/// <summary>
/// Pins the tests' UI culture to the invariant culture, so the localizer falls back to English whatever the machine's
/// language is (a settings event without a language selects the system's).
/// </summary>
internal static class TestCulture
{
    [ModuleInitializer]
    internal static void UseInvariantCulture()
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }
}

/// <summary>Tests that change the localizer's global language run alone, as every other test reads it.</summary>
[CollectionDefinition(nameof(LocalizerTests), DisableParallelization = true)]
public sealed class LocalizerCollection;

/// <summary>
/// The desktop app's localization (ADR-0027, ADR-0028): every message in English, Arabic and German with the same
/// arguments, every key the code uses present in the catalogs and every catalog key used, and language selection.
/// </summary>
[Collection(nameof(LocalizerTests))]
public sealed partial class LocalizerTests : IDisposable
{
    private static readonly string[] Languages = ["en", "ar", "de"];

    public void Dispose() => Localizer.SetLanguage("en");

    [GeneratedRegex(@"\{(\w+)")]
    private static partial Regex Argument();

    // The message keys the app's code uses: any quoted string shaped like a catalog key, such as "tray.show"
    [GeneratedRegex(@"""([a-z]+\.[a-zA-Z0-9]+)""")]
    private static partial Regex Quoted();

    private static string Source()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Naqel.slnx")))
        {
            folder = folder.Parent;
        }
        Assert.NotNull(folder);
        return Path.Combine(folder.FullName, "src", "Desktop", "Naqel.Desktop");
    }

    [Fact]
    public void Every_language_has_every_english_message_with_its_arguments_and_none_besides()
    {
        var english = Localizer.GetCatalog("en");
        foreach (var language in Languages[1..])
        {
            var catalog = Localizer.GetCatalog(language);
            Assert.Empty(english.Keys.Except(catalog.Keys).Select(key => $"{language}: {key} is missing"));
            Assert.Empty(catalog.Keys.Except(english.Keys).Select(key => $"{language}: {key} isn't in English"));
            Assert.Empty(catalog.Where(message => !ArgumentsOf(message.Value).SetEquals(ArgumentsOf(english[message.Key])))
                .Select(message => $"{language}: {message.Key} has other arguments than English"));
        }
    }

    [Fact]
    public void Every_message_formats_in_its_language()
    {
        foreach (var language in Languages)
        {
            Localizer.SetLanguage(language);
            foreach (var (key, message) in Localizer.GetCatalog(language))
            {
                var text = Localizer.Format(key, [.. ArgumentsOf(message).Select(name => (name, (object?)"x"))]);
                Assert.False(string.IsNullOrWhiteSpace(text), $"{language}: {key}");
                Assert.DoesNotContain("{", text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Every_key_the_code_uses_is_in_the_catalog_and_every_catalog_key_is_used()
    {
        var english = Localizer.GetCatalog("en");
        var groups = english.Keys.Select(key => key.Split('.')[0]).ToHashSet(StringComparer.Ordinal);
        var used = Directory.GetFiles(Source(), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(path => Quoted().Matches(File.ReadAllText(path)).Select(match => match.Groups[1].Value))
            .Where(key => groups.Contains(key.Split('.')[0]) && !key.EndsWith(".json", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Empty(used.Except(english.Keys));
        Assert.Empty(english.Keys.Except(used));
    }

    [Fact]
    public void The_language_is_naqels_setting_or_the_systems_and_english_when_unsupported()
    {
        var changes = 0;
        void Count() => changes++;
        Localizer.LanguageChanged += Count;
        try
        {
            Localizer.SetLanguage("de-AT");
            Assert.Equal(("de", false), (Localizer.CurrentLanguage, Localizer.IsRightToLeft));
            Assert.Equal("Alle pausieren", Localizer.Format("tray.pauseAll"));
            Localizer.SetLanguage("de");
            Assert.Equal(1, changes);

            Localizer.SetLanguage("ar");
            Assert.True(Localizer.IsRightToLeft);
            // A server's name is kept whole in its own direction inside Arabic
            Assert.Equal("إيقاف الكل مؤقتًا على ⁨NAS⁩", Localizer.Format("tray.pauseAllOn", ("server", "NAS")));

            Localizer.SetLanguage("fr");
            Assert.Equal("en", Localizer.CurrentLanguage);
            // The system's, invariant here, is English too
            Localizer.SetLanguage(null);
            Assert.Equal("en", Localizer.CurrentLanguage);
            Assert.Equal("Naqel's page didn't load.", Localizer.Format("window.pageDidntLoad"));
            Assert.Equal("Pause all on NAS", Localizer.Format("tray.pauseAllOn", ("server", "NAS")));
        }
        finally
        {
            Localizer.LanguageChanged -= Count;
        }
    }

    private static HashSet<string> ArgumentsOf(string message) =>
        Argument().Matches(message).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
}
