using Naqel.Plugins;
using Naqel.Plugins.Testing;

namespace Naqel.Manager.Tests;

/// <summary>
/// <c>Naqel.Plugins.Testing</c>, where the plugins' own tests don't show it: what it finds wrong in translations.
/// </summary>
public sealed class PluginTestingTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("naqel-testing-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Every_problem_of_a_plugins_translations_is_named()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "locales"));
        File.WriteAllText(Path.Combine(_folder, "locales", "de.json"), """{"settings":{"key":{"title":"Schlüssel"},"old":{"title":"Alt"}},"messages":{"found":"{anzahl} gefunden"}}""");
        File.WriteAllText(Path.Combine(_folder, "locales", "fr.json"), "{}");
        await using var naqel = new FakeNaqel(_folder);
        naqel.Register(new Plugin());

        Assert.Equal(
            [
                "ar: there's no locales/ar.json",
                "fr: isn't a language the plugin is to have",
                "de: settings.key.description is missing",
                "de: settings.old.title isn't a text of the plugin's",
                "de: messages.found has other arguments than its English"
            ],
            naqel.FindTranslationProblems(["ar", "de"], new PluginTexts { Messages = new Dictionary<string, string> { ["found"] = "{count} found" } }));
    }

    private sealed class Plugin : INaqelPlugin
    {
        public void Register(IPluginRegistry registry, IPluginContext context) =>
            registry.AddSettings(new SettingSet([new SettingDefinition("key", "Key", SettingKind.Secret) { Description = "From the site" }]));
    }
}
