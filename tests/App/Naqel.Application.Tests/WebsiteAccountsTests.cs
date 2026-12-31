using System.Net;
using Microsoft.Data.Sqlite;
using Naqel.Application.Tests.Fakes;
using Naqel.Contracts;
using Naqel.Core.Tests.Fakes;
using Naqel.Manager;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;

namespace Naqel.Application.Tests;

/// <summary>
/// The websites signed in to: how the user signs in, what each request carries and where it doesn't, the cookies sites renew,
/// and what plugins get and give back.
/// </summary>
public sealed class WebsiteAccountsTests : IAsyncLifetime
{
    private const string Header = "# Netscape HTTP Cookie File\n";
    private const string SiteCookies = Header + ".site.test\tTRUE\t/\tTRUE\t1900000000\tSID\tsite-1\n.login.test\tTRUE\t/\tTRUE\t0\tNID\tlogin-1\n";
    private const string OtherCookies = Header + ".other.test\tTRUE\t/\tTRUE\t1900000000\tother\tother-1\n";

    private readonly string _temp = Directory.CreateTempSubdirectory("NaqelWebsitesTests").FullName;
    private readonly MemorySecretStore _secrets = new();
    private readonly ManualTime _time = new();
    private readonly WebsiteAccounts _websites;
    private readonly TransferManager _manager;
    private readonly List<SqliteConnection> _firefox = [];
    private PromptResponse? _next;

