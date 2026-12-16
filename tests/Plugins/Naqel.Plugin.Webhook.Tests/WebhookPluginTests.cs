using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Naqel.Manager;
using Naqel.Plugins;
using static Naqel.Plugin.Notifications.Tests.NotificationFakes;

namespace Naqel.Plugin.Webhook.Tests;

/// <summary>
/// Webhooks as a plugin: loaded from its build output, a list of webhooks each with its own settings, how each signs
/// in, and the JSON it posts.
/// </summary>
public sealed class WebhookPluginTests : IDisposable
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "webhook-plugin");

    // What a webhook gets for a transfer that failed, word for word as src/Plugins/README.md shows it
    private const string FailedPayload = """
        {
          "event": "failed",
          "title": "Transfer failed",
          "message": "Große Datei.iso: The server has no such file",
          "time": "2026-12-16T12:00:00+00:00",
          "webhook": "Home Assistant",
          "transfer": {
            "id": "3f2a9c1e5b7d4e8a9c0b1d2e3f4a5b6c",
            "name": "Große Datei.iso",
            "reference": "https://example.com/files/Gro%C3%9Fe%20Datei.iso",
            "destination": "location://downloads/",
            "engine": "naqel",
            "state": "Failed",
            "error": {
              "kind": "NotFound",
              "message": "The server has no such file"
            }
          }
        }
        """;

    // A test from a webhook's settings, as the plugins' README shows it, at any time
    private const string TestPayload = """
        {
          "event": "test",
          "title": "Test from Naqel",
          "message": "Notifications of your transfers arrive here.",
          "time": "2026-12-16T12:00:00+00:00",
          "webhook": null,
          "transfer": null
        }
        """;

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelWebhookPluginTests", Guid.NewGuid().ToString("N"));
    private readonly Entries _webhooks = new();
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

    private WebhookNotifier Notifier() => new(_services.Client, _webhooks, _localizer, new AppEnvironment("1.2.3"));

    private static PluginEntry Webhook(string name, params (string Key, string Value)[] values) =>
        new(name.ToLowerInvariant(), name, new Dictionary<string, string>(values.Select(value => KeyValuePair.Create(value.Key, value.Value)))
        {
            ["authentication"] = values.FirstOrDefault(value => value.Key == "authentication").Value ?? "none",
            ["completed"] = values.FirstOrDefault(value => value.Key == "completed").Value ?? "true",
            ["failed"] = values.FirstOrDefault(value => value.Key == "failed").Value ?? "true"
        });

    [Fact]
    public async Task It_loads_with_a_list_of_webhooks_and_an_observer_and_is_translated()
    {
        var plugin = await LoadAsync(Output, _temp);

        Assert.Equal(("Naqel.Plugin.Webhook", "Webhook"), (plugin.Manifest.Id, plugin.Manifest.Name));
        Assert.Empty(plugin.SettingDefinitions);
        var kind = Assert.Single(plugin.EntryKinds);
        Assert.Equal("webhook", kind.Kind);
        Assert.Equal(["url", "authentication", "token", "user", "password", "header", "headerValue", "completed", "failed"], kind.Settings.Select(setting => setting.Key));
        Assert.Single(plugin.Registrations.Observers);
        // Each webhook can be tried from its settings
        var test = Assert.Single(plugin.Actions);
        Assert.Equal(("test", "webhook"), (test.Key, test.EntryKind));
        Naqel.Manager.Tests.Fakes.PluginTranslationAssert.Complete(plugin, ["ar", "de"], [.. Messages, ("notAHeader", "{header} can't be a header of the request")]);
    }

    [Fact]
    public async Task A_test_is_posted_with_the_webhooks_settings_typed_as_the_docs_show_it()
    {
        var before = DateTimeOffset.UtcNow;

        var sent = await Notifier().SendTestAsync(new Dictionary<string, string>
        {
            ["url"] = "https://hooks.example.com/naqel",
            ["authentication"] = "header",
            ["header"] = "X-Api-Key",
            ["headerValue"] = "k3y"
        }, Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal("Test notification sent", sent);
        Assert.Equal(("https://hooks.example.com/naqel", "k3y", "test"), (request.Uri.AbsoluteUri, request.Headers["X-Api-Key"], request.Headers["X-Naqel-Event"]));
        var time = request.Body.GetProperty("time").GetDateTimeOffset();
        Assert.InRange(time, before, DateTimeOffset.UtcNow);
        var expected = JsonNode.Parse(TestPayload)!;
        expected["time"] = request.Body.GetProperty("time").GetString();
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(request.Text)), request.Text);

        _services.Answer = System.Net.HttpStatusCode.NotFound;
        Assert.Equal("The webhook answered 404 Not Found",
            (await Assert.ThrowsAsync<HttpRequestException>(() => Notifier().SendTestAsync(new Dictionary<string, string> { ["url"] = "https://hooks.example.com/naqel", ["authentication"] = "none" }, Token))).Message);
    }

    [Fact]
    public async Task A_webhook_is_kept_with_only_what_applies_and_a_url_or_header_that_cant_be_sent_is_refused()
    {
        var plugin = await LoadAsync(Output, _temp);
        var settings = plugin.EntryKinds[0].Settings;

        var values = SettingValues.Resolve(settings, new Dictionary<string, string>
        {
            ["url"] = "https://hooks.example.com/naqel",
            ["authentication"] = "bearer",
            ["token"] = "t0ken",
            ["user"] = "left over from basic",
        });

        Assert.Equal(new Dictionary<string, string>
        {
            ["url"] = "https://hooks.example.com/naqel",
            ["authentication"] = "bearer",
            ["token"] = "t0ken",
            ["completed"] = "true",
            ["failed"] = "true"
        }, values);
        plugin.CheckEntry("webhook", values);
        Assert.Equal("ftp://example.com/ isn't an http or https URL",
            Assert.Throws<ArgumentException>(() => plugin.CheckEntry("webhook", new Dictionary<string, string> { ["url"] = "ftp://example.com/" })).Message);
        Assert.Equal("Content-Type can't be a header of the request",
            Assert.Throws<ArgumentException>(() => plugin.CheckEntry("webhook", new Dictionary<string, string> { ["url"] = "https://example.com/", ["header"] = "Content-Type" })).Message);
        Assert.Throws<ArgumentException>(() => plugin.CheckEntry("webhook", new Dictionary<string, string> { ["url"] = "https://example.com/", ["header"] = "Not a name" }));
    }

    [Fact]
    public async Task A_failed_transfer_is_posted_as_the_docs_show_it()
    {
        _webhooks.Add(Webhook("Home Assistant", ("url", "http://hooks.example.com/naqel?secret=1")));

        await Notifier().OnEventAsync(Failed() with { Job = Failed().Job with { Id = "3f2a9c1e5b7d4e8a9c0b1d2e3f4a5b6c", Engine = "naqel" } }, Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal((HttpMethod.Post, "http://hooks.example.com/naqel?secret=1"), (request.Method, request.Uri.AbsoluteUri));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(FailedPayload), JsonNode.Parse(request.Text)), request.Text);
        // As the docs say, letters beyond ASCII come escaped
        Assert.Contains("\"Gro\\u00DFe Datei.iso\"", request.Text, StringComparison.Ordinal);
        Assert.Equal(("Naqel/1.2.3", "failed"), (request.Headers["User-Agent"], request.Headers["X-Naqel-Event"]));
        Assert.Null(request.Authorization);
    }

    [Fact]
    public async Task Each_webhook_signs_in_its_own_way_and_gets_only_what_it_wants()
    {
        _webhooks.Add(Webhook("Bearer", ("url", "https://one.example.com/"), ("authentication", "bearer"), ("token", "t0ken")));
        _webhooks.Add(Webhook("Basic", ("url", "https://two.example.com/"), ("authentication", "basic"), ("user", "naqel"), ("password", "pässwort")));
        _webhooks.Add(Webhook("Header", ("url", "https://three.example.com/"), ("authentication", "header"), ("header", "X-Api-Key"), ("headerValue", "k3y"),
            ("completed", "false")));

        await Notifier().OnEventAsync(Completed(), Token);
        await Notifier().OnEventAsync(Failed(), Token);

        // Each webhook's requests go at once, so by event, then by webhook
        var requests = _services.Requests.OrderBy(request => request.Body.GetProperty("event").GetString() == "failed").ThenBy(request => request.Uri.Host).ToList();
        var basic = "Basic " + Convert.ToBase64String("naqel:pässwort"u8);
        Assert.Equal(
            [
                ("one.example.com", "completed", "Bearer", "Bearer t0ken", null),
                ("two.example.com", "completed", "Basic", basic, null),
                ("one.example.com", "failed", "Bearer", "Bearer t0ken", null),
                ("three.example.com", "failed", "Header", null, "k3y"),
                ("two.example.com", "failed", "Basic", basic, null)
            ],
            requests.Select(request => (request.Uri.Host, request.Body.GetProperty("event").GetString(), request.Body.GetProperty("webhook").GetString(),
                request.Authorization, request.Headers.GetValueOrDefault("X-Api-Key"))));
    }

    [Fact]
    public async Task A_completed_transfer_is_named_as_the_web_ui_names_it()
    {
        _webhooks.Add(Webhook("Hook", ("url", "https://hooks.example.com/")));
        var notifier = Notifier();

        await notifier.OnEventAsync(Completed(), Token);
        await notifier.OnEventAsync(Completed() with { Job = Job() with { Progress = new JobSnapshot { Files = [new JobFile("a/one.txt", "one.txt", 1, 1, true)] } } }, Token);
        await notifier.OnEventAsync(Completed() with { Job = Job() with { Reference = new Uri("https://example.com/") } }, Token);
        await notifier.OnEventAsync(Completed() with { Job = Job() with { Reference = new Uri("location://downloads/folder/") } }, Token);

        Assert.Equal(["Große Datei.iso", "one.txt", "example.com", "folder"], _services.Requests.Select(request => request.Body.GetProperty("transfer").GetProperty("name").GetString()));
        Assert.All(_services.Requests, request => Assert.Equal(JsonValueKind.Null, request.Body.GetProperty("transfer").GetProperty("error").ValueKind));
    }

    [Fact]
    public async Task Without_webhooks_nothing_is_sent()
    {
        await Notifier().OnEventAsync(Completed(), Token);

        Assert.Empty(_services.Requests);
    }

    [Fact]
    public async Task A_webhook_that_refuses_is_a_failure_that_names_it_and_the_others_still_get_it()
    {
        _webhooks.Add(Webhook("Refusing", ("url", "https://refusing.example.com/")));
        _webhooks.Add(Webhook("Taking", ("url", "https://taking.example.com/")));
        _services.AnswerFor = request => request.RequestUri!.Host == "refusing.example.com" ? HttpStatusCode.InternalServerError : HttpStatusCode.OK;

        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => Notifier().OnEventAsync(Failed(), Token));

        Assert.Equal("The webhook Refusing answered 500 Internal Server Error", refused.Message);
        Assert.Equal(2, _services.Requests.Count);
    }

    // The webhooks as the host would give them
    private sealed class Entries : IPluginEntries
    {
        private readonly List<PluginEntry> _webhooks = [];

        public event Action<string>? Changed;

        public void Add(PluginEntry webhook)
        {
            _webhooks.Add(webhook);
            Changed?.Invoke("webhook");
        }

        public IReadOnlyList<PluginEntry> OfKind(string kind) => kind == "webhook" ? [.. _webhooks] : [];
    }
}
