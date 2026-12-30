using System.Text.Json;
using Naqel.Plugins;
using Naqel.Plugins.Testing;

namespace Naqel.Plugin.WebDav.Tests;

/// <summary>
/// Naqel.WebDav as a plugin: its build output loads as an installed plugin with WebDAV as a kind of storage, makes a
/// location's storage from its settings, and is translated; a second plugin with the same kind is refused.
/// </summary>
public sealed class WebDavPluginTests : IDisposable
{
    private const string Id = "Naqel.Plugin.WebDav";

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelWebDavPluginTests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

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
    public async Task It_brings_webdav_as_a_kind_of_storage_made_from_a_locations_settings()
    {
        InstalledPlugin.Install(_temp);

        var set = await InstalledPlugin.Host(_temp).LoadAsync(Token);

        Assert.Empty(set.Failures);
        var kind = Assert.Single(set.StorageKinds);
        Assert.Equal(("webdav", "WebDAV"), (kind.Kind, kind.Title));
        Assert.Equal(["url", "user", "password"], kind.Settings.Select(setting => setting.Key));
        Assert.True(kind.Settings[0].Required);
        // The password is kept as a secret, as a location's secrets are
        Assert.Equal(SettingKind.Secret, kind.Settings[2].Kind);
        var storage = kind.Create(new Dictionary<string, string> { ["url"] = " https://cloud.example.com/remote.php/dav/files/me ", ["user"] = "me", ["password"] = "secret" });
        Assert.Equal(new Uri("https://cloud.example.com/remote.php/dav/files/me/"), storage.GetType().GetProperty("Root")!.GetValue(storage));
        Assert.Throws<ArgumentException>(() => kind.Create(new Dictionary<string, string> { ["url"] = "ftp://example.com/" }));
        Assert.Throws<ArgumentException>(() => kind.Create(new Dictionary<string, string> { ["url"] = "cloud.example.com" }));
    }

    [Fact]
    public async Task It_translates_everything_it_says_into_arabic_and_german()
    {
        await using var naqel = new FakeNaqel(InstalledPlugin.Output);
        naqel.Register(new WebDavPlugin());

        Assert.Empty(naqel.FindTranslationProblems(["ar", "de"]));
    }

    [Fact]
    public async Task A_second_plugin_with_a_kind_of_storage_naqel_has_already_is_refused()
    {
        InstalledPlugin.Install(_temp);
        var again = InstalledPlugin.Install(_temp, "Someone.WebDav");
        var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(again, PluginManifest.FileName)), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        File.WriteAllText(Path.Combine(again, PluginManifest.FileName), JsonSerializer.Serialize(manifest with { Id = "Someone.WebDav" }));

        var set = await InstalledPlugin.Host(_temp).LoadAsync(Token);

        Assert.Equal(Id, Assert.Single(set.Plugins).Manifest.Id);
        Assert.Single(set.StorageKinds);
        var failure = Assert.Single(set.Failures);
        Assert.Equal("Someone.WebDav", failure.Manifest?.Id);
        Assert.Equal("webdav is already provided by WebDAV", failure.Problem.Message);
    }
}
