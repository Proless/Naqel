using System.Net;
using Naqel.Plugins;
using static Naqel.Plugin.Notifications.Tests.NotificationFakes;

namespace Naqel.Plugin.Ntfy.Tests;

/// <summary>
/// ntfy as a plugin: loaded from its build output, with its own settings, and what it publishes to a topic.
/// </summary>
public sealed class NtfyPluginTests : IDisposable
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "ntfy-plugin");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelNtfyPluginTests", Guid.NewGuid().ToString("N"));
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

    private NtfyNotifier Notifier() => new(_services.Client, _settings, _localizer);

    [Fact]
    public async Task It_loads_with_its_own_settings_and_an_observer_and_is_translated()
    {
        var plugin = await LoadAsync(Output, _temp);

        Assert.Equal(("Naqel.Plugin.Ntfy", "ntfy"), (plugin.Manifest.Id, plugin.Manifest.Name));
        Assert.Equal(["url", "token", "completed", "failed"], plugin.SettingDefinitions.Select(setting => setting.Key));
        Assert.Equal(SettingKind.Secret, plugin.SettingDefinitions[1].Kind);
        Assert.Equal(["true", "true"], plugin.SettingDefinitions.Skip(2).Select(setting => setting.Default));
        Assert.Single(plugin.Registrations.Observers);
        HasATestAndChecksItsUrl(plugin);
        Assert.Equal("https://ntfy.sh/ names no topic",
            Assert.Throws<ArgumentException>(() => plugin.CheckSettings(new Dictionary<string, string> { ["url"] = "https://ntfy.sh/" })).Message);
        Naqel.Manager.Tests.Fakes.PluginTranslationAssert.Complete(plugin, ["ar", "de"], [.. UrlMessages, ("noTopic", "{url} names no topic")]);
    }

    [Fact]
    public async Task A_test_notification_is_published_with_the_settings_typed_and_needs_a_topic()
    {
        _settings["url"] = "https://kept.example.com/kept";

        var sent = await Notifier().SendTestAsync(new Dictionary<string, string> { ["url"] = "https://ntfy.sh/downloads", ["token"] = "tk_typed" }, Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal(("https://ntfy.sh/", "Bearer tk_typed", "downloads"), (request.Uri.AbsoluteUri, request.Authorization, request.Body.GetProperty("topic").GetString()));
        Assert.Equal(("Test from Naqel", "Notifications of your transfers arrive here."), (request.Body.GetProperty("title").GetString(), request.Body.GetProperty("message").GetString()));
        Assert.Equal("Test notification sent", sent);
        Assert.Equal("Enter where to send notifications first.",
            (await Assert.ThrowsAsync<ArgumentException>(() => Notifier().SendTestAsync(new Dictionary<string, string>(), Token))).Message);
    }

    [Fact]
    public async Task A_completed_transfer_is_published_as_json_to_the_topics_server_with_the_token()
    {
        _settings["url"] = " https://ntfy.example.com/naqel/downloads ";
        _settings["token"] = "tk_secret";

        await Notifier().OnEventAsync(Completed(), Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal((HttpMethod.Post, "https://ntfy.example.com/naqel/"), (request.Method, request.Uri.AbsoluteUri));
        Assert.Equal("Bearer tk_secret", request.Authorization);
        Assert.Equal("downloads", request.Body.GetProperty("topic").GetString());
        Assert.Equal("Transfer completed", request.Body.GetProperty("title").GetString());
        Assert.Equal("Große Datei.iso", request.Body.GetProperty("message").GetString());
        Assert.Equal("white_check_mark", request.Body.GetProperty("tags")[0].GetString());
    }

    [Fact]
    public async Task A_failed_transfer_says_why_in_naqels_language()
    {
        _settings["url"] = "https://ntfy.sh/downloads";
        _localizer.Messages["failed.title"] = "Übertragung fehlgeschlagen";
        _localizer.Messages["failed.message"] = "{name} – {reason}";

        await Notifier().OnEventAsync(Failed(), Token);

        var request = Assert.Single(_services.Requests);
        Assert.Null(request.Authorization);
        Assert.Equal("Übertragung fehlgeschlagen", request.Body.GetProperty("title").GetString());
        Assert.Equal("Große Datei.iso – The server has no such file", request.Body.GetProperty("message").GetString());
        Assert.Equal(4, request.Body.GetProperty("priority").GetInt32());
    }

    [Fact]
    public Task It_tells_only_of_what_its_settings_want() =>
        TellsOnlyWhatItsSettingsWantAsync(Notifier(), _settings, _services, "https://ntfy.sh/downloads");

    [Fact]
    public async Task A_url_that_isnt_a_topic_or_a_topic_that_refuses_is_a_failure_that_says_so()
    {
        _settings["url"] = "ftp://ntfy.sh/downloads";
        Assert.Equal("ftp://ntfy.sh/downloads isn't an http or https URL", (await Assert.ThrowsAsync<ArgumentException>(() => Notifier().OnEventAsync(Completed(), Token))).Message);
        _settings["url"] = "https://ntfy.sh/";
        Assert.Equal("https://ntfy.sh/ names no topic", (await Assert.ThrowsAsync<ArgumentException>(() => Notifier().OnEventAsync(Completed(), Token))).Message);
        Assert.Empty(_services.Requests);

        _settings["url"] = "https://ntfy.sh/downloads";
        _services.Answer = HttpStatusCode.Forbidden;
        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => Notifier().OnEventAsync(Completed(), Token));
        Assert.Equal(("ntfy answered 403 Forbidden", HttpStatusCode.Forbidden), (refused.Message, refused.StatusCode));
    }
}
