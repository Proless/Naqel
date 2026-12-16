using System.Net;
using Naqel.Plugins;
using static Naqel.Plugin.Notifications.Tests.NotificationFakes;

namespace Naqel.Plugin.Gotify.Tests;

/// <summary>
/// Gotify as a plugin: loaded from its build output, with its own settings, and what it sends to a server.
/// </summary>
public sealed class GotifyPluginTests : IDisposable
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "gotify-plugin");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelGotifyPluginTests", Guid.NewGuid().ToString("N"));
    private readonly Settings _settings = new();
    private readonly Localizer _localizer = new();
    private readonly Services _services = new();

    public void Dispose()
    {
        _services.Dispose();
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A loaded plugin's assembly stays open until the process ends
        }
    }

    private GotifyNotifier Notifier() => new(_services.Client, _settings, _localizer);

    [Fact]
    public async Task It_loads_with_its_own_settings_and_an_observer_and_is_translated()
    {
        var plugin = await LoadAsync(Output, _temp);

        Assert.Equal(("Naqel.Plugin.Gotify", "Gotify"), (plugin.Manifest.Id, plugin.Manifest.Name));
        Assert.Equal(["url", "token", "completed", "failed"], plugin.SettingDefinitions.Select(setting => setting.Key));
        Assert.Equal(SettingKind.Secret, plugin.SettingDefinitions[1].Kind);
        Assert.Single(plugin.Registrations.Observers);
        HasATestAndChecksItsUrl(plugin);
        Naqel.Manager.Tests.Fakes.PluginTranslationAssert.Complete(plugin, ["ar", "de"], UrlMessages);
    }

    [Fact]
    public async Task A_test_notification_goes_with_the_settings_typed_and_needs_a_server()
    {
        _settings["url"] = "https://kept.example.com";

        var sent = await Notifier().SendTestAsync(new Dictionary<string, string> { ["url"] = "https://gotify.example.com", ["token"] = "typed-token" }, Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal(("https://gotify.example.com/message", "typed-token"), (request.Uri.AbsoluteUri, request.GotifyKey));
        Assert.Equal(("Test from Naqel", "Notifications of your transfers arrive here."), (request.Body.GetProperty("title").GetString(), request.Body.GetProperty("message").GetString()));
        Assert.Equal("Test notification sent", sent);
        Assert.Equal("Enter where to send notifications first.",
            (await Assert.ThrowsAsync<ArgumentException>(() => Notifier().SendTestAsync(new Dictionary<string, string> { ["token"] = "typed-token" }, Token))).Message);
        _services.Answer = HttpStatusCode.Unauthorized;
        Assert.Equal("Gotify answered 401 Unauthorized",
            (await Assert.ThrowsAsync<HttpRequestException>(() => Notifier().SendTestAsync(new Dictionary<string, string> { ["url"] = "https://gotify.example.com" }, Token))).Message);
    }

    [Fact]
    public async Task A_failed_transfer_goes_to_the_message_api_with_the_apps_token_and_why()
    {
        _settings["url"] = "https://gotify.example.com/";
        _settings["token"] = "app-token";

        await Notifier().OnEventAsync(Failed(), Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal((HttpMethod.Post, "https://gotify.example.com/message"), (request.Method, request.Uri.AbsoluteUri));
        Assert.Equal("app-token", request.GotifyKey);
        Assert.Equal("Transfer failed", request.Body.GetProperty("title").GetString());
        Assert.Equal("Große Datei.iso: The server has no such file", request.Body.GetProperty("message").GetString());
        Assert.Equal(8, request.Body.GetProperty("priority").GetInt32());
    }

    [Fact]
    public async Task A_completed_transfer_is_in_naqels_language_on_a_server_under_a_path()
    {
        _settings["url"] = "https://example.com/gotify";
        _localizer.Messages["completed.title"] = "اكتملت عملية النقل";

        await Notifier().OnEventAsync(Completed(), Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal("https://example.com/gotify/message", request.Uri.AbsoluteUri);
        Assert.Equal(("اكتملت عملية النقل", "Große Datei.iso", 5),
            (request.Body.GetProperty("title").GetString(), request.Body.GetProperty("message").GetString(), request.Body.GetProperty("priority").GetInt32()));
    }

    [Fact]
    public Task It_tells_only_of_what_its_settings_want() =>
        TellsOnlyWhatItsSettingsWantAsync(Notifier(), _settings, _services, "https://gotify.example.com");

    [Fact]
    public async Task A_server_that_refuses_is_a_failure_that_says_so()
    {
        _settings["url"] = "https://gotify.example.com";
        _services.Answer = HttpStatusCode.Unauthorized;

        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => Notifier().OnEventAsync(Completed(), Token));

        Assert.Equal("Gotify answered 401 Unauthorized", refused.Message);
    }
}
