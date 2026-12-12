using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Naqel.Desktop.Words;

namespace Naqel.Desktop.Tests;

/// <summary>
/// The tests speak English whatever the machine's language, so what they check reads the same everywhere: a settings
/// event without a language leaves the app at the system's, which here is the invariant culture's, so English.
/// </summary>
internal static class EnglishTests
{
    [ModuleInitializer]
    internal static void SpeakEnglish()
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }
}

/// <summary>Changing the language the app speaks, which every other test reads, so alone.</summary>
[CollectionDefinition(nameof(WordsTests), DisableParallelization = true)]
public sealed class SpokenAlone;

/// <summary>
/// What the app itself says (ADR-0027, ADR-0028): every message in English, Arabic and German with the same arguments,
/// every key the code says in the catalogs and every key there said, and the language as Naqel's setting says.
/// </summary>
[Collection(nameof(WordsTests))]
public sealed partial class WordsTests : IDisposable
{
    private static readonly string[] Languages = ["en", "ar", "de"];

    public void Dispose() => Say.Speak("en");

    [GeneratedRegex(@"\{(\w+)")]
    private static partial Regex Argument();

    // The keys the app's code says: any quoted name of a catalog's shape, such as "tray.show"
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
        var english = Say.Catalog("en");
        foreach (var language in Languages[1..])
        {
            var catalog = Say.Catalog(language);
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
            Say.Speak(language);
            foreach (var (key, message) in Say.Catalog(language))
            {
                var text = Say.Text(key, [.. ArgumentsOf(message).Select(name => (name, (object?)"x"))]);
                Assert.False(string.IsNullOrWhiteSpace(text), $"{language}: {key}");
                Assert.DoesNotContain("{", text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Every_key_the_app_says_is_in_the_catalog_and_every_one_there_is_said()
    {
        var english = Say.Catalog("en");
        var groups = english.Keys.Select(key => key.Split('.')[0]).ToHashSet(StringComparer.Ordinal);
        var said = Directory.GetFiles(Source(), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(path => Quoted().Matches(File.ReadAllText(path)).Select(match => match.Groups[1].Value))
            .Where(key => groups.Contains(key.Split('.')[0]) && !key.EndsWith(".json", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Empty(said.Except(english.Keys));
        Assert.Empty(english.Keys.Except(said));
    }

    [Fact]
    public void It_speaks_naqels_language_or_the_systems_in_english_where_it_speaks_neither()
    {
        var changes = 0;
        void Count() => changes++;
        Say.Changed += Count;
        try
        {
            Say.Speak("de-AT");
            Assert.Equal(("de", false), (Say.Language, Say.RightToLeft));
            Assert.Equal("Alle pausieren", Say.Text("tray.pauseAll"));
            Say.Speak("de");
            Assert.Equal(1, changes);

            Say.Speak("ar");
            Assert.True(Say.RightToLeft);
            // A server's name is kept whole in its own direction inside Arabic
            Assert.Equal("إيقاف الكل مؤقتًا على ⁨NAS⁩", Say.Text("tray.pauseAllOn", ("server", "NAS")));

            Say.Speak("fr");
            Assert.Equal("en", Say.Language);
            // The system's, invariant here, is English too
            Say.Speak(null);
            Assert.Equal("en", Say.Language);
            Assert.Equal("Naqel's page didn't load.", Say.Text("window.pageDidntLoad"));
            Assert.Equal("Pause all on NAS", Say.Text("tray.pauseAllOn", ("server", "NAS")));
        }
        finally
        {
            Say.Changed -= Count;
        }
    }

    private static HashSet<string> ArgumentsOf(string message) =>
        Argument().Matches(message).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
}
