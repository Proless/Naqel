using Naqel.Plugins;

namespace Naqel.Application.Tests;

/// <summary>
/// Cookies in the forms they come in: those a user copied or exported from a browser, and those a server sets.
/// </summary>
public sealed class WebsiteCookiesTests
{
    private const string Header = "# Netscape HTTP Cookie File\n";
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    private static WebsiteCookie Cookie(string domain, string name, string value, bool secure = false, long expires = 0, string path = "/") =>
        new(domain, name, value) { Path = path, Secure = secure, Expires = expires == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(expires) };

    [Fact]
    public void A_cookies_txt_is_read_with_its_comments_its_marks_and_its_mistakes_and_written_as_programs_read_it()
    {
        const string text = """
            # Netscape HTTP Cookie File
            # https://curl.haxx.se/rfc/cookie_spec.html

            .youtube.com	TRUE	/	TRUE	1900000000	SID	a=b c
            #HttpOnly_.youtube.com	TRUE	/	TRUE	1900000000.5	HSID	secret
            www.youtube.com	FALSE	/feed	FALSE	0	host	1
            youtube.com	TRUE	/	FALSE	-1	nodot	2
            .youtube.com	TRUE	/	FALSE	0	empty	
            this is no cookie
            """;

        var cookies = WebsiteCookies.Parse("\uFEFF" + text.ReplaceLineEndings("\r\n"), "youtube.com");

        Assert.Equal(
        [
            Cookie(".youtube.com", "SID", "a=b c", true, 1900000000), Cookie(".youtube.com", "HSID", "secret", true, 1900000000),
            Cookie("www.youtube.com", "host", "1", path: "/feed"), Cookie(".youtube.com", "nodot", "2"), Cookie(".youtube.com", "empty", "")
        ], cookies);
        // yt-dlp refuses a file whose mark for subdomains isn't as its domain's dot says
        Assert.Equal(Header + """
            .youtube.com	TRUE	/	TRUE	1900000000	SID	a=b c
            .youtube.com	TRUE	/	TRUE	1900000000	HSID	secret
            www.youtube.com	FALSE	/feed	FALSE	0	host	1
            .youtube.com	TRUE	/	FALSE	0	nodot	2
            .youtube.com	TRUE	/	FALSE	0	empty	

            """.ReplaceLineEndings("\n"), CookiesFile.Write(cookies));
        Assert.Equal(cookies, CookiesFile.Read(CookiesFile.Write(cookies)));
        // One that lost its tabs as it was copied, too
        Assert.Equal([Cookie(".vimeo.com", "vimeo", "abc", true, 1900000000)], WebsiteCookies.Parse(Header + ".vimeo.com   TRUE   /   TRUE   1900000000   vimeo   abc", "vimeo.com"));
    }

    [Theory]
    [InlineData("""[{"domain": ".vimeo.com", "hostOnly": false, "path": "/", "secure": true, "expirationDate": 1900000000.25, "name": "vimeo", "value": "abc"}, {"domain": "vimeo.com", "hostOnly": true, "path": "/", "session": true, "name": "own", "value": "1"}, {"name": "nowhere", "value": "2"}, 3]""")]
    [InlineData("""{"url": "https://vimeo.com", "cookies": [{"domain": ".vimeo.com", "path": "/", "secure": true, "expires": 1900000000000, "name": "vimeo", "value": "abc"}, {"domain": "vimeo.com", "path": "/", "secure": false, "expires": -1, "name": "own", "value": "1"}]}""")]
    public void A_list_an_extension_exported_as_JSON_is_read(string text) => Assert.Equal(
        [Cookie(".vimeo.com", "vimeo", "abc", true, 1900000000), Cookie("vimeo.com", "own", "1")], WebsiteCookies.Parse(text, "vimeo.com"));

    [Theory]
    [InlineData("Cookie: vimeo=abc=; player=\"\"")]
    [InlineData("  vimeo=abc=;player=\"\";")]
    public void A_requests_header_is_for_the_site(string text) => Assert.Equal(
        [Cookie(".vimeo.com", "vimeo", "abc=", true), Cookie(".vimeo.com", "player", "\"\"", true)], WebsiteCookies.Parse(text, "vimeo.com"));

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("[{\"domain\"")]
    [InlineData("{\"cookies\": 3}")]
    public void Anything_else_holds_none(string text) => Assert.Empty(WebsiteCookies.Parse(text, "vimeo.com"));

    [Theory]
    [InlineData("a=1", "files.site.test|a|1|/dir|False|")]
    [InlineData("a=1; Domain=.site.test; Path=/; Secure; HttpOnly; SameSite=Lax", ".site.test|a|1|/|True|")]
    [InlineData("a=b=c; Max-Age=60; Expires=Wed, 21 Oct 2015 07:28:00 GMT; Path=other", "files.site.test|a|b=c|/dir|False|1800000060")]
    [InlineData("a=; Expires=Thu, 01 Jan 1970 00:00:00 GMT; Path=/", "files.site.test|a||/|False|0")]
    [InlineData("a=; Max-Age=0; Path=/", "files.site.test|a||/|False|0")]
    // For another site, or for all there is under .test
    [InlineData("a=1; Domain=other.test", null)]
    [InlineData("a=1; Domain=test", null)]
    [InlineData("nothing", null)]
    [InlineData("=1", null)]
    public void What_a_server_sets_is_for_itself_or_a_domain_its_in(string header, string? expected)
    {
        var cookie = WebsiteCookies.FromSetCookie(new Uri("https://files.site.test/dir/file.zip"), header, Now);

        Assert.Equal(expected, cookie == null ? null : $"{cookie.Domain}|{cookie.Name}|{cookie.Value}|{cookie.Path}|{cookie.Secure}|{cookie.Expires?.ToUnixTimeSeconds()}");
        Assert.Equal(expected?.EndsWith("|0", StringComparison.Ordinal) == true, cookie?.HasEnded(Now) == true);
    }

    [Theory]
    [InlineData(".site.test", "/", true, "https://a.site.test/file", true)]
    [InlineData(".site.test", "/", true, "https://site.test/file", true)]
    [InlineData(".site.test", "/", true, "http://site.test/file", false)]
    [InlineData("site.test", "/", false, "http://site.test/file", true)]
    [InlineData("site.test", "/", false, "https://a.site.test/file", false)]
    [InlineData(".site.test", "/", false, "https://notsite.test/file", false)]
    [InlineData(".site.test", "/dir", false, "https://site.test/dir/file", true)]
    [InlineData(".site.test", "/dir", false, "https://site.test/directory", false)]
    public void A_cookie_is_sent_where_a_browser_sends_it(string domain, string path, bool secure, string link, bool sent) =>
        Assert.Equal(sent, Cookie(domain, "a", "1", secure, path: path).IsSentTo(new Uri(link)));

    [Theory]
    [InlineData(".youtube.com", "youtube.com", true)]
    [InlineData("www.youtube.com", "youtube.com", true)]
    [InlineData(".youtube.com", "music.youtube.com", true)]
    [InlineData(".notyoutube.com", "youtube.com", false)]
    [InlineData(".google.com", "youtube.com", false)]
    public void It_is_for_its_site_and_not_for_another(string domain, string site, bool isFor) => Assert.Equal(isFor, Cookie(domain, "a", "b").IsFor(site));
}
