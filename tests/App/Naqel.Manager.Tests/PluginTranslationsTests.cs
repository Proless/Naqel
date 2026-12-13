namespace Naqel.Manager.Tests;

/// <summary>
/// A plugin's catalogs (ADR-0028): read flat from its locales/ folder, found for a language or its language alone, and
/// left out when they aren't catalogs, so the plugin shows in its English there.
/// </summary>
public sealed class PluginTranslationsTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelPluginTranslationsTests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private void Write(string name, string json)
    {
        Directory.CreateDirectory(Path.Combine(_temp, PluginTranslations.FolderName));
        File.WriteAllText(Path.Combine(_temp, PluginTranslations.FolderName, name), json);
    }

    [Fact]
    public void Catalogs_are_read_flat_by_language_and_found_for_a_regional_tag()
    {
        Write("de.json", """{ "description": "Lädt herunter", "settings": { "port": { "title": "Port", "description": "Für {count, plural, one {# Peer} other {# Peers}}" } } }""");
        Write("AR.json", """{ "settings": { "port": { "title": "المنفذ" } } }""");

        var translations = PluginTranslations.Read(_temp);

        Assert.Equal(["ar", "de"], translations.Languages.Order());
        Assert.Equal(new Dictionary<string, string>
        {
            ["description"] = "Lädt herunter",
            ["settings.port.title"] = "Port",
            ["settings.port.description"] = "Für {count, plural, one {# Peer} other {# Peers}}"
        }, translations.ForLanguage("de-AT"));
        Assert.Equal("المنفذ", translations.ForLanguage("ar")["settings.port.title"]);
        Assert.Empty(translations.ForLanguage("fr"));
        Assert.Empty(translations.ForLanguage("fr-DE"));
    }

    [Fact]
    public void A_catalog_that_isnt_one_is_left_out_and_a_plugin_without_any_has_none()
    {
        Write("de.json", """{ "settings": { "port": 8 } }""");
        Write("ar.json", """[ "a list" ]""");
        Write("fr.json", "{ not json");
        Write("es.json", """{ "description": "Descarga" }""");

        Assert.Equal(["es"], PluginTranslations.Read(_temp).Languages);
        Assert.Empty(PluginTranslations.Read(Path.Combine(_temp, "elsewhere")).Languages);
    }
}
