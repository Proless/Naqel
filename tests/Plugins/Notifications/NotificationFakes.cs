using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Plugins.Testing;

namespace Naqel.Plugin.Notifications.Tests;

/// <summary>
/// What the notification plugins' tests share, linked into each: a plugin loaded from its build output as the host
/// loads it, transfers that complete and fail, the entries of its list, and the services as a fake handler.
/// </summary>
internal static class NotificationFakes
{
    public static readonly DateTimeOffset Time = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    // The messages every notification plugin formats, with their English
    public static readonly (string Key, string English)[] Messages =
    [
        ("completed.title", "Transfer completed"), ("failed.title", "Transfer failed"), ("failed.message", "{name}: {reason}"),
        ("test.title", "Test from Naqel"), ("test.message", "This is a test notification."), ("test.sent", "Test notification sent"),
        ("notAUrl", "{url} isn't an http or https URL")
    ];

    /// <summary>
    /// That a plugin is a list of <paramref name="kind"/>, with no settings of its own: each entry with a required URL,
    /// a secret token and which transfers to tell of, both until one is turned off, checked so that a URL that isn't
    /// http or https is refused, and with a test action.
    /// </summary>
    public static void IsAListWithATest(LoadedPlugin plugin, string kind)
    {
        Assert.Empty(plugin.SettingDefinitions);
        var entries = Assert.Single(plugin.EntryKinds);
        Assert.Equal(kind, entries.Kind);
        Assert.Equal(["url", "token", "completed", "failed"], entries.Settings.Select(setting => setting.Key));
        Assert.True(entries.Settings[0].Required);
        Assert.Equal(SettingKind.Secret, entries.Settings[1].Kind);
        Assert.Equal(["true", "true"], entries.Settings.Skip(2).Select(setting => setting.Default));
        Assert.Single(plugin.Registrations.Observers);
        var test = Assert.Single(plugin.Actions);
        Assert.Equal(("test", "Send a test notification", kind), (test.Key, test.Title, test.EntryKind));
        Assert.Equal("ftp://example.com/naqel isn't an http or https URL",
            Assert.Throws<ArgumentException>(() => plugin.CheckEntry(kind, new Dictionary<string, string> { ["url"] = "ftp://example.com/naqel" })).Message);
    }

    /// <summary>Adds an entry to the plugin's list.</summary>
    public static void Add(this FakeNaqel naqel, string name, params (string Key, string Value)[] values) =>
        naqel.Entries.Add(naqel.EntryKinds[0].Kind, name, values.ToDictionary());

