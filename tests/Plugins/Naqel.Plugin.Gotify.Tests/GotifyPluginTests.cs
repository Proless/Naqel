using System.Net;
using static Naqel.Plugin.Notifications.Tests.NotificationFakes;

namespace Naqel.Plugin.Gotify.Tests;

/// <summary>
/// Gotify as a plugin: loaded from its build output, a list of Gotify servers each with its own settings, and what it
/// sends to each.
/// </summary>
public sealed class GotifyPluginTests : IDisposable
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "gotify-plugin");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelGotifyPluginTests", Guid.NewGuid().ToString("N"));
    private readonly Entries _servers = new("server");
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

    private GotifyNotifier Notifier() => new(_services.Client, _servers, _localizer);

    private static string Server(string name) => $"https://{name}.example.com";

    [Fact]
    public async Task It_loads_with_a_list_of_servers_and_an_observer_and_is_translated()
    {
        var plugin = await LoadAsync(Output, _temp);

        Assert.Equal(("Naqel.Plugin.Gotify", "Gotify"), (plugin.Manifest.Id, plugin.Manifest.Name));
        IsAListWithATest(plugin, "server");
        // Gotify takes no message without an app's token
        Assert.True(plugin.EntryKinds[0].Settings[1].Required);
        plugin.CheckEntry("server", new Dictionary<string, string> { ["url"] = "https://gotify.example.com" });
        Naqel.Manager.Tests.Fakes.PluginTranslationAssert.Complete(plugin, ["ar", "de"], Messages);
    }

    [Fact]
    public async Task Its_token_never_follows_a_redirect() =>
        await FollowsNoRedirectAsync(await LoadAsync(Output, _temp), "/", ("token", "app-token"));

    [Fact]
    public async Task A_test_notification_goes_with_a_servers_settings_typed()
    {
        var sent = await Notifier().SendTestAsync(new Dictionary<string, string> { ["url"] = "https://gotify.example.com", ["token"] = "typed-token" }, Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal(("https://gotify.example.com/message", "typed-token"), (request.Uri.AbsoluteUri, request.GotifyKey));
        Assert.Equal(("Test from Naqel", "This is a test notification."), (request.Body.GetProperty("title").GetString(), request.Body.GetProperty("message").GetString()));
        Assert.Equal("Test notification sent", sent);
        _services.Answer = HttpStatusCode.Unauthorized;
        Assert.Equal("Gotify responded with 401 Unauthorized",
            (await Assert.ThrowsAsync<HttpRequestException>(() => Notifier().SendTestAsync(new Dictionary<string, string> { ["url"] = "https://gotify.example.com" }, Token))).Message);
    }

    [Fact]
    public async Task A_failed_transfer_goes_to_each_servers_message_api_with_its_apps_token_and_why()
    {
        _servers.Add(Entry("Home", ("url", "https://gotify.example.com/"), ("token", "app-token")));
        _servers.Add(Entry("Work", ("url", "https://work.example.com/gotify"), ("token", "work-token")));

        await Notifier().OnEventAsync(Failed(), Token);

        var requests = _services.Requests.OrderBy(request => request.Uri.Host, StringComparer.Ordinal).ToList();
        Assert.Equal([("https://gotify.example.com/message", "app-token"), ("https://work.example.com/gotify/message", "work-token")],
            requests.Select(request => (request.Uri.AbsoluteUri, request.GotifyKey)));
        Assert.All(requests, request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(("Transfer failed", "Große Datei.iso: The server has no such file", 8),
                (request.Body.GetProperty("title").GetString(), request.Body.GetProperty("message").GetString(), request.Body.GetProperty("priority").GetInt32()));
        });
    }

    [Fact]
    public async Task A_completed_transfer_is_in_naqels_language()
    {
        _servers.Add(Entry("Home", ("url", "https://gotify.example.com"), ("token", "app-token")));
        _localizer.Messages["completed.title"] = "اكتملت عملية النقل";

        await Notifier().OnEventAsync(Completed(), Token);

        var request = Assert.Single(_services.Requests);
        Assert.Equal(("اكتملت عملية النقل", "Große Datei.iso", 5),
            (request.Body.GetProperty("title").GetString(), request.Body.GetProperty("message").GetString(), request.Body.GetProperty("priority").GetInt32()));
    }

    [Fact]
    public Task Each_server_is_told_only_of_what_it_wants() =>
        TellsEachOnlyWhatItWantsAsync(Notifier(), _servers, _services, Server);

    [Fact]
    public Task A_server_that_refuses_or_isnt_one_is_a_failure_that_names_it_and_the_others_still_get_it() =>
        AFailureNamesItsEntryAndTheOthersStillGetItAsync(Notifier(), _servers, _services, Server,
            "The Gotify server Refusing responded with 403 Forbidden; The Gotify server Broken can't be sent: ftp://example.com/broken isn't an http or https URL");
}
