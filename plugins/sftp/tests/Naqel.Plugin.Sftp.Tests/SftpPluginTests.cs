using System.Net;
using System.Net.Sockets;
using Naqel.Plugins;
using Naqel.Plugins.Testing;

namespace Naqel.Plugin.Sftp.Tests;

/// <summary>
/// Naqel.Sftp as a plugin: its build output loads as an installed plugin with SFTP as a kind of storage, makes a
/// location's storage from its settings, learns a server's host key before a location without one is kept, and is
/// translated.
/// </summary>
public sealed class SftpPluginTests : IDisposable
{
    private const string Id = "Naqel.Plugin.Sftp";

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelSftpPluginTests", Guid.NewGuid().ToString("N"));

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
    public async Task It_brings_sftp_as_a_kind_of_storage_made_from_a_locations_settings()
    {
        InstalledPlugin.Install(_temp);

        var set = await InstalledPlugin.Host(_temp).LoadAsync(Token);

        Assert.Empty(set.Failures);
        var kind = Assert.Single(set.StorageKinds);
        Assert.Equal(("sftp", "SFTP"), (kind.Kind, kind.Title));
        Assert.Equal(["host", "port", "user", "password", "privateKey", "passphrase", "folder", "hostKey"], kind.Settings.Select(setting => setting.Key));
        // The password, the key and its passphrase are kept as secrets, as a location's secrets are, the key in a field of several lines
        Assert.Equal(["password", "privateKey", "passphrase"], kind.Settings.Where(setting => setting.Kind == SettingKind.Secret).Select(setting => setting.Key));
        // Those that say which server it is, for which the secrets are kept
        Assert.Equal(["host", "port"], kind.Settings.Where(setting => setting.IsAddress).Select(setting => setting.Key));
        Assert.Equal(["privateKey"], kind.Settings.Where(setting => setting.Multiline).Select(setting => setting.Key));
        var storage = kind.Create(new Dictionary<string, string> { ["host"] = "nas.local", ["port"] = "2222", ["user"] = "me", ["password"] = "secret", ["folder"] = " /srv/media " });
        Assert.Equal("/srv/media", ((dynamic)storage.GetType().GetProperty("Options")!.GetValue(storage)!).Folder);
        Assert.Throws<ArgumentException>(() => kind.Create(new Dictionary<string, string> { ["host"] = "nas.local", ["port"] = "ssh", ["user"] = "me", ["password"] = "secret" }));
        Assert.Throws<ArgumentException>(() => kind.Create(new Dictionary<string, string> { ["host"] = "nas.local", ["user"] = "me" }));
    }

    [Fact]
    public async Task A_location_keeps_the_host_key_given_and_without_one_asks_the_server_for_it()
    {
        InstalledPlugin.Install(_temp);
        var kind = Assert.Single((await InstalledPlugin.Host(_temp).LoadAsync(Token)).StorageKinds);
        var settings = new Dictionary<string, string> { ["host"] = "127.0.0.1", ["user"] = "me", ["password"] = "secret", ["hostKey"] = "SHA256:abc" };
        // Nothing listens there, so only a location with its host key can be kept
        using var nobody = new TcpListener(IPAddress.Loopback, 0);
        nobody.Start();
        settings["port"] = ((IPEndPoint)nobody.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        nobody.Stop();

        Assert.NotNull(kind.Prepare);
        Assert.Equal(settings, await kind.Prepare(settings, Token));
        settings.Remove("hostKey");
        var failure = await Assert.ThrowsAsync<ArgumentException>(() => kind.Prepare(settings, Token));
        Assert.StartsWith("Couldn't retrieve the server's host key: ", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_translates_everything_it_says_into_arabic_and_german()
    {
        await using var naqel = new FakeNaqel(InstalledPlugin.Output);
        naqel.Register(new SftpPlugin());

        Assert.Empty(naqel.FindTranslationProblems(["ar", "de"]));
    }
}