    /// <summary>What's wrong with its translations, with <see cref="Messages"/> and <paramref name="more"/> of its own.</summary>
    public static IReadOnlyList<string> TranslationProblems(this FakeNaqel naqel, params (string Key, string English)[] more) =>
        naqel.FindTranslationProblems(["ar", "de"], new PluginTexts { Messages = Messages.Concat(more).ToDictionary() });

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Loads the plugin in <paramref name="output"/>, a folder of its build output, from a copy in <paramref name="temp"/>.</summary>
    public static async Task<LoadedPlugin> LoadAsync(string output, string temp)
    {
        // A plugin's folder is named by its id, as its assembly is
        var directory = Path.Combine(temp, "plugins", Path.GetFileNameWithoutExtension(Directory.GetFiles(output, "Naqel.Plugin.*.dll").Single()));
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
    /// That an observer tells each entry only of what it wants: nothing without entries or for another event, and
    /// completed and failed transfers until each is turned off, as the entries are now. <paramref name="url"/> makes an
    /// entry's URL from its name, the first part of its host.
    /// </summary>
    public static async Task TellsEachOnlyWhatItWantsAsync(IJobObserver observer, FakeNaqel naqel, Services services, Func<string, string> url)
    {
        await observer.OnEventAsync(Completed(), Token);
        Assert.Empty(services.Requests);

        naqel.Add("All", ("url", url("all")));
        naqel.Add("Failures", ("url", url("failures")), ("completed", "false"));
        naqel.Add("None", ("url", url("none")), ("completed", "false"), ("failed", "false"));
        await observer.OnEventAsync(new JobEvent(JobEventKind.Started, Job(), Time), Token);
        await observer.OnEventAsync(new JobEvent(JobEventKind.StateChanged, Job(), Time), Token);
        Assert.Empty(services.Requests);

        await observer.OnEventAsync(Completed(), Token);
        Assert.Equal(["all"], services.Requests.Select(request => request.Entry));
        services.Requests.Clear();
        await observer.OnEventAsync(Failed(), Token);
        Assert.Equal(["all", "failures"], services.Requests.Select(request => request.Entry).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// That a plugin, sending as it does for real, follows no redirect: its answer says where the service is now, and nothing,
    /// the entry's key least of all, goes there. <paramref name="values"/> are the entry's besides its URL.
    /// </summary>
    public static async Task FollowsNoRedirectAsync(LoadedPlugin plugin, string path, params (string Key, string Value)[] values)
    {
        using var elsewhere = new TcpListener(IPAddress.Loopback, 0);
        elsewhere.Start();
        using var service = new TcpListener(IPAddress.Loopback, 0);
        service.Start();
        var there = $"http://{elsewhere.LocalEndpoint}/stolen";
        var answering = Task.Run(async () =>
        {
            using var client = await service.AcceptTcpClientAsync(Token);
            var stream = client.GetStream();
            // All of the request, as closing with some of it unread may lose the answer
            var (buffer, request) = (new byte[65536], "");
            while (request.IndexOf("\r\n\r\n", StringComparison.Ordinal) is var head && (head < 0 || !request.EndsWith('}')))
            {
                var read = await stream.ReadAsync(buffer, Token);
                Assert.NotEqual(0, read);
                request += Encoding.UTF8.GetString(buffer, 0, read);
            }
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 307 Temporary Redirect\r\nLocation: {there}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), Token);
        }, Token);
        var settings = values.Append(("url", $"http://{service.LocalEndpoint}{path}")).ToDictionary(value => value.Item1, value => value.Item2);

        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => plugin.RunActionAsync(plugin.Actions[0], settings, Token).WaitAsync(TimeSpan.FromSeconds(20), Token));

        await answering;
        Assert.EndsWith($"responded with 307 Temporary Redirect, as it's at {there} now: change its URL", refused.Message, StringComparison.Ordinal);
        Assert.False(elsewhere.Pending());
    }

    /// <summary>
    /// That an entry that refuses or isn't one fails the event, named, while the others still get it.
    /// </summary>
    public static async Task AFailureNamesItsEntryAndTheOthersStillGetItAsync(IJobObserver observer, FakeNaqel naqel, Services services, Func<string, string> url,
        string refusedFailure)
    {
        naqel.Add("Refusing", ("url", url("refusing")));
        naqel.Add("Broken", ("url", "ftp://example.com/broken"));
        naqel.Add("Taking", ("url", url("taking")));
        services.AnswerFor = request => request.RequestUri!.Host.StartsWith("refusing.", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : HttpStatusCode.OK;

        var failed = await Assert.ThrowsAsync<HttpRequestException>(() => observer.OnEventAsync(Failed(), Token));

        Assert.Equal(refusedFailure, failed.Message);
        Assert.Equal(2, services.Requests.Count);
    }
}

internal sealed record Request(HttpMethod Method, Uri Uri, string? Authorization, string? GotifyKey, JsonElement Body)
{
    /// <summary>Its headers, by name, as sent.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    /// <summary>Its body, as sent.</summary>
    public string Text { get; init; } = "";

    /// <summary>The entry it went to, by the first part of its host, which the tests name after it.</summary>
    public string Entry => Uri.Host.Split('.')[0];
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