    public WebsiteAccountsTests()
    {
        _websites = new WebsiteAccounts(new Firefox([Path.Combine(_temp, "none"), Path.Combine(_temp, "firefox")], Path.Combine(_temp, "copies")), _time);
        _manager = new TransferManager(new TransferManagerOptions { Engines = { new NaqelEngine(new NaqelEngineOptions()) }, AccountProviders = { _websites }, Secrets = _secrets });
        _websites.Bind(_manager.Accounts);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _manager.StartAsync(Token);

    public async ValueTask DisposeAsync()
    {
        await _manager.DisposeAsync();
        CloseFirefox();
        Directory.Delete(_temp, recursive: true);
    }

    [Fact]
    public async Task What_isnt_a_sign_in_is_asked_again_saying_why_in_the_web_catalogs_words_and_without_repeating_a_secret()
    {
        // Firefox has cookies of the site only for when it's inside another
        WriteFirefox(("", ".other.test", "other", "1"), ("^partitionKey=%28https%2Cother.test%29", ".site.test", "part", "1"));
        (string Site, string Method, string Typed, string Why)[] wrong =
        [
            ("nowhere", "cookies", "a=b", "notASite"), ("not*a*domain.com", "cookies", "a=b", "notASite"), ("ftp://site.test", "cookies", "a=b", "notASite"),
            ("site.test", "cookies", "my password", "noCookies"), ("site.test", "cookies", OtherCookies, "otherCookies"),
            ("site.test", "cookies", ".site.test\tTRUE\t/\tTRUE\t1700000000\tSID\told", "oldCookies"),
            ("site.test", "password", "", "noPassword"), ("site.test", "firefox", "", "notInFirefox"), ("site.test", "firefox", "", "firefoxFailed")
        ];
        List<PromptRequest> asked = [];
        _manager.Prompts.Opened += prompt =>
        {
            asked.Add(prompt.Request);
            if (asked.Count == wrong.Length)
            {
                CloseFirefox();
                File.WriteAllText(Path.Combine(_temp, "firefox", "abc.default-release", "cookies.sqlite"), "nothing it can read");
            }
            _manager.Prompts.Respond(prompt.Id, asked.Count <= wrong.Length && wrong[asked.Count - 1] is var typed ? Typed(typed.Site, typed.Method, typed.Typed, "jane") : PromptResponse.Declined);
        };

        var canceled = await Assert.ThrowsAsync<NaqelException>(() => _manager.Accounts.SignInAsync("websites", cancellationToken: Token));

        Assert.Equal("accounts.signInCanceled", canceled.Key);
        Assert.Empty(_manager.Accounts.All);
        var notices = asked.Skip(1).Select(again => Assert.IsType<NoticeBlock>(again.View.Blocks[0])).ToList();
        Assert.Equal(wrong.Select(typed => $"prompts.signIn.{typed.Why}"), notices.Select(notice => notice.Key));
        Assert.All(asked.Skip(1).Zip(wrong), each =>
        {
            Assert.Equal((each.Second.Site, each.Second.Method), (Field(each.First, "site").Default, Field(each.First, "method").Default));
            Assert.All(["cookies", "password", "user"], key => Assert.Null(Field(each.First, key).Default));
        });

        // The web UI words it from its catalogs, by its keys
        var english = notices.DistinctBy(notice => notice.Key).ToDictionary(notice => $"{notice.Key!["prompts.signIn.".Length..]}.title", notice => notice.Title.Replace(notice.Arguments["site"], "{site}", StringComparison.Ordinal));
        var view = asked[0].View;
        english["title"] = asked[0].Title;
        english["text"] = view.Blocks.OfType<TextBlock>().Single().Text;
        foreach (var field in view.Blocks.OfType<FieldsBlock>().Single().Fields)
        {
            english[$"fields.{field.Key}.title"] = field.Title;
            if (field.Description != null)
            {
                english[$"fields.{field.Key}.description"] = field.Description;
            }
            foreach (var (choice, title) in field.ChoiceTitles ?? new Dictionary<string, string>())
            {
                english[$"fields.{field.Key}.choices.{choice}"] = title;
            }
        }
        foreach (var action in view.Blocks.OfType<ActionsBlock>().Single().Actions)
        {
            english[$"actions.{action.Key}.title"] = action.Title;
        }
        Assert.Equal(WebCatalog.Of("builtIn", "prompts", "signIn").OrderBy(text => text.Key), english.OrderBy(text => text.Key));
        Assert.Equal(WebCatalog.Of("builtIn", "services", "websites")["title"], _websites.Title);
    }

    [Theory]
    [InlineData("https://youtu.be/abc123", "youtube.com")]
    [InlineData("https://m.site.test/file", "site.test")]
    [InlineData("https://dl.site.test/file", "dl.site.test")]
    // As its address, by which its password may go there unencrypted
    [InlineData("http://nas/file", "http://nas")]
    [InlineData(null, null)]
    public async Task It_asks_about_the_site_of_the_link_its_for(string? link, string? site)
    {
        PromptRequest? asked = null;
        _manager.Prompts.Opened += prompt =>
        {
            asked = prompt.Request;
            _manager.Prompts.Respond(prompt.Id, PromptResponse.Declined);
        };

        await Assert.ThrowsAsync<NaqelException>(() => _manager.Accounts.SignInAsync("websites", link == null ? null : new Uri(link), Token));

        Assert.Equal(site, Field(asked!, "site").Default);
        // Firefox isn't here
        Assert.Equal(["cookies", "password"], Field(asked!, "method").Choices);
    }

    [Fact]
    public async Task Each_request_has_the_cookies_of_its_own_site_again_at_each_redirect()
    {
        await SignInAsync("https://www.site.test/log_in", "cookies", SiteCookies);
        await SignInAsync("other.test", "cookies", OtherCookies);
        using var web = new FakeWeb(request => request.RequestUri!.Host switch
        {
            "www.site.test" => RedirectTo("https://cdn.other.test/file"),
            "cdn.other.test" => RedirectTo("https://third.test/file"),
            _ => FakeWeb.File(request, "hello")
        });
        using var client = Client(web);

        Assert.Equal("hello", await client.GetStringAsync("https://www.site.test/file", Token));
        await _manager.Accounts.SignOutAsync("websites", "site.test", Token);
        await client.GetStringAsync("https://www.site.test/file", Token);

        Assert.Equal(["SID=site-1", "other=other-1", null, null, "other=other-1", null], web.Requests.Select(request => request.Cookie));
        Assert.Null(await _secrets.GetAsync("naqel.account:websites:site.test", WebsiteAccounts.CookiesField, Token));
    }

    [Fact]
    public async Task A_request_with_a_sign_in_of_its_own_has_that_alone_and_not_at_another_site()
    {
        await SignInAsync("site.test", "cookies", SiteCookies);
        await SignInAsync("files.site.test", "password", "secret", "jane");
        using var web = new FakeWeb(request => request.RequestUri!.Host == "files.site.test" ? RedirectTo("https://third.test/file") : FakeWeb.File(request, "hello"));
        using var client = Client(web);
        // An upload, which has the user's password at once
        using var request = new HttpRequestMessage(HttpMethod.Put, "https://files.site.test/file") { Content = new StringContent("hello"), Headers = { { "Cookie", "own=1" }, { "Authorization", "Bearer own" } } };

        await client.SendAsync(request, Token);

        Assert.Equal([("own=1", "Bearer own"), (null, null)], web.Requests.Select(asked => (asked.Cookie, asked.Authorization)));
    }

    [Theory]
    [InlineData("site.test", "https://dl.site.test/file", true)]
    [InlineData("site.test", "http://site.test/file", false)]
    [InlineData("http://site.test", "http://site.test/file", true)]
    [InlineData("site.test", "https://notsite.test/file", false)]
    public async Task A_password_goes_to_its_site_alone_and_unencrypted_only_where_the_user_said_so(string site, string link, bool sent)
    {
        await SignInAsync(site, "password", "secret:1", " jane ");
        using var web = new FakeWeb(request => FakeWeb.File(request, ""));
        using var client = Client(web);

        await client.PutAsync(link, new StringContent("hello"), Token);

        Assert.Equal(sent ? "Basic amFuZTpzZWNyZXQ6MQ==" : null, Assert.Single(web.Requests).Authorization);
    }

    [Fact]
    public async Task A_server_that_asks_for_a_password_gets_it_once_it_asked_and_then_at_once()
    {
        LoopbackHttpServer server = null!;
        using var listening = server = new LoopbackHttpServer(_ => server.Requests[^1].Headers.GetValueOrDefault("Authorization") == "Basic amFuZTpzZWNyZXQ="
            ? new LoopbackHttpServer.Response(200, new Dictionary<string, string>(), "hello"u8.ToArray())
            : new LoopbackHttpServer.Response(401, new Dictionary<string, string> { ["WWW-Authenticate"] = "Basic realm=\"files\"" }, []));
        using var client = Client(null);
        using (var refused = await client.GetAsync(server.Uri("/a"), Token))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }
        await SignInAsync("http://127.0.0.1", "password", "secret", "jane");

        Assert.Equal("hello", await client.GetStringAsync(server.Uri("/b"), Token));
        Assert.Equal("hello", await client.GetStringAsync(server.Uri("/c"), Token));

        Assert.Equal(["/a -", "/b -", "/b Basic", "/c Basic"], server.Requests.Select(request => $"{request.Path} {request.Headers.GetValueOrDefault("Authorization", "-").Split(' ')[0]}"));
        // Another that's wrong is refused, not asked for over and over
        await SignInAsync("http://127.0.0.1", "password", "wrong", "jane");
        using var wrong = await client.GetAsync(server.Uri("/d"), Token);
        Assert.Equal((HttpStatusCode.Unauthorized, 1), (wrong.StatusCode, server.Requests.Count(request => request.Path == "/d")));
    }

