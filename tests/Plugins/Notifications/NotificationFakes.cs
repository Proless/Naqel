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
        [("completed.title", "Transfer completed"), ("failed.title", "Transfer failed"), ("failed.message", "{name}: {reason}")];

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

internal sealed record Request(HttpMethod Method, Uri Uri, string? Authorization, string? GotifyKey, JsonElement Body);

// The services, answering OK unless told otherwise
internal sealed class Services : HttpMessageHandler
{
    public Services() => Client = new HttpClient(this, disposeHandler: false);

    public HttpClient Client { get; }

    public List<Request> Requests { get; } = [];

    public HttpStatusCode Answer { get; set; } = HttpStatusCode.OK;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.Equal("application/json", request.Content!.Headers.ContentType?.MediaType);
        var body = JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken)).RootElement.Clone();
        Requests.Add(new Request(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("X-Gotify-Key", out var keys) ? keys.Single() : null, body));
        return new HttpResponseMessage(Answer);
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
