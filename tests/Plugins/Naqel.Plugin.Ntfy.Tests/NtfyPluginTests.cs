using System.Net;
using static Naqel.Plugin.Notifications.Tests.NotificationFakes;

namespace Naqel.Plugin.Ntfy.Tests;

/// <summary>
/// ntfy as a plugin: loaded from its build output, a list of topics each with its own settings, and what it publishes
/// to each.
/// </summary>
public sealed class NtfyPluginTests : IDisposable
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "ntfy-plugin");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelNtfyPluginTests", Guid.NewGuid().ToString("N"));
    private readonly Entries _topics = new("topic");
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

    private NtfyNotifier Notifier() => new(_services.Client, _topics, _localizer);

    private static string Topic(string name) => $"https://{name}.example.com/downloads";

    [Fact]
    public async Task Its_secret_never_follows_a_redirect() =>
        await FollowsNoRedirectAsync(await LoadAsync(Output, _temp), "/topic", ("token", "tk_secret"));

    [Fact]
    public async Task It_loads_with_a_list_of_topics_and_an_observer_and_is_translated()
    {
        var plugin = await LoadAsync(Output, _temp);

        Assert.Equal(("Naqel.Plugin.Ntfy", "ntfy"), (plugin.Manifest.Id, plugin.Manifest.Name));
        IsAListWithATest(plugin, "topic");
        plugin.CheckEntry("topic", new Dictionary<string, string> { ["url"] = "https://ntfy.sh/downloads" });
        Assert.Equal("https://ntfy.sh/ doesn't contain a topic",
            Assert.Throws<ArgumentException>(() => plugin.CheckEntry("topic", new Dictionary<string, string> { ["url"] = "https://ntfy.sh/" })).Message);
        Naqel.Manager.Tests.Fakes.PluginTranslationAssert.Complete(plugin, ["ar", "de"], [.. Messages, ("noTopic", "{url} doesn't contain a topic")]);
    }

    [Fact]
    public async Task A_test_notification_is_published_with_a_topics_settings_typed()
    {
        var sent = await Notifier().SendTestAsync(new Dictionary<string, string> { ["url"] = "https://ntfy.sh/downloads", ["token"] = "tk_typed" }, Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal(("https://ntfy.sh/", "Bearer tk_typed", "downloads"), (request.Uri.AbsoluteUri, request.Authorization, request.Body.GetProperty("topic").GetString()));
        Assert.Equal(("Test from Naqel", "This is a test notification."), (request.Body.GetProperty("title").GetString(), request.Body.GetProperty("message").GetString()));
        Assert.Equal("Test notification sent", sent);
        Assert.Equal("https://ntfy.sh/ doesn't contain a topic",
            (await Assert.ThrowsAsync<ArgumentException>(() => Notifier().SendTestAsync(new Dictionary<string, string> { ["url"] = "https://ntfy.sh/" }, Token))).Message);
        _services.Answer = HttpStatusCode.Forbidden;
        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => Notifier().SendTestAsync(new Dictionary<string, string> { ["url"] = "https://ntfy.sh/downloads" }, Token));
        Assert.Equal(("ntfy responded with 403 Forbidden", HttpStatusCode.Forbidden), (refused.Message, refused.StatusCode));
    }

    [Fact]
    public async Task A_completed_transfer_is_published_as_json_to_each_topics_server_with_its_token()
    {
        _topics.Add(Entry("Phone", ("url", " https://ntfy.example.com/naqel/downloads "), ("token", "tk_secret")));
        _topics.Add(Entry("Public", ("url", "https://ntfy.sh/naqel-public")));

        await Notifier().OnEventAsync(Completed(), Token);

        var requests = _services.Requests.OrderBy(request => request.Uri.Host, StringComparer.Ordinal).ToList();
        Assert.Equal(
            [("https://ntfy.example.com/naqel/", "Bearer tk_secret", "downloads"), ("https://ntfy.sh/", null, "naqel-public")],
            requests.Select(request => (request.Uri.AbsoluteUri, request.Authorization, request.Body.GetProperty("topic").GetString())));
        Assert.All(requests, request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(("Transfer completed", "Große Datei.iso"), (request.Body.GetProperty("title").GetString(), request.Body.GetProperty("message").GetString()));
            Assert.Equal("white_check_mark", request.Body.GetProperty("tags")[0].GetString());
        });
    }

    [Fact]
    public async Task A_failed_transfer_says_why_in_naqels_language()
    {
        _topics.Add(Entry("Downloads", ("url", "https://ntfy.sh/downloads")));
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
    public Task Each_topic_is_told_only_of_what_it_wants() =>
        TellsEachOnlyWhatItWantsAsync(Notifier(), _topics, _services, Topic);

    [Fact]
    public Task A_topic_that_refuses_or_isnt_one_is_a_failure_that_names_it_and_the_others_still_get_it() =>
        AFailureNamesItsEntryAndTheOthersStillGetItAsync(Notifier(), _topics, _services, Topic,
            "The ntfy topic Refusing responded with 403 Forbidden; The ntfy topic Broken can't be sent: ftp://example.com/broken isn't an http or https URL");
}
