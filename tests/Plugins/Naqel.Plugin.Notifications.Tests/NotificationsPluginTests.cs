using System.Net;
using System.Text.Json;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Plugin.Notifications.Tests;

/// <summary>
/// The notifications plugin: loaded from its build output as the host loads it, and what it sends to ntfy, Gotify and a
/// webhook when a transfer completes or fails, through a fake handler.
/// </summary>
public sealed class NotificationsPluginTests : IDisposable
{
    private const string Id = "Naqel.Plugin.Notifications";

    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "notifications-plugin");

    private static readonly DateTimeOffset Time = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelNotificationsPluginTests", Guid.NewGuid().ToString("N"));
    private readonly Settings _settings = new();
    private readonly Localizer _localizer = new();
    private readonly Services _services = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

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

    private async Task<LoadedPlugin> LoadAsync()
    {
        var directory = Path.Combine(_temp, "plugins", "notifications");
        foreach (var file in Directory.GetFiles(Output, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(directory, Path.GetRelativePath(Output, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        var set = await new PluginHost(new PluginHostOptions { PluginsDirectory = Path.Combine(_temp, "plugins"), DataDirectory = Path.Combine(_temp, "data") }).LoadAsync(Token);
        Assert.Empty(set.Failures);
        return Assert.Single(set.Plugins);
    }

    private Notifier Notifier() => new(_services.Client, _settings, _localizer);

    private static JobInfo Job(JobError? error = null) => new()
    {
        Id = "job-1",
        Reference = new Uri("https://example.com/files/Gro%C3%9Fe%20Datei.iso"),
        Destination = new Uri("location://downloads/"),
        Engine = "http",
        State = error == null ? JobState.Completed : JobState.Failed,
        Error = error
    };

    private static JobEvent Completed() => new(JobEventKind.Completed, Job(), Time);

    private static JobEvent Failed() =>
        new(JobEventKind.Failed, Job(new JobError(TransferErrorKind.NotFound, "The server has no such file", IsTransient: false)), Time);

    [Fact]
    public async Task It_loads_with_its_settings_and_an_observer_and_is_translated()
    {
        var plugin = await LoadAsync();

        Assert.Equal(Id, plugin.Manifest.Id);
        Assert.Equal(["completed", "failed", "ntfyUrl", "ntfyToken", "gotifyUrl", "gotifyToken", "webhookUrl"], plugin.SettingDefinitions.Select(setting => setting.Key));
        // Both kinds are on until turned off, and the tokens are kept as secrets
        Assert.Equal(["true", "true"], plugin.SettingDefinitions.Take(2).Select(setting => setting.Default));
        Assert.Equal(SettingKind.Secret, plugin.SettingDefinitions.Single(setting => setting.Key == "ntfyToken").Kind);
        Assert.Equal(SettingKind.Secret, plugin.SettingDefinitions.Single(setting => setting.Key == "gotifyToken").Kind);
        Assert.Single(plugin.Registrations.Observers);
        Naqel.Manager.Tests.Fakes.PluginTranslationAssert.Complete(plugin, ["ar", "de"],
            [("completed.title", "Transfer completed"), ("failed.title", "Transfer failed"), ("failed.message", "{name}: {reason}")]);
    }

    [Fact]
    public async Task Ntfy_gets_a_completed_transfer_as_json_to_its_server_with_the_topic_and_the_token()
    {
        _settings["ntfyUrl"] = " https://ntfy.example.com/naqel/downloads ";
        _settings["ntfyToken"] = "tk_secret";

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
    public async Task Gotify_gets_a_failed_transfer_with_its_reason_and_the_apps_token()
    {
        _settings["gotifyUrl"] = "https://gotify.example.com/";
        _settings["gotifyToken"] = "app-token";

        await Notifier().OnEventAsync(Failed(), Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal("https://gotify.example.com/message", request.Uri.AbsoluteUri);
        Assert.Equal("app-token", request.GotifyKey);
        Assert.Equal("Transfer failed", request.Body.GetProperty("title").GetString());
        Assert.Equal("Große Datei.iso: The server has no such file", request.Body.GetProperty("message").GetString());
        Assert.Equal(8, request.Body.GetProperty("priority").GetInt32());
    }

    [Fact]
    public async Task It_speaks_naqels_language_through_its_localizer()
    {
        _settings["gotifyUrl"] = "https://gotify.example.com/";
        _localizer.Messages["failed.title"] = "Übertragung fehlgeschlagen";
        _localizer.Messages["failed.message"] = "{name} – {reason}";

        await Notifier().OnEventAsync(Failed(), Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal("Übertragung fehlgeschlagen", request.Body.GetProperty("title").GetString());
        Assert.Equal("Große Datei.iso – The server has no such file", request.Body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task A_webhook_gets_the_event_and_the_transfer()
    {
        _settings["webhookUrl"] = "http://hooks.example.com/naqel?secret=1";

        await Notifier().OnEventAsync(Failed(), Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal("http://hooks.example.com/naqel?secret=1", request.Uri.AbsoluteUri);
        Assert.Equal("failed", request.Body.GetProperty("event").GetString());
        Assert.Equal(Time, request.Body.GetProperty("time").GetDateTimeOffset());
        var transfer = request.Body.GetProperty("transfer");
        Assert.Equal(("job-1", "Große Datei.iso", "http", "Failed"),
            (transfer.GetProperty("id").GetString(), transfer.GetProperty("name").GetString(), transfer.GetProperty("engine").GetString(), transfer.GetProperty("state").GetString()));
        Assert.Equal("NotFound", transfer.GetProperty("error").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task It_tells_only_of_what_its_settings_want_read_anew_for_each_transfer()
    {
        var notifier = Notifier();
        await notifier.OnEventAsync(Completed(), Token);
        Assert.Empty(_services.Requests);

        _settings["webhookUrl"] = "https://hooks.example.com/";
        await notifier.OnEventAsync(new JobEvent(JobEventKind.Started, Job(), Time), Token);
        await notifier.OnEventAsync(new JobEvent(JobEventKind.StateChanged, Job(), Time), Token);
        Assert.Empty(_services.Requests);

        _settings["completed"] = "false";
        await notifier.OnEventAsync(Completed(), Token);
        await notifier.OnEventAsync(Failed(), Token);
        Assert.Equal(["failed"], _services.Requests.Select(request => request.Body.GetProperty("event").GetString()));

        _settings["failed"] = "false";
        await notifier.OnEventAsync(Failed(), Token);
        Assert.Single(_services.Requests);
    }

    [Fact]
    public async Task A_service_that_fails_doesnt_keep_the_others_from_being_told_and_says_why()
    {
        _settings["ntfyUrl"] = "https://ntfy.example.com/downloads";
        _settings["gotifyUrl"] = "https://gotify.example.com";
        _settings["webhookUrl"] = "ftp://hooks.example.com/";
        _services.Refuse("ntfy.example.com", HttpStatusCode.Forbidden);

        var failure = await Assert.ThrowsAsync<AggregateException>(() => Notifier().OnEventAsync(Completed(), Token));

        Assert.Equal(["ntfy.example.com", "gotify.example.com"], _services.Requests.Select(request => request.Uri.Host));
        Assert.Equal(
            ["ntfy answered 403 Forbidden", "The webhook's URL ftp://hooks.example.com/ isn't an http or https URL"],
            failure.InnerExceptions.Select(exception => exception.Message).Order());
    }

    [Fact]
    public async Task A_topic_url_without_a_topic_is_refused()
    {
        _settings["ntfyUrl"] = "https://ntfy.sh/";

        var failure = await Assert.ThrowsAsync<ArgumentException>(() => Notifier().OnEventAsync(Completed(), Token));

        Assert.Empty(_services.Requests);
        Assert.Equal("The ntfy topic's URL https://ntfy.sh/ names no topic", failure.Message);
    }

    [Fact]
    public void A_transfer_is_named_as_the_web_ui_names_it()
    {
        Assert.Equal("Große Datei.iso", Notifications.Notifier.NameOf(Job()));
        Assert.Equal("one.txt", Notifications.Notifier.NameOf(Job() with { Progress = new JobSnapshot { Files = [new JobFile("a/one.txt", "one.txt", 1, 1, true)] } }));
        Assert.Equal("example.com", Notifications.Notifier.NameOf(Job() with { Reference = new Uri("https://example.com/") }));
        Assert.Equal("folder", Notifications.Notifier.NameOf(Job() with { Reference = new Uri("location://downloads/folder/") }));
    }

    private sealed class Settings : IPluginSettings
    {
        private readonly Dictionary<string, string> _values = new() { ["completed"] = "true", ["failed"] = "true" };

        public event Action<string>? Changed;

        public string this[string key]
        {
            set
            {
                _values[key] = value;
                Changed?.Invoke(key);
            }
        }

        public string? GetValue(string key) => _values.GetValueOrDefault(key);
    }

    // Its messages by key, or the English, with each {argument} put in
    private sealed class Localizer : IPluginLocalizer
    {
        public Dictionary<string, string> Messages { get; } = [];

        public string Format(string key, string english, IReadOnlyDictionary<string, object?>? arguments = null) =>
            (arguments ?? new Dictionary<string, object?>()).Aggregate(Messages.GetValueOrDefault(key, english),
                (text, argument) => text.Replace($"{{{argument.Key}}}", argument.Value?.ToString(), StringComparison.Ordinal));
    }

    private sealed record Request(HttpMethod Method, Uri Uri, string? Authorization, string? GotifyKey, JsonElement Body);

    private sealed class Services : HttpMessageHandler
    {
        private readonly Dictionary<string, HttpStatusCode> _refused = [];

        public Services() => Client = new HttpClient(this, disposeHandler: false);

        public HttpClient Client { get; }

        public List<Request> Requests { get; } = [];

        public void Refuse(string host, HttpStatusCode status) => _refused[host] = status;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement.Clone();
            Assert.Equal("application/json", request.Content.Headers.ContentType?.MediaType);
            Requests.Add(new Request(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("X-Gotify-Key", out var keys) ? keys.Single() : null, body));
            return new HttpResponseMessage(_refused.GetValueOrDefault(request.RequestUri!.Host, HttpStatusCode.OK));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Client.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
