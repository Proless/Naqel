using System.Net;
using System.Text.Json;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Plugin.Notifications.Tests;

/// <summary>
/// What the notification plugins' tests share, linked into each: a plugin loaded from its build output as the host
/// loads it, transfers that complete and fail, settings, a localizer, and the services as a fake handler.
/// </summary>
internal static class NotificationFakes
{
    public static readonly DateTimeOffset Time = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    // The messages every notification plugin formats, with their English
    public static readonly (string Key, string English)[] Messages =
    [
        ("completed.title", "Transfer completed"), ("failed.title", "Transfer failed"), ("failed.message", "{name}: {reason}"),
        ("test.title", "Test from Naqel"), ("test.message", "Notifications of your transfers arrive here."), ("test.sent", "Test notification sent"),
        ("notAUrl", "{url} isn't an http or https URL")
    ];

    // Those of a plugin whose URL is one of its settings, which may be missing
    public static readonly (string Key, string English)[] UrlMessages = [.. Messages, ("test.noUrl", "Enter where to send notifications first.")];

    /// <summary>
    /// That a plugin's settings, checked together, refuse a URL that isn't http or https, and that it has a test
    /// action on them that needs one.
    /// </summary>
    public static void HasATestAndChecksItsUrl(LoadedPlugin plugin)
    {
        var test = Assert.Single(plugin.Actions);
        Assert.Equal(("test", "Send a test notification", null), (test.Key, test.Title, test.EntryKind));
        plugin.CheckSettings(new Dictionary<string, string> { ["completed"] = "true" });
        plugin.CheckSettings(new Dictionary<string, string> { ["url"] = "https://example.com/naqel" });
        Assert.Equal("ftp://example.com/naqel isn't an http or https URL",
            Assert.Throws<ArgumentException>(() => plugin.CheckSettings(new Dictionary<string, string> { ["url"] = "ftp://example.com/naqel" })).Message);
    }

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Loads the plugin in <paramref name="output"/>, a folder of its build output, from a copy in <paramref name="temp"/>.</summary>
    public static async Task<LoadedPlugin> LoadAsync(string output, string temp)
    {
        var directory = Path.Combine(temp, "plugins", Path.GetFileName(output));
        foreach (var file in Directory.GetFiles(output, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(directory, Path.GetRelativePath(output, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        var set = await new PluginHost(new PluginHostOptions { PluginsDirectory = Path.Combine(temp, "plugins"), DataDirectory = Path.Combine(temp, "data") }).LoadAsync(Token);
        Assert.Empty(set.Failures);
        return Assert.Single(set.Plugins);
    }

    public static JobInfo Job(JobError? error = null) => new()
    {
        Id = "job-1",
        Reference = new Uri("https://example.com/files/Gro%C3%9Fe%20Datei.iso"),
        Destination = new Uri("location://downloads/"),
        Engine = "http",
        State = error == null ? JobState.Completed : JobState.Failed,
        Error = error
    };

    public static JobEvent Completed() => new(JobEventKind.Completed, Job(), Time);

    public static JobEvent Failed() =>
        new(JobEventKind.Failed, Job(new JobError(TransferErrorKind.NotFound, "The server has no such file", IsTransient: false)), Time);

    /// <summary>
    /// That an observer tells only of what its settings want: completed and failed transfers until each is turned off,
    /// nothing while there's no URL, read anew for each transfer.
    /// </summary>
    public static async Task TellsOnlyWhatItsSettingsWantAsync(IJobObserver observer, Settings settings, Services services, string url)
    {
        settings.Clear("url");
        await observer.OnEventAsync(Completed(), Token);
        Assert.Empty(services.Requests);

        settings["url"] = url;
        await observer.OnEventAsync(new JobEvent(JobEventKind.Started, Job(), Time), Token);
        await observer.OnEventAsync(new JobEvent(JobEventKind.StateChanged, Job(), Time), Token);
        Assert.Empty(services.Requests);

        settings["completed"] = "false";
        await observer.OnEventAsync(Completed(), Token);
        await observer.OnEventAsync(Failed(), Token);
        Assert.Single(services.Requests);

        settings["failed"] = "false";
        await observer.OnEventAsync(Failed(), Token);
        Assert.Single(services.Requests);
    }
}

internal sealed class Settings : IPluginSettings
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

    public void Clear(string key) => _values.Remove(key);

    public string? GetValue(string key) => _values.GetValueOrDefault(key);
}

// Its messages by key, or the English, with each {argument} put in
internal sealed class Localizer : IPluginLocalizer
{
    public Dictionary<string, string> Messages { get; } = [];

    public string Format(string key, string english, IReadOnlyDictionary<string, object?>? arguments = null) =>
        (arguments ?? new Dictionary<string, object?>()).Aggregate(Messages.GetValueOrDefault(key, english),
            (text, argument) => text.Replace($"{{{argument.Key}}}", argument.Value?.ToString(), StringComparison.Ordinal));
}

internal sealed record Request(HttpMethod Method, Uri Uri, string? Authorization, string? GotifyKey, JsonElement Body)
{
    /// <summary>Its headers, by name, as sent.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    /// <summary>Its body, as sent.</summary>
    public string Text { get; init; } = "";
}

// The services, answering OK unless told otherwise
internal sealed class Services : HttpMessageHandler
{
    public Services() => Client = new HttpClient(this, disposeHandler: false);

    public HttpClient Client { get; }

    public List<Request> Requests { get; } = [];

    public HttpStatusCode Answer { get; set; } = HttpStatusCode.OK;

    // An answer of each request's own, for services that answer differently
    public Func<HttpRequestMessage, HttpStatusCode>? AnswerFor { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.Equal(("application/json", "utf-8"), (request.Content!.Headers.ContentType?.MediaType, request.Content.Headers.ContentType?.CharSet));
        // With its length, as some receivers don't read a body sent in chunks
        Assert.NotNull(request.Content.Headers.ContentLength);
        var text = await request.Content.ReadAsStringAsync(cancellationToken);
        var body = JsonDocument.Parse(text).RootElement.Clone();
        var sent = new Request(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("X-Gotify-Key", out var keys) ? keys.Single() : null, body)
        {
            Headers = request.Headers.ToDictionary(header => header.Key, header => string.Join(", ", header.Value), StringComparer.OrdinalIgnoreCase),
            Text = text
        };
        lock (Requests)
        {
            Requests.Add(sent);
        }
        return new HttpResponseMessage(AnswerFor?.Invoke(request) ?? Answer);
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
