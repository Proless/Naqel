using Naqel.Plugins;
using Naqel.Plugins.Testing;

namespace Naqel.Manager.Tests;

/// <summary>
/// <c>Naqel.Plugins.Testing</c>, where the plugins' own tests don't show it: what it finds wrong in translations, and its
/// downloads.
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

    [Fact]
    public async Task A_link_leads_to_what_the_test_says_and_any_other_to_nothing()
    {
        var token = TestContext.Current.CancellationToken;
        await using var naqel = new FakeNaqel(_folder);
        naqel.Downloads.Add(new Uri("https://files.test/a.bin"), [1, 2, 3, 4]);
        var options = new DownloadOptions { Name = "Film.mkv" };

        var source = ((IPluginContext)naqel).Downloads.SourceOf(new Uri("https://files.test/a.bin"), options);
        using var read = await source.OpenReadAsync(new ReadRequest(new ByteRange(1, 2)), token);
        var content = new MemoryStream();
        await read.Content.CopyToAsync(content, token);

        Assert.Equal(("Film.mkv", 4), (read.Info.Name, read.Info.Length));
        Assert.Equal([2, 3], content.ToArray());
        Assert.Equal([(new Uri("https://files.test/a.bin"), options)], naqel.Downloads.Asked);
        var gone = await Assert.ThrowsAsync<TransferException>(() => naqel.Downloads.SourceOf(new Uri("https://files.test/b.bin")).GetInfoAsync(token));
        Assert.Equal(TransferErrorKind.NotFound, gone.Kind);
    }

    private sealed class Plugin : INaqelPlugin
    {
        public void Register(IPluginRegistry registry, IPluginContext context) =>
            registry.AddSettings(new SettingSet([new SettingDefinition("key", "Key", SettingKind.Secret) { Description = "From the site" }]));
    }
}
