using System.Text.Json;
using Naqel.Manager;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Plugins.Testing;

namespace Naqel.Plugin.RealDebrid.Tests;

/// <summary>
/// The plugin loaded from its build output as the host loads it: what it brings, its settings and its translations.
/// </summary>
public sealed class RealDebridPluginTests : IDisposable
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "realdebrid-plugin");

    // Its prompt, by its key
    private static readonly (string Key, string English)[] Prompt =
    [
        ("prompts.signIn.title", "Sign in to Real-Debrid"),
        ("prompts.signIn.text", "Open the Real-Debrid page and authorize the code {code}. Sign in if prompted. This dialog closes automatically."),
        ("prompts.signIn.notYet.title", "Authorization pending"), ("prompts.signIn.notYet.text", "Real-Debrid hasn't confirmed the code yet."),
        ("prompts.signIn.actions.page.title", "Open page"), ("prompts.signIn.actions.check.title", "Continue")
    ];

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelRealDebridPluginTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A loaded plugin's assembly stays open until the process ends
        }
    }

    [Fact]
    public async Task It_loads_with_its_service_its_links_and_its_settings_and_is_translated()
    {
        var directory = Path.Combine(_temp, "plugins", "Naqel.Plugin.RealDebrid");
        foreach (var file in Directory.GetFiles(Output, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(directory, Path.GetRelativePath(Output, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        var host = new PluginHost(new PluginHostOptions { PluginsDirectory = Path.Combine(_temp, "plugins"), DataDirectory = Path.Combine(_temp, "data") });
        var set = await host.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Empty(set.Failures);
        var plugin = Assert.Single(set.Plugins);
        Assert.Equal(("Naqel.Plugin.RealDebrid", "Real-Debrid", PluginContract.Version.ToString(3)), (plugin.Manifest.Id, plugin.Manifest.Name, plugin.Manifest.ApiVersion));
        Assert.Equal(("real-debrid", "Real-Debrid"), (Assert.Single(plugin.Registrations.AccountProviders).Service, plugin.Registrations.AccountProviders[0].Title));
        Assert.Equal(["atOnce", "remote", "excluded"], plugin.SettingDefinitions.Select(setting => setting.Key));
        Assert.Equal("check", Assert.Single(plugin.Actions).Key);
        // It's one to choose, and takes nothing by itself without an account
        Assert.Empty(set.SourceResolvers);
        var resolver = Assert.Single(set.AddedResolvers);
        Assert.Equal(("real-debrid", "Real-Debrid"), (resolver.Name, resolver.Title));
        Assert.True(resolver.Sources!.CanResolve(new Uri("magnet:?xt=urn:btih:abc")));
        Assert.False(resolver.HandlesAutomatically!(new Uri("magnet:?xt=urn:btih:abc")));
        var page = Assert.Single(plugin.Pages);
        Assert.Equal(("account", "Real-Debrid", "real-debrid", true), (page.Key, page.Title, page.Service, page.Live));
        await using var naqel = new FakeNaqel();
        naqel.Register(new RealDebridPlugin());
        Assert.Empty(naqel.FindTranslationProblems(["ar", "de"],
            new PluginTexts { Messages = Texts.English, Others = Prompt.Select(text => KeyValuePair.Create(text.Key, text.English)).Concat(AccountPage.Words).ToDictionary() }));
        Assert.Empty(Directory.GetFiles(Output, "Naqel.*.dll").Select(Path.GetFileName).Intersect(["Naqel.Abstractions.dll", "Naqel.Plugins.dll"]));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("4", 4)]
    public void How_many_run_at_once_is_a_number_or_as_naqels_settings_say(string? value, int? expected) => Assert.Equal(expected, RealDebridPlugin.AtOnceOf(value));

    [Fact]
    public void Excluded_domains_are_read_however_theyre_written()
    {
        Assert.Equal(["drive.google.com", "vimeo.com", "dropbox.com", "mega.nz"], RealDebridPlugin.DomainsOf(["drive.google.com", "www.vimeo.com", "https://www.dropbox.com/scl/x", "*.mega.nz", "*"]));
    }
}
