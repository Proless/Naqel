using System.Net;
using System.Security.Cryptography;
using System.Text;
using Naqel.Server.Access;

namespace Naqel.Server.Tests;

/// <summary>
/// That a page of another site can't use the server through the user's browser, by asking it for a change or its events, by
/// having its own name lead here, or by showing the web UI inside itself, while the web UI and apps can.
/// </summary>
public sealed class BrowserGuardTests : IAsyncLifetime
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelBrowserGuardTests", Guid.NewGuid().ToString("N"));
    private readonly List<ServerFactory> _servers = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var server in _servers)
        {
            await server.DisposeAsync();
        }
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // SQLite may still be letting go of the database
        }
    }

    private ServerFactory Start(string? password = null, string? allowedHosts = null, string? page = null)
    {
        var web = Directory.CreateDirectory(Path.Combine(_temp, "web")).FullName;
        File.WriteAllText(Path.Combine(web, "index.html"), page ?? "<!doctype html>");
        var server = new ServerFactory(Path.Combine(_temp, "data")) { Password = password, AllowedHosts = allowedHosts, WebRoot = web };
        _servers.Add(server);
        return server;
    }

    private static async Task<HttpResponseMessage> SendAsync(ServerFactory server, HttpMethod method, string address, params (string Name, string Value)[] headers)
    {
        using var client = server.CreateClient();
        using var request = new HttpRequestMessage(method, address);
        foreach (var (name, value) in headers)
        {
            Assert.True(request.Headers.TryAddWithoutValidation(name, value));
        }
        return await client.SendAsync(request, Token);
    }

    private static async Task<HttpStatusCode> StatusAsync(ServerFactory server, HttpMethod method, string address, params (string Name, string Value)[] headers)
    {
        using var response = await SendAsync(server, method, address, headers);
        return response.StatusCode;
    }

    [Theory]
    [InlineData("Origin", "https://evil.example")]
    [InlineData("Origin", "http://localhost:3000")]
    [InlineData("Origin", "null")]
    [InlineData("Sec-Fetch-Site", "cross-site")]
    [InlineData("Sec-Fetch-Site", "same-site")]
    public async Task A_change_and_the_events_are_refused_to_another_sites_page(string header, string value)
    {
        var server = Start();

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(server, HttpMethod.Post, "http://localhost/api/v1/transfers/pause", (header, value)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(server, HttpMethod.Delete, "http://localhost/api/v1/locations/downloads", (header, value)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(server, HttpMethod.Get, "http://localhost/api/v1/events", (header, value)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(server, HttpMethod.Post, "http://localhost/api/v1/events/negotiate", (header, value)));
    }

    [Fact]
    public async Task The_web_ui_and_apps_are_let_in()
    {
        var server = Start();
        async Task LetsIn(string address, params (string, string)[] headers) =>
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(server, HttpMethod.Post, address + "/api/v1/events/negotiate?negotiateVersion=1", headers));

        await LetsIn("http://localhost");
        await LetsIn("http://localhost", ("Origin", "http://localhost"));
        await LetsIn("http://192.168.1.5:8080", ("Origin", "http://192.168.1.5:8080"));
        await LetsIn("http://nas:80", ("Origin", "http://nas"));
        // Behind a proxy that gives it HTTPS
        await LetsIn("http://nas", ("Origin", "https://nas"));
        // Behind a proxy that asks by a name of its own, the browser says itself that it's the same site
        await LetsIn("http://naqel:8080", ("Origin", "https://naqel.example.com"), ("Sec-Fetch-Site", "same-origin"));
        // Following a link to the web UI from another site only shows it
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(server, HttpMethod.Get, "http://localhost/transfers", ("Sec-Fetch-Site", "cross-site")));
    }

    [Fact]
    public async Task Without_a_password_its_opened_only_by_a_name_no_site_can_have()
    {
        var server = Start();

        using var refused = await SendAsync(server, HttpMethod.Get, "http://rebound.evil.example/api/v1/transfers");

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("NAQEL_ALLOWEDHOSTS", (await refused.ProblemAsync()).GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(server, HttpMethod.Get, "http://rebound.evil.example/"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(server, HttpMethod.Get, "http://nas.local/api/v1/transfers"));
    }

    [Fact]
    public async Task With_a_password_or_its_hosts_named_its_opened_by_a_sites_name_too()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(Start(password: "a-password"), HttpMethod.Get, "http://naqel.example.com/api/v1/transfers"));
        await _servers[0].DisposeAsync();

        var named = Start(allowedHosts: "naqel.example.com;localhost");
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(named, HttpMethod.Get, "http://naqel.example.com/api/info"));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(named, HttpMethod.Get, "http://rebound.evil.example/api/info"));
    }

    [Theory]
    [InlineData("localhost", true)]
    [InlineData("nas", true)]
    [InlineData("NAS.Local", true)]
    [InlineData("naqel.home.arpa", true)]
    [InlineData("192.168.1.5", true)]
    [InlineData("[fd00::5]", true)]
    [InlineData("naqel.example.com", false)]
    [InlineData("local.evil.example", false)]
    [InlineData("evillocal.example", false)]
    [InlineData("192.168.1.5.evil.example", false)]
    public void A_local_name_is_one_that_no_site_can_have(string host, bool local) => Assert.Equal(local, BrowserGuard.IsLocal(host));

    [Theory]
    [InlineData("/")]
    [InlineData("/api/info")]
    [InlineData("/api/nothing")]
    public async Task Every_answer_forbids_other_pages_to_show_it_and_runs_only_the_uis_own_scripts(string address)
    {
        const string script = "\n  start()\n";
        var server = Start(page: $"<!doctype html><script>{script.ReplaceLineEndings("\r\n")}</script><script type=\"module\" src=\"/a.js\"></script>");

        using var response = await SendAsync(server, HttpMethod.Get, "http://localhost" + address);

        var policy = response.Headers.GetValues("Content-Security-Policy").Single().Split("; ");
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.Contains($"script-src 'self' 'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script)))}'", policy);
        Assert.Equal(("DENY", "nosniff", "same-origin"), (response.Headers.GetValues("X-Frame-Options").Single(),
            response.Headers.GetValues("X-Content-Type-Options").Single(), response.Headers.GetValues("Referrer-Policy").Single()));
    }
}
