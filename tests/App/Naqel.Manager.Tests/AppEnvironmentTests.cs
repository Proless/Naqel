using System.Globalization;
using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// Naqel's language as plugins learn it, and a plugin's messages in it.
/// </summary>
public sealed class AppEnvironmentTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelAppEnvironmentTests", Guid.NewGuid().ToString("N"));
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;

    public void Dispose()
    {
        CultureInfo.CurrentUICulture = _culture;
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    [Fact]
    public void The_language_is_the_settings_or_the_systems_or_english()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        Assert.Equal("ar", new AppEnvironment("1.0.0", "ar").Language);
        Assert.Equal("de-DE", new AppEnvironment("1.0.0").Language);
        Assert.Equal("de-DE", new AppEnvironment("1.0.0", "not-a-language-at-all").Language);
        Assert.Equal(CultureInfo.GetCultureInfo("de-DE"), new AppEnvironment("1.0.0").Culture);

        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        Assert.Equal("en", new AppEnvironment("1.0.0").Language);
        Assert.Equal("1.0.0", new AppEnvironment("1.0.0").Version);
    }

    [Fact]
    public void A_change_of_language_is_told_once()
    {
        var environment = new AppEnvironment("1.0.0", "en");
        var heard = new List<string>();
        environment.LanguageChanged += () => heard.Add(environment.Language);

        environment.SetLanguage("de");
        environment.SetLanguage("de");
        environment.SetLanguage("ar");

        Assert.Equal(["de", "ar"], heard);
        Assert.True(environment.Culture.TextInfo.IsRightToLeft);
    }

    [Fact]
    public void A_translation_that_doesnt_format_or_is_missing_gives_the_english()
    {
        Directory.CreateDirectory(Path.Combine(_temp, "locales"));
        File.WriteAllText(Path.Combine(_temp, "locales", "de.json"), """{ "messages": { "broken": "Kaputt {name", "done": "Fertig: {name}" } }""");
        var localizer = new PluginLocalizer(PluginTranslations.Read(_temp).ForLanguage, new AppEnvironment("1.0.0", "de"));
        var name = new Dictionary<string, object?> { ["name"] = "a.iso" };

        Assert.Equal("Fertig: a.iso", localizer.Format("done", "Done: {name}", name));
        Assert.Equal("Broken: a.iso", localizer.Format("broken", "Broken: {name}", name));
        Assert.Equal("Missing: a.iso", localizer.Format("missing", "Missing: {name}", name));
        // Only its messages: a key elsewhere in its catalogs isn't one
        Assert.Equal("English", localizer.Format("../done", "English"));
    }
}
