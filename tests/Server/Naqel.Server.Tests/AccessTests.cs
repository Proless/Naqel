using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Server.Access;

namespace Naqel.Server.Tests;

/// <summary>
/// Who may use the server: open without a password; with one, only a signed-in browser or an app with an API key,
/// while what tells a client how to sign in stays open. Passwords change and end earlier sign-ins, keys end when
/// removed, both survive a restart as hashes only, and guessing the password is slowed down.
/// </summary>
public sealed class AccessTests : IAsyncLifetime
{
    private const string ConfiguredPassword = "configured-pass";

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelAccessTests", Guid.NewGuid().ToString("N"));
    private readonly List<ServerFactory> _servers = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Data => Path.Combine(_temp, "data");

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

    private ServerFactory Start(string? password = null)
    {
        var server = new ServerFactory(Data) { Password = password };
        _servers.Add(server);
        return server;
    }

    private static NaqelClient Client(ServerFactory server, string? apiKey) =>
        new(server.Server.BaseAddress, new NaqelClientOptions { CreateHandler = server.Server.CreateHandler, ApiKey = apiKey });

    private static async Task<HttpStatusCode> StatusAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        return response.StatusCode;
    }

    private static Task<HttpStatusCode> TransfersAsync(HttpClient api) => StatusAsync(api.GetAsync(new Uri("transfers", UriKind.Relative), Token));

    private static Task<HttpStatusCode> SignInAsync(HttpClient api, string password) => StatusAsync(api.PostAsync("auth/sign-in", new { password }));

    private static Task<HttpStatusCode> SetPasswordAsync(HttpClient api, string? current, string? password) =>
        StatusAsync(api.PutAsync("auth/password", new { currentPassword = current, password }));

    [Fact]
    public async Task Without_a_password_the_server_is_open_and_says_so()
    {
        var api = Start().Api();

        var access = await api.GetAsync<JsonElement>("auth");

        Assert.False(access.GetProperty("passwordSet").GetBoolean());
        Assert.False(access.TryGetProperty("passwordFromConfiguration", out _));
        Assert.True(access.GetProperty("allowed").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, await TransfersAsync(api));
    }

    [Fact]
    public async Task A_password_lets_in_only_who_signs_in_and_a_new_one_ends_the_sign_ins_made_with_the_old()
    {
        var server = Start();
        var owner = server.Api();
        var other = server.Api();

        // Any password but an empty one, however weak
        Assert.Equal(HttpStatusCode.BadRequest, await SetPasswordAsync(owner, null, ""));
        Assert.Equal(HttpStatusCode.NoContent, await SetPasswordAsync(owner, null, "first password"));

        // The one who set it stays signed in; anyone else is turned away, but can still learn how to sign in
        Assert.Equal(HttpStatusCode.OK, await TransfersAsync(owner));
        using (var refused = await other.GetAsync(new Uri("transfers", UriKind.Relative), Token))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Equal("Bearer", refused.Headers.WwwAuthenticate.ToString());
            Assert.Equal(nameof(NaqelErrorCode.Unauthorized), (await refused.ProblemAsync()).GetProperty("code").GetString());
        }
        Assert.False((await other.GetAsync<JsonElement>("auth")).GetProperty("allowed").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(other.GetAsync(new Uri("/api/info", UriKind.Relative), Token)));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(other.GetAsync(new Uri("/api/openapi/v1.json", UriKind.Relative), Token)));
        Assert.Equal(HttpStatusCode.Unauthorized, await SetPasswordAsync(other, "first password", null));

        Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync(other, "wrong password"));
        Assert.Equal(HttpStatusCode.NoContent, await SignInAsync(other, "first password"));
        Assert.Equal(HttpStatusCode.OK, await TransfersAsync(other));

        // Changing it needs the current one, and ends every other sign-in; a weak one is taken as any other
        Assert.Equal(HttpStatusCode.BadRequest, await SetPasswordAsync(owner, "not it", "2"));
        Assert.Equal(HttpStatusCode.NoContent, await SetPasswordAsync(owner, "first password", "2"));
        Assert.Equal(HttpStatusCode.OK, await TransfersAsync(owner));
        Assert.Equal(HttpStatusCode.Unauthorized, await TransfersAsync(other));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync(other, "first password"));

        Assert.Equal(HttpStatusCode.NoContent, await StatusAsync(owner.PostAsync(new Uri("auth/sign-out", UriKind.Relative), null, Token)));
        Assert.Equal(HttpStatusCode.Unauthorized, await TransfersAsync(owner));

        // Removing it opens the server again
        Assert.Equal(HttpStatusCode.NoContent, await SignInAsync(owner, "2"));
        Assert.Equal(HttpStatusCode.NoContent, await SetPasswordAsync(owner, "2", null));
        Assert.Equal(HttpStatusCode.OK, await TransfersAsync(other));
    }

    [Fact]
    public async Task Before_signing_in_the_ui_learns_the_scheme_and_language_it_shows_itself_in()
    {
        var server = Start(ConfiguredPassword);
        var owner = server.Api();
        Assert.Equal(HttpStatusCode.NoContent, await SignInAsync(owner, ConfiguredPassword));
        var settings = await owner.GetAsync<JsonElement>("settings");
        var changed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(settings.GetRawText())!;
        changed["scheme"] = JsonSerializer.SerializeToElement("Dark");
        changed["language"] = JsonSerializer.SerializeToElement("ar");
        Assert.True((await owner.PutAsync("settings", changed)).IsSuccessStatusCode);

        var ui = (await server.Api().GetAsync<JsonElement>("auth")).GetProperty("ui");

        Assert.Equal("Dark", ui.GetProperty("scheme").GetString());
        Assert.Equal("ar", ui.GetProperty("language").GetString());
    }

    [Fact]
    public async Task An_api_key_opens_the_api_and_the_events_until_it_is_removed()
    {
        var server = Start(ConfiguredPassword);
        var owner = server.Api();
        Assert.Equal(HttpStatusCode.NoContent, await SignInAsync(owner, ConfiguredPassword));

        using var created = await owner.PostAsync("auth/keys", new { name = "desktop" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var key = (await created.ReadAsync<JsonElement>()).GetProperty("key").GetString()!;
        Assert.StartsWith(ServerAccess.KeyPrefix, key, StringComparison.Ordinal);
        var listed = await owner.GetStringAsync(new Uri("auth/keys", UriKind.Relative), Token);
        Assert.Contains("desktop", listed, StringComparison.Ordinal);
        Assert.DoesNotContain(key, listed, StringComparison.Ordinal);

        await using (var client = Client(server, key))
        {
            await using var events = client.SubscribeAsync(Token).GetAsyncEnumerator(Token);
            var moving = events.MoveNextAsync();
            await client.Settings.SetAsync(new NaqelSettings { MaxActiveTransfers = 2 }, Token);
            Assert.True(await moving.AsTask().WaitAsync(TimeSpan.FromSeconds(10), Token));
            Assert.Equal(2, Assert.IsType<SettingsChanged>(events.Current).Settings.MaxActiveTransfers);
        }

        // A browser can't send a header to the events, so they also take the key as access_token
        var negotiate = $"events/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(key)}";
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(server.Api().PostAsync(new Uri(negotiate, UriKind.Relative), null, Token)));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(server.Api().PostAsync(new Uri("events/negotiate?negotiateVersion=1", UriKind.Relative), null, Token)));

        foreach (var wrong in new string?[] { null, ServerAccess.KeyPrefix + "nope" })
        {
            await using var refused = Client(server, wrong);
            Assert.Equal(NaqelErrorCode.Unauthorized, (await Assert.ThrowsAsync<NaqelException>(() => refused.Transfers.ListAsync(Token))).Code);
            var error = await Assert.ThrowsAsync<NaqelException>(async () =>
            {
                await foreach (var _ in refused.SubscribeAsync(Token))
                {
                }
            });
            Assert.Equal(NaqelErrorCode.Unauthorized, error.Code);
        }

        var id = (await owner.GetAsync<List<JsonElement>>("auth/keys")).Single().GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, await StatusAsync(owner.DeleteAsync(new Uri($"auth/keys/{id}", UriKind.Relative), Token)));
        await using var removed = Client(server, key);
        Assert.Equal(NaqelErrorCode.Unauthorized, (await Assert.ThrowsAsync<NaqelException>(() => removed.Transfers.ListAsync(Token))).Code);
    }

    [Fact]
    public async Task An_app_makes_a_key_with_the_password_and_trades_it_for_links_that_sign_its_window_in_once()
    {
        var server = Start(ConfiguredPassword);
        var options = new NaqelClientOptions { CreateHandler = server.Server.CreateHandler };
        var wrong = await Assert.ThrowsAsync<NaqelException>(() => NaqelClient.CreateApiKeyAsync(server.Server.BaseAddress, "not it", "Naqel Desktop", options, Token));
        Assert.Equal(NaqelErrorCode.Unauthorized, wrong.Code);

        var key = await NaqelClient.CreateApiKeyAsync(server.Server.BaseAddress, ConfiguredPassword, "Naqel Desktop on laptop", options, Token);
        Assert.Equal("Naqel Desktop on laptop", key.Name);
        Assert.StartsWith(ServerAccess.KeyPrefix, key.Key, StringComparison.Ordinal);
        await using var app = Client(server, key.Key);
        Assert.Equal(new ServerAccessInfo(PasswordSet: true, Allowed: true), await app.GetAccessAsync(Token));

        // The window opens the link once, for a cookie, and goes on to the web UI
        var link = await app.CreateSignInLinkAsync(Token);
        Assert.Equal(server.Server.BaseAddress.Authority, link.Authority);
        using var window = server.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        using (var opened = await window.GetAsync(link, Token))
        {
            Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
            Assert.Equal("/", opened.Headers.Location?.OriginalString);
        }
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(window.GetAsync(new Uri("api/v1/transfers", UriKind.Relative), Token)));
        using var stranger = server.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(stranger.GetAsync(link, Token)));

        // Only an app with a key gets links: not a browser signed in, nor one without anything
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(window.PostAsync(new Uri("api/v1/auth/sign-in-links", UriKind.Relative), null, Token)));
        await using var nobody = Client(server, null);
        Assert.Equal(NaqelErrorCode.Unauthorized, (await Assert.ThrowsAsync<NaqelException>(() => nobody.CreateSignInLinkAsync(Token))).Code);
        Assert.Equal(new ServerAccessInfo(PasswordSet: true, Allowed: false), await nobody.GetAccessAsync(Token));

        // Forgetting the server removes its key there too
        await app.RemoveApiKeyAsync(key.Id, Token);
        Assert.Equal(NaqelErrorCode.Unauthorized, (await Assert.ThrowsAsync<NaqelException>(() => app.Transfers.ListAsync(Token))).Code);
    }

    [Fact]
    public async Task On_a_server_without_a_password_a_link_goes_straight_on()
    {
        var server = Start();
        await using var app = Client(server, null);
        Assert.Equal(new ServerAccessInfo(PasswordSet: false, Allowed: true), await app.GetAccessAsync(Token));
        var link = await app.CreateSignInLinkAsync(Token);
        using var window = server.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var opened = await window.GetAsync(link, Token);
        Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
        Assert.Empty(opened.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : []);
    }

    [Fact]
    public async Task A_password_in_the_configuration_is_the_one_the_server_starts_with_and_changes_through_the_api()
    {
        var first = Start(ConfiguredPassword);
        var owner = first.Api();
        Assert.Equal(HttpStatusCode.NoContent, await SignInAsync(owner, ConfiguredPassword));
        Assert.True((await owner.GetAsync<JsonElement>("auth")).GetProperty("passwordSet").GetBoolean());

        // Changed through the API, as any other
        Assert.Equal(HttpStatusCode.NoContent, await SetPasswordAsync(owner, ConfiguredPassword, "changed password"));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync(first.Api(), ConfiguredPassword));
        Assert.Equal(HttpStatusCode.NoContent, await SignInAsync(first.Api(), "changed password"));
        Assert.DoesNotContain(ConfiguredPassword, await File.ReadAllTextAsync(Path.Combine(Data, ServerAccess.FileName), Token), StringComparison.Ordinal);

        // The same in the configuration after a restart keeps the change
        var again = await RestartAsync(first, ConfiguredPassword);
        Assert.Equal(HttpStatusCode.NoContent, await SignInAsync(again.Api(), "changed password"));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync(again.Api(), ConfiguredPassword));

        // Another in the configuration replaces it, as for a forgotten password
        var reset = await RestartAsync(again, "another configured");
        Assert.Equal(HttpStatusCode.NoContent, await SignInAsync(reset.Api(), "another configured"));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync(reset.Api(), "changed password"));

        // Without one the stored password stays; given again after that, it's taken again
        var stored = await RestartAsync(reset, null);
        var signedIn = stored.Api();
        Assert.Equal(HttpStatusCode.NoContent, await SignInAsync(signedIn, "another configured"));
        Assert.Equal(HttpStatusCode.NoContent, await SetPasswordAsync(signedIn, "another configured", "set in the ui"));
        var taken = await RestartAsync(stored, "another configured");
        Assert.Equal(HttpStatusCode.NoContent, await SignInAsync(taken.Api(), "another configured"));
    }

    private async Task<ServerFactory> RestartAsync(ServerFactory server, string? password)
    {
        await server.DisposeAsync();
        _servers.Remove(server);
        return Start(password);
    }

    [Fact]
    public async Task The_password_keys_and_sign_ins_survive_a_restart_with_only_hashes_kept()
    {
        var first = Start();
        var owner = first.Api();
        Assert.Equal(HttpStatusCode.NoContent, await SetPasswordAsync(owner, null, "kept password"));
        using var created = await owner.PostAsync("auth/keys", new { name = "kept" });
        var key = (await created.ReadAsync<JsonElement>()).GetProperty("key").GetString()!;
        using var signedIn = await first.Api().PostAsync("auth/sign-in", new { password = "kept password" });
        var cookie = signedIn.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        await first.DisposeAsync();
        _servers.Remove(first);

        var stored = await File.ReadAllTextAsync(Path.Combine(Data, ServerAccess.FileName), Token);
        Assert.DoesNotContain("kept password", stored, StringComparison.Ordinal);
        Assert.DoesNotContain(key, stored, StringComparison.Ordinal);

        var again = Start();
        Assert.Equal(HttpStatusCode.Unauthorized, await TransfersAsync(again.Api()));
        await using (var client = Client(again, key))
        {
            Assert.NotNull(await client.Transfers.ListAsync(Token));
        }
        var withCookie = again.Api();
        withCookie.DefaultRequestHeaders.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.OK, await TransfersAsync(withCookie));
    }

    [Fact]
    public async Task Signing_in_from_one_address_is_limited_so_the_password_cant_be_guessed_quickly()
    {
        var api = Start(ConfiguredPassword).Api();

        for (var i = 0; i < AccessEndpoints.SignInsPerMinute; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync(api, $"guess {i}"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await SignInAsync(api, ConfiguredPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, await TransfersAsync(api));
    }

    [Theory]
    [InlineData("172.18.0.2")]
    [InlineData("10.0.0.1, 172.18.0.0/16")]
    public async Task Behind_a_proxy_that_is_trusted_each_who_signs_in_has_a_limit_of_their_own(string trusted)
    {
        var server = Start("172.18.0.2", trusted);

        for (var i = 0; i < AccessEndpoints.SignInsPerMinute; i++)
        {
            // What comes before the proxy's own word is whatever was sent, so it's no way around the limit
            Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync(server, $"guess {i}", $"198.51.100.{i}, 203.0.113.9"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await SignInAsync(server, ConfiguredPassword, "203.0.113.9"));
        Assert.Equal(HttpStatusCode.NoContent, await SignInAsync(server, ConfiguredPassword, "203.0.113.10"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("172.19.0.0/16")]
    public async Task Whoever_isnt_a_trusted_proxy_cant_say_to_be_someone_else(string? trusted)
    {
        var server = Start("172.18.0.2", trusted);

        for (var i = 0; i < AccessEndpoints.SignInsPerMinute; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await SignInAsync(server, $"guess {i}", $"203.0.113.{i}"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await SignInAsync(server, ConfiguredPassword, "203.0.113.200"));
    }

    [Theory]
    [InlineData("172.18.0.2", true)]
    [InlineData("172.18.0.3", false)]
    public async Task Behind_a_trusted_proxy_with_https_the_sign_ins_cookie_is_kept_to_https(string trusted, bool secure)
    {
        using var api = Start("172.18.0.2", trusted).Api();
        api.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.9");
        api.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        using var response = await api.PostAsync("auth/sign-in", new { password = ConfiguredPassword });

        Assert.Equal(secure, response.Headers.GetValues("Set-Cookie").Single().Contains("; secure", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void What_isnt_a_proxys_address_or_network_is_said_to_be_wrong()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => TrustedProxies.Of("172.18.0.2, proxy"));

        Assert.Contains("\"proxy\"", refused.Message, StringComparison.Ordinal);
    }

    private ServerFactory Start(string from, string? trusted)
    {
        var server = new ServerFactory(Data) { Password = ConfiguredPassword, From = IPAddress.Parse(from), TrustedProxies = trusted };
        _servers.Add(server);
        return server;
    }

    private static async Task<HttpStatusCode> SignInAsync(ServerFactory server, string password, string forwardedFor)
    {
        using var api = server.Api();
        api.DefaultRequestHeaders.Add("X-Forwarded-For", forwardedFor);
        return await SignInAsync(api, password);
    }
}
