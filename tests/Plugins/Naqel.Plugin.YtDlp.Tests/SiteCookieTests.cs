namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// Reading the cookies a user copied or exported from a browser, in the forms they come in, and writing them as yt-dlp
/// reads them.
/// </summary>
public sealed class SiteCookieTests
{
    private const string Header = "# Netscape HTTP Cookie File\n";

    [Fact]
    public void A_cookies_txt_is_read_with_its_comments_its_marks_and_its_mistakes()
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

        var cookies = SiteCookie.Parse("﻿" + text.ReplaceLineEndings("\r\n"), "youtube.com");

        Assert.Equal(
        [
            new SiteCookie(".youtube.com", "/", true, 1900000000, "SID", "a=b c"),
            new SiteCookie(".youtube.com", "/", true, 1900000000, "HSID", "secret"),
            new SiteCookie("www.youtube.com", "/feed", false, 0, "host", "1"),
            new SiteCookie(".youtube.com", "/", false, 0, "nodot", "2"),
            new SiteCookie(".youtube.com", "/", false, 0, "empty", "")
        ], cookies);
        // yt-dlp refuses a file whose mark for subdomains isn't as its domain's dot says
        Assert.Equal(Header + """
            .youtube.com	TRUE	/	TRUE	1900000000	SID	a=b c
            .youtube.com	TRUE	/	TRUE	1900000000	HSID	secret
            www.youtube.com	FALSE	/feed	FALSE	0	host	1
            .youtube.com	TRUE	/	FALSE	0	nodot	2
            .youtube.com	TRUE	/	FALSE	0	empty	

            """.ReplaceLineEndings("\n"), SiteCookie.ToText(cookies));
        Assert.Equal(cookies, SiteCookie.Parse(SiteCookie.ToText(cookies), "youtube.com"));
    }

    [Fact]
    public void One_that_lost_its_tabs_as_it_was_copied_is_read_all_the_same() =>
        Assert.Equal([new SiteCookie(".vimeo.com", "/", true, 1900000000, "vimeo", "abc")],
            SiteCookie.Parse("# Netscape HTTP Cookie File\n.vimeo.com   TRUE   /   TRUE   1900000000   vimeo   abc", "vimeo.com"));

    [Theory]
    [InlineData("""[{"domain": ".vimeo.com", "hostOnly": false, "path": "/", "secure": true, "expirationDate": 1900000000.25, "name": "vimeo", "value": "abc"}, {"domain": "vimeo.com", "hostOnly": true, "path": "/", "session": true, "name": "own", "value": "1"}, {"name": "nowhere", "value": "2"}, 3]""")]
    [InlineData("""{"url": "https://vimeo.com", "cookies": [{"domain": ".vimeo.com", "path": "/", "secure": true, "expires": 1900000000000, "name": "vimeo", "value": "abc"}, {"domain": "vimeo.com", "path": "/", "secure": false, "expires": -1, "name": "own", "value": "1"}]}""")]
    public void A_list_an_extension_exported_as_JSON_is_read(string text) => Assert.Equal(
        [new SiteCookie(".vimeo.com", "/", true, 1900000000, "vimeo", "abc"), new SiteCookie("vimeo.com", "/", false, 0, "own", "1")], SiteCookie.Parse(text, "vimeo.com"));

    [Theory]
    [InlineData("Cookie: vimeo=abc=; player=\"\"")]
    [InlineData("  vimeo=abc=;player=\"\";")]
    public void A_requests_header_is_for_the_site(string text) => Assert.Equal(
        [new SiteCookie(".vimeo.com", "/", true, 0, "vimeo", "abc="), new SiteCookie(".vimeo.com", "/", true, 0, "player", "\"\"")], SiteCookie.Parse(text, "vimeo.com"));

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("[{\"domain\"")]
    [InlineData("{\"cookies\": 3}")]
    [InlineData("two lines=1\nwithout a cookie=2")]
    [InlineData("""[{"domain": ".vimeo.com", "name": "breaks", "value": "a\tb\nc"}]""")]
    public void Anything_else_holds_none(string text) => Assert.Empty(SiteCookie.Parse(text, "vimeo.com"));

    [Theory]
    [InlineData(".youtube.com", "youtube.com", true)]
    [InlineData("www.youtube.com", "youtube.com", true)]
    [InlineData(".youtube.com", "music.youtube.com", true)]
    [InlineData(".notyoutube.com", "youtube.com", false)]
    [InlineData(".google.com", "youtube.com", false)]
    public void It_is_for_its_site_and_not_for_another(string domain, string site, bool isFor) =>
        Assert.Equal(isFor, new SiteCookie(domain, "/", true, 0, "a", "b").IsFor(site));

    [Fact]
    public void It_ends_when_it_says_and_one_of_the_browsers_run_doesnt()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

        Assert.True(new SiteCookie("a.test", "/", true, 1_800_000_000, "a", "b").HasEnded(now));
        Assert.False(new SiteCookie("a.test", "/", true, 1_800_000_001, "a", "b").HasEnded(now));
        Assert.False(new SiteCookie("a.test", "/", true, 0, "a", "b").HasEnded(now));
    }
}