    [Fact]
    public async Task The_cookies_a_site_renews_are_kept_and_those_of_other_sites_only_while_naqel_runs()
    {
        await SignInAsync("site.test", "cookies", SiteCookies);
        string[] sets = ["SID=site-2; Domain=site.test; Path=/; Secure; Max-Age=1000", "more=1; Path=/", "stolen=1; Domain=login.example"];
        using var web = new FakeWeb(request =>
        {
            var response = FakeWeb.File(request, "hello");
            response.Headers.TryAddWithoutValidation("Set-Cookie", request.RequestUri!.Host == "site.test" ? sets : ["visit=1"]);
            return response;
        });
        using var client = Client(web);
        async Task<string?> SentToAsync(string link)
        {
            await client.GetStringAsync(link, Token);
            return web.Requests[^1].Cookie;
        }

        Assert.Equal("SID=site-1", await SentToAsync("https://site.test/a"));
        Assert.Equal("SID=site-2; more=1", await SentToAsync("https://site.test/a"));
        Assert.Null(await SentToAsync("https://third.test/a"));
        Assert.Equal("visit=1", await SentToAsync("https://third.test/a"));
        var kept = (await _secrets.GetAsync("naqel.account:websites:site.test", WebsiteAccounts.CookiesField, Token))!;
        Assert.Contains("site-2", kept, StringComparison.Ordinal);
        Assert.Contains("login-1", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("visit", kept, StringComparison.Ordinal);

        // A site that signs the user out leaves the last there were, which another site may take still
        sets = ["SID=; Domain=site.test; Path=/; Max-Age=0", "more=; Path=/; Max-Age=0"];
        await SentToAsync("https://site.test/a");
        Assert.Equal("SID=site-2; more=1", await SentToAsync("https://site.test/a"));
    }

    [Fact]
    public async Task What_a_plugin_gives_back_is_kept_each_for_its_own_site_and_not_over_a_later_sign_in()
    {
        await SignInAsync("site.test", "cookies", SiteCookies);
        await SignInAsync("other.test", "cookies", OtherCookies);
        var given = await _websites.GetSignInsAsync(Token);
        Assert.Equal(["site.test", "other.test"], given.Select(signIn => signIn.Site));
        IReadOnlyList<WebsiteCookie> Renewed(string to) =>
            CookiesFile.Read(CookiesFile.Write(given.SelectMany(signIn => signIn.Cookies)).Replace("-1", to, StringComparison.Ordinal) + ".site.test\tTRUE\t/\tTRUE\t0\tnew\tnew-1\n.elsewhere.test\tTRUE\t/\tTRUE\t0\ttracker\t1\n");

        await _websites.RenewAsync(given, Renewed("-2"), Token);

        async Task<string> NowAsync() => string.Join(' ', (await _websites.GetSignInsAsync(Token)).Select(signIn => $"{signIn.Site}:{string.Join(',', signIn.Cookies.Select(cookie => cookie.Value))}"));
        Assert.Equal("site.test:site-2,login-2,new-1 other.test:other-2", await NowAsync());
        // What was given before is no longer what's there
        await _websites.RenewAsync(given, Renewed("-3"), Token);
        Assert.Equal("site.test:site-2,login-2,new-1 other.test:other-2", await NowAsync());
        given = await _websites.GetSignInsAsync(Token);
        await _manager.Accounts.SignOutAsync("websites", "other.test", Token);
        await _websites.RenewAsync(given, [], Token);
        Assert.Equal("site.test:site-2,login-2,new-1", await NowAsync());
        // Nor is anything of someone's who has signed out for another meanwhile
        given = await _websites.GetSignInsAsync(Token);
        await SignInAsync("site.test", "cookies", "SID=someone-else");
        await _websites.RenewAsync(given, given[0].Cookies, Token);
        Assert.Equal("site.test:someone-else", await NowAsync());
    }

    [Fact]
    public async Task Firefoxs_cookies_of_the_site_alone_are_used_and_read_again_after_a_while()
    {
        // Those outside any container, before another's, and not those a site has only inside another
        WriteFirefox(("^userContextId=2", ".site.test", "SID", "work"), ("", ".site.test", "SID", "one"), ("^partitionKey=%28https%2Cother.test%29", ".site.test", "part", "1"), ("", ".other.test", "other", "1"));
        await SignInAsync("site.test", "firefox", "");
        using var web = new FakeWeb(request =>
        {
            var response = FakeWeb.File(request, "hello");
            response.Headers.TryAddWithoutValidation("Set-Cookie", "SID=renewed; Domain=site.test; Path=/");
            return response;
        });
        using var client = Client(web);
        async Task<string?> SentAsync()
        {
            await client.GetStringAsync("https://site.test/a", Token);
            return web.Requests[^1].Cookie;
        }
        Assert.Equal("SID=one", await SentAsync());

        // Firefox is open: what it wrote last is only beside its database
        WriteFirefox(("", ".site.test", "SID", "two"));
        Assert.Equal("SID=renewed", await SentAsync());
        _time.Advance(WebsiteAccounts.FirefoxInterval);
        Assert.Equal("SID=two", await SentAsync());

        // One that can't be read any more leaves those there are
        CloseFirefox();
        Directory.Delete(Path.Combine(_temp, "firefox"), recursive: true);
        _time.Advance(WebsiteAccounts.FirefoxInterval);
        Assert.Equal("SID=renewed", await SentAsync());
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_temp, "copies")));
    }

    private HttpClient Client(HttpMessageHandler? web) => new(new WebsiteHandler(_websites, web));

    private static HttpResponseMessage RedirectTo(string link) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(link) } };

    private static SettingDefinition Field(PromptRequest asked, string key) => asked.View.Blocks.OfType<FieldsBlock>().Single().Fields.Single(field => field.Key == key);

    private static PromptResponse Typed(string site, string method, string typed, string user) => new("signIn")
    {
        Values = new Dictionary<string, string> { ["site"] = site, ["method"] = method, ["cookies"] = typed, ["user"] = user, ["password"] = typed }
    };

    private async Task SignInAsync(string site, string method, string typed, string user = "")
    {
        _next = Typed(site, method, typed, user);
        void Answer(PendingPrompt prompt)
        {
            var answer = _next ?? PromptResponse.Declined;
            _next = null;
            _manager.Prompts.Respond(prompt.Id, answer);
        }
        _manager.Prompts.Opened += Answer;
        await _manager.Accounts.SignInAsync("websites", cancellationToken: Token);
        _manager.Prompts.Opened -= Answer;
    }

    private void CloseFirefox()
    {
        _firefox.ForEach(connection => connection.Dispose());
        _firefox.Clear();
    }

    // As Firefox has them, and stays open; what's written later isn't in the database itself until it closes
    private void WriteFirefox(params (string Container, string Host, string Name, string Value)[] cookies)
    {
        var profile = Directory.CreateDirectory(Path.Combine(_temp, "firefox", "abc.default-release")).FullName;
        var connection = new SqliteConnection($"Data Source={Path.Combine(profile, "cookies.sqlite")};Pooling=False");
        _firefox.Add(connection);
        connection.Open();
        Run("PRAGMA journal_mode = WAL; PRAGMA wal_autocheckpoint = 0");
        Run("CREATE TABLE IF NOT EXISTS moz_cookies (id INTEGER PRIMARY KEY, originAttributes TEXT, name TEXT, value TEXT, host TEXT, path TEXT, expiry INTEGER, lastAccessed INTEGER, isSecure INTEGER)");
        Run("DELETE FROM moz_cookies");
        foreach (var (container, host, name, value) in cookies)
        {
            Run($"INSERT INTO moz_cookies (originAttributes, name, value, host, path, expiry, lastAccessed, isSecure) VALUES ('{container}', '{name}', '{value}', '{host}', '/', 1900000000000, 1, 1)");
        }

        void Run(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
    }
}
