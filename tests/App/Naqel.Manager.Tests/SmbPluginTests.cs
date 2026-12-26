using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// Naqel.Smb as a plugin: its build output loads as an installed plugin with SMB as a kind of storage, makes a location's
/// storage from its settings, carries SMBLibrary's licence, and is translated.
/// </summary>
public sealed class SmbPluginTests : IDisposable
{
    private const string Id = "Naqel.Plugin.Smb";

    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "smb-plugin");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelSmbPluginTests", Guid.NewGuid().ToString("N"));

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

    private string Install(string folder)
    {
        var directory = Path.Combine(_temp, "plugins", folder);
        foreach (var file in Directory.GetFiles(Output, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(directory, Path.GetRelativePath(Output, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        return directory;
    }

    private Task<PluginSet> LoadAsync() =>
        new PluginHost(new PluginHostOptions { PluginsDirectory = Path.Combine(_temp, "plugins"), DataDirectory = Path.Combine(_temp, "data") }).LoadAsync(Token);

    [Fact]
    public async Task It_brings_smb_as_a_kind_of_storage_made_from_a_locations_settings()
    {
        Install("smb");

        var set = await LoadAsync();

        Assert.Empty(set.Failures);
        var kind = Assert.Single(set.StorageKinds);
        Assert.Equal(("smb", "SMB"), (kind.Kind, kind.Title));
        Assert.Equal(["host", "share", "folder", "user", "password", "domain", "port"], kind.Settings.Select(setting => setting.Key));
        Assert.Equal(["password"], kind.Settings.Where(setting => setting.Kind == SettingKind.Secret).Select(setting => setting.Key));
        Assert.Equal(["host", "share", "user", "password"], kind.Settings.Where(setting => setting.Required).Select(setting => setting.Key));
        var settings = new Dictionary<string, string> { ["host"] = "nas.local", ["share"] = "media", ["folder"] = "films/new", ["user"] = "me", ["password"] = "secret", ["domain"] = "HOME" };
        dynamic options = kind.Create(settings) is var storage ? storage.GetType().GetProperty("Options")!.GetValue(storage)! : null!;
        Assert.Equal(("nas.local", "media", "films/new", "me", "secret", "HOME", 445), ((string)options.Host, (string)options.Share, (string)options.Folder, (string)options.User, (string)options.Password, (string)options.Domain, (int)options.Port));
        Assert.Throws<ArgumentException>(() => kind.Create(new Dictionary<string, string>(settings) { ["port"] = "smb" }));
        Assert.Throws<ArgumentException>(() => kind.Create(new Dictionary<string, string>(settings) { ["share"] = "media/films" }));
    }

    [Fact]
    public void It_carries_smblibrary_with_its_licence()
    {
        Assert.True(File.Exists(Path.Combine(Output, "SMBLibrary.dll")));
        Assert.All(["README.md", "LGPL-3.0.txt", "GPL-3.0.txt"], file => Assert.True(File.Exists(Path.Combine(Output, "licenses", file)), file));
    }

    [Fact]
    public async Task It_translates_everything_it_says_into_arabic_and_german()
    {
        Install("smb");

        var set = await LoadAsync();

        Fakes.PluginTranslationAssert.Complete(set.Plugins.Single(plugin => plugin.Manifest.Id == Id), ["ar", "de"]);
    }
}
