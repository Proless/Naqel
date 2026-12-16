using System.Net;
using System.Text.Json;
using Naqel.Plugins;
using static Naqel.Plugin.Notifications.Tests.NotificationFakes;

namespace Naqel.Plugin.Webhook.Tests;

/// <summary>
/// A webhook as a plugin: loaded from its build output, with its own settings, and the JSON it posts.
/// </summary>
public sealed class WebhookPluginTests : IDisposable
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "webhook-plugin");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelWebhookPluginTests", Guid.NewGuid().ToString("N"));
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

    private WebhookNotifier Notifier() => new(_services.Client, _settings, _localizer);

    [Fact]
    public async Task It_loads_with_its_own_settings_and_an_observer_and_is_translated()
    {
        var plugin = await LoadAsync(Output, _temp);

        Assert.Equal(("Naqel.Plugin.Webhook", "Webhook"), (plugin.Manifest.Id, plugin.Manifest.Name));
        Assert.Equal(["url", "completed", "failed"], plugin.SettingDefinitions.Select(setting => setting.Key));
        Assert.Single(plugin.Registrations.Observers);
        Naqel.Manager.Tests.Fakes.PluginTranslationAssert.Complete(plugin, ["ar", "de"], Messages);
    }

    [Fact]
    public async Task A_failed_transfer_is_posted_with_the_event_and_the_transfer()
    {
        _settings["url"] = "http://hooks.example.com/naqel?secret=1";

        await Notifier().OnEventAsync(Failed(), Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal((HttpMethod.Post, "http://hooks.example.com/naqel?secret=1"), (request.Method, request.Uri.AbsoluteUri));
        Assert.Equal("failed", request.Body.GetProperty("event").GetString());
        Assert.Equal("Transfer failed", request.Body.GetProperty("title").GetString());
        Assert.Equal(Time, request.Body.GetProperty("time").GetDateTimeOffset());
        var transfer = request.Body.GetProperty("transfer");
        Assert.Equal(("job-1", "Große Datei.iso", "https://example.com/files/Gro%C3%9Fe%20Datei.iso", "http", "Failed"),
            (transfer.GetProperty("id").GetString(), transfer.GetProperty("name").GetString(), transfer.GetProperty("reference").GetString(),
             transfer.GetProperty("engine").GetString(), transfer.GetProperty("state").GetString()));
        Assert.Equal(("NotFound", "The server has no such file"),
            (transfer.GetProperty("error").GetProperty("kind").GetString(), transfer.GetProperty("error").GetProperty("message").GetString()));
    }

    [Fact]
    public async Task A_completed_transfer_is_named_as_the_web_ui_names_it()
    {
        _settings["url"] = "https://hooks.example.com/";
        var notifier = Notifier();

        await notifier.OnEventAsync(Completed(), Token);
        await notifier.OnEventAsync(Completed() with { Job = Job() with { Progress = new JobSnapshot { Files = [new JobFile("a/one.txt", "one.txt", 1, 1, true)] } } }, Token);
        await notifier.OnEventAsync(Completed() with { Job = Job() with { Reference = new Uri("https://example.com/") } }, Token);
        await notifier.OnEventAsync(Completed() with { Job = Job() with { Reference = new Uri("location://downloads/folder/") } }, Token);

        Assert.Equal(["Große Datei.iso", "one.txt", "example.com", "folder"], _services.Requests.Select(request => request.Body.GetProperty("transfer").GetProperty("name").GetString()));
        Assert.All(_services.Requests, request => Assert.Equal(JsonValueKind.Null, request.Body.GetProperty("transfer").GetProperty("error").ValueKind));
    }

    [Fact]
    public Task It_tells_only_of_what_its_settings_want() =>
        TellsOnlyWhatItsSettingsWantAsync(Notifier(), _settings, _services, "https://hooks.example.com/");

    [Fact]
    public async Task A_url_that_refuses_is_a_failure_that_says_so()
    {
        _settings["url"] = "https://hooks.example.com/";
        _services.Answer = HttpStatusCode.InternalServerError;

        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => Notifier().OnEventAsync(Failed(), Token));

        Assert.Equal("The webhook answered 500 Internal Server Error", refused.Message);
    }
}
