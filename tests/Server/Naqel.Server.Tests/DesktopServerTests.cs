using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Naqel.Application;
using Naqel.Contracts;
using Naqel.Server.Access;

namespace Naqel.Server.Tests;

/// <summary>
/// The desktop app's own API, as its window uses it: on the loopback address, for a sign-in link the app hands out,
/// used once and soon; refusing other hosts, API keys and passwords; and leaving Naqel running when it stops.
/// </summary>
public sealed class DesktopServerTests : IAsyncLifetime
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelDesktopServerTests", Guid.NewGuid().ToString("N"));
    private readonly CookieContainer _cookies = new();
    private NaqelApp _app = null!;
    private DesktopServer _server = null!;
    private HttpClient _client = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var web = Directory.CreateDirectory(Path.Combine(_temp, "web")).FullName;
        await File.WriteAllTextAsync(Path.Combine(web, "index.html"), "<!doctype html><title>Naqel</title>", Token);
        var options = new NaqelAppOptions { DataDirectory = Path.Combine(_temp, "data"), DefaultPluginSources = [], Version = "1.2.3-test" };
        _app = await NaqelApp.StartAsync(options, Token);
        _server = await DesktopServer.StartAsync(_app, options, web, Token);
        // As the window's web view: it keeps cookies, and doesn't follow redirects here so they can be checked
        _client = new HttpClient(new HttpClientHandler { CookieContainer = _cookies, AllowAutoRedirect = false }) { BaseAddress = _server.Address };
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _server.DisposeAsync();
        await _app.DisposeAsync();
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // SQLite may still be letting go of the database
        }
    }

    private async Task<HttpStatusCode> StatusAsync(string path)
    {
        using var response = await _client.GetAsync(new Uri(path, UriKind.Relative), Token);
        return response.StatusCode;
    }

    private async Task SignInAsync()
    {
        using var response = await _client.GetAsync(_server.NewSignInAddress(), Token);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public void It_listens_on_the_loopback_address_at_a_port_the_system_picks()
    {
        Assert.Equal("http", _server.Address.Scheme);
        Assert.Equal("127.0.0.1", _server.Address.Host);
        Assert.NotEqual(0, _server.Address.Port);
        Assert.Equal("/", _server.Address.AbsolutePath);
    }

    [Fact]
    public async Task Only_the_window_signed_in_with_a_link_may_use_it()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync("api/v1/transfers"));
        using (var refused = await _client.GetAsync(new Uri("api/v1/transfers", UriKind.Relative), Token))
        {
            var problem = await refused.ProblemAsync();
            Assert.Equal("Unauthorized", problem.GetProperty("code").GetString());
            Assert.Contains("desktop app's own API", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        }
        var before = await _client.GetFromJsonAsync<JsonElement>(new Uri("api/v1/auth", UriKind.Relative), Token);
        Assert.True(before.GetProperty("desktop").GetBoolean());
        Assert.False(before.GetProperty("allowed").GetBoolean());
        Assert.False(before.GetProperty("passwordSet").GetBoolean());

        // What a client needs before signing in stays open: which Naqel it is, and the web UI's page
        var info = await _client.GetFromJsonAsync<JsonElement>(new Uri("api/info", UriKind.Relative), Token);
        Assert.True(info.GetProperty("localFiles").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, await StatusAsync("transfers"));

        await SignInAsync();
        Assert.Equal(HttpStatusCode.OK, await StatusAsync("api/v1/transfers"));
        var after = await _client.GetFromJsonAsync<JsonElement>(new Uri("api/v1/auth", UriKind.Relative), Token);
        Assert.True(after.GetProperty("allowed").GetBoolean());
        // The cookie lasts as long as the app, not across its runs
        var cookie = Assert.Single(_cookies.GetCookies(_server.Address));
        Assert.True(cookie.HttpOnly);
        Assert.Equal(DateTime.MinValue, cookie.Expires);
    }

    [Fact]
    public async Task A_sign_in_link_works_once()
    {
        var link = _server.NewSignInAddress();
        using (var first = await _client.GetAsync(link, Token))
        {
            Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        }
        using var other = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var again = await other.GetAsync(link, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync("api/v1/auth/link?token=made-up"));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync("api/v1/auth/link"));
    }

    [Fact]
    public void A_sign_in_link_works_for_a_minute()
    {
        var time = new ManualTime();
        var access = new SignInLinks(time);
        var late = access.NewToken();
        var soon = access.NewToken();
        time.Now += SignInLinks.Lifetime - TimeSpan.FromSeconds(1);
        Assert.True(access.Redeem(soon));
        time.Now += TimeSpan.FromSeconds(1);
        Assert.False(access.Redeem(late));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("naqel.example")]
    public async Task Another_host_is_refused(string host)
    {
        await SignInAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("api/v1/transfers", UriKind.Relative));
        request.Headers.Host = $"{host}:{_server.Address.Port}";
        using var response = await _client.SendAsync(request, Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task It_has_no_password_or_API_keys()
    {
        await SignInAsync();
        foreach (var refused in new[]
        {
            await _client.PutAsJsonAsync("api/v1/auth/password", new { password = "a long password", currentPassword = (string?)null }, Token),
            await _client.PostAsJsonAsync("api/v1/auth/sign-in", new { password = "a long password" }, Token),
            await _client.PostAsJsonAsync("api/v1/auth/keys", new { name = "an app" }, Token),
            await _client.GetAsync(new Uri("api/v1/auth/keys", UriKind.Relative), Token)
        })
        {
            using (refused)
            {
                Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
                Assert.Equal("NotSupported", (await refused.ProblemAsync()).GetProperty("code").GetString());
            }
        }

        // Nor does it take a key as a bearer, even one that looks right
        using var app = new HttpClient { BaseAddress = _server.Address };
        app.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "naqel_not-a-key");
        using var response = await app.GetAsync(new Uri("api/v1/transfers", UriKind.Relative), Token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_events_come_to_the_window_signed_in()
    {
        await SignInAsync();
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(_server.Address, "api/v1/events"), options =>
            {
                options.Cookies = _cookies;
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();
        await using (connection)
        {
            await connection.StartAsync(Token);
            await using var events = connection.StreamAsync<JsonElement?>("Subscribe", Token).GetAsyncEnumerator(Token);
            Assert.True(await events.MoveNextAsync());
            // The stream starts with null once subscribed
            Assert.Equal(JsonValueKind.Null, events.Current?.ValueKind ?? JsonValueKind.Null);
        }

        var stranger = new HubConnectionBuilder()
            .WithUrl(new Uri(_server.Address, "api/v1/events"), options => options.Transports = HttpTransportType.LongPolling)
            .Build();
        await using (stranger)
        {
            await Assert.ThrowsAnyAsync<HttpRequestException>(() => stranger.StartAsync(Token));
        }
    }

    [Fact]
    public async Task Stopping_it_leaves_Naqel_running()
    {
        await _server.DisposeAsync();
        Assert.Empty(await _app.Transfers.ListAsync(cancellationToken: Token));
        _server = await DesktopServer.StartAsync(_app, new NaqelAppOptions { DataDirectory = Path.Combine(_temp, "data") }, Path.Combine(_temp, "web"), Token);
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
