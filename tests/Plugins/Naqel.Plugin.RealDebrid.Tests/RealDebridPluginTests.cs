using System.Text.Json;
using Naqel.Manager;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid.Tests;

/// <summary>
/// The plugin loaded from its build output as the host loads it: what it brings, its settings and its translations.
/// </summary>
public sealed class RealDebridPluginTests : IDisposable
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "realdebrid-plugin");

    // Its question, by its key
    private static readonly (string Key, string English)[] Question =
    [
        ("questions.signIn.title", "Sign in to Real-Debrid"),
        ("questions.signIn.text", "Open Real-Debrid's page, sign in there if it asks, and allow the code {code}. This closes by itself then."),
        ("questions.signIn.notYet.title", "Not allowed yet"), ("questions.signIn.notYet.text", "Real-Debrid doesn't have your answer yet."),
        ("questions.signIn.actions.page.title", "Open the page"), ("questions.signIn.actions.check.title", "I've allowed it")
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
        Assert.Equal(("Naqel.Plugin.RealDebrid", "Real-Debrid", PluginContract.Version.ToString(3)), (plugin.Manifest.Id, plugin.Manifest.Name, plugin.Manifest.AbstractionsVersion));
        Assert.Equal(("real-debrid", "Real-Debrid"), (Assert.Single(plugin.Registrations.AccountProviders).Service, plugin.Registrations.AccountProviders[0].Title));
        Assert.Equal(["atOnce", "remote", "excluded"], plugin.SettingDefinitions.Select(setting => setting.Key));
        Assert.Equal("check", Assert.Single(plugin.Actions).Key);
        // It's one to choose, and takes nothing by itself without an account
        Assert.Empty(set.SourceResolvers);
        var resolver = Assert.Single(set.AddedResolvers);
        Assert.Equal(("real-debrid", "Real-Debrid"), (resolver.Name, resolver.Title));
        Assert.True(resolver.Sources!.CanResolve(new Uri("magnet:?xt=urn:btih:abc")));
        Assert.False(resolver.TakesByItself!(new Uri("magnet:?xt=urn:btih:abc")));
        PluginTranslationAssert.Complete(plugin, ["ar", "de"], [.. Texts.English.Select(text => (text.Key, text.Value))], Question);
        Assert.False(File.Exists(Path.Combine(Output, "Naqel.Abstractions.dll")));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("4", 4)]
    public void How_many_run_at_once_is_a_number_or_as_naqels_settings_say(string? value, int? expected) => Assert.Equal(expected, RealDebridPlugin.AtOnceOf(value));

    [Fact]
    public void Excluded_domains_are_read_however_theyre_written()
    {
        Assert.Equal(["drive.google.com", "vimeo.com", "dropbox.com", "mega.nz"], RealDebridPlugin.DomainsOf("drive.google.com\n\n  www.vimeo.com \nhttps://www.dropbox.com/scl/x\r\n*.mega.nz\n"));
        Assert.Empty(RealDebridPlugin.DomainsOf(null));
    }
}
