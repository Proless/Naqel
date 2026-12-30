namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// The sites yt-dlp knows: those that come with the plugin, by yt-dlp's own examples of their links, and those of a newer
/// yt-dlp once it said them.
/// </summary>
public sealed class YtDlpSitesTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "NaqelYtDlpSitesTests", Guid.NewGuid().ToString("N"));
    private readonly FakeYtDlp _ytDlp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private YtDlpSites Sites() => new(_ytDlp, _directory);

    [Theory]
    [InlineData("https://www.youtube.com/@MrBeast/videos")]
    [InlineData("https://www.youtube.com/channel/UCTwECeGqMZee77BjdoYtI2Q/playlists")]
    [InlineData("https://www.youtube.com/playlist?list=PL4lCao7KL_QFodcLWhDpGCYnngnHtQ-Xf")]
    [InlineData("https://shows.acast.com/sparpodcast/episodes/2.raggarmordet-rosterurdetforflutna")]
    // A site whose films are protected, which yt-dlp says, rather than the page being saved as a file
    [InlineData("https://open.spotify.com/episode/4Z7GAJ50bgctf6uclHlWKo")]
    public void Those_that_come_with_the_plugin_are_known_by_their_links(string link) => Assert.True(Sites().Know(new Uri(link)));

    [Theory]
    [InlineData("https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp")]
    [InlineData("https://proof.ovh.net/files/10Mb.dat")]
    [InlineData("https://archive.org/download/BigBuckBunny_124/Content/big_buck_bunny_720p_surround.mp4")]
    [InlineData("https://sourceforge.net/projects/sevenzip/files/7-Zip/24.09/7z2409-x64.exe/download")]
    // Sites yt-dlp knows only to turn them away
    [InlineData("https://gofile.io/d/abcdef")]
    // A file on a site it knows
    [InlineData("https://i.imgur.com/abc1234.png")]
    public void Ordinary_downloads_arent_taken_for_a_site(string link) => Assert.False(Sites().Know(new Uri(link)));

    [Fact]
    public async Task Another_version_says_its_own_which_are_kept_and_the_same_isnt_asked()
    {
        var sites = Sites();
        Assert.InRange(sites.Count, 1_000, 10_000);
        await sites.KeepUpAsync("yt-dlp", FakeYtDlp.Known, Token);
        Assert.Equal(0, _ytDlp.SitesAsked);

        await sites.KeepUpAsync("yt-dlp", "2099.01.01", Token);
        await sites.KeepUpAsync("yt-dlp", "2099.01.01", Token);

        Assert.Equal((1, "2099.01.01", 1), (_ytDlp.SitesAsked, sites.Version, sites.Count));
        Assert.Contains("--ignore-config", _ytDlp.Calls[0]);
        foreach (var known in new[] { sites, Sites() })
        {
            Assert.True(known.Know(new Uri("https://www.new.test/42")));
            Assert.False(known.Know(new Uri("https://www.new.test/about")));
            Assert.False(known.Know(new Uri("https://www.youtube.com/watch?v=jNQXAC9IVRw")));
            Assert.Equal(["new"], known.LoginsFor("new.test"));
            Assert.Empty(known.LoginsFor("vimeo.com"));
        }
    }

    [Theory]
    [InlineData("vimeo.com", "vimeo")]
    [InlineData("account.hidive.com", "hidive")]
    [InlineData("nebula.tv", "watchnebula")]
    [InlineData("tumblr.com", "tumblr")]
    // Only with cookies, as YouTube has it
    [InlineData("youtube.com", null)]
    public void It_knows_where_yt_dlp_signs_in_with_a_password(string site, string? machine) =>
        Assert.Equal(machine == null ? [] : [machine], Sites().LoginsFor(site));

    [Theory]
    [InlineData("not a list", null)]
    [InlineData("[]", null)]
    [InlineData("[]", "[naqel] the plugin didn't load")]
    public async Task One_that_cant_say_them_leaves_those_known(string said, string? error)
    {
        _ytDlp.Sites = said;
        _ytDlp.Error = error;
        var sites = Sites();

        await sites.KeepUpAsync("yt-dlp", "2099.01.01", Token);

        Assert.Equal(FakeYtDlp.Known, sites.Version);
        Assert.True(sites.Know(new Uri("https://www.youtube.com/watch?v=jNQXAC9IVRw")));
        Assert.Equal(FakeYtDlp.Known, Sites().Version);
    }

    [Fact]
    public async Task A_pattern_that_cant_be_read_leaves_out_only_itself_and_a_broken_list_is_the_plugins_again()
    {
        _ytDlp.Sites = """[{"name": "odd", "patterns": ["https://odd\\.test/[a-z", "https://odd\\.test/ok"]}, {"name": "even", "patterns": ["https://even\\.test/"]}]""";
        var sites = Sites();
        await sites.KeepUpAsync("yt-dlp", "2099.01.01", Token);
        Assert.True(sites.Know(new Uri("https://odd.test/ok")));
        Assert.True(sites.Know(new Uri("https://even.test/")));

        await File.WriteAllTextAsync(Path.Combine(_directory, "sites.json"), "{", Token);
        Assert.Equal(FakeYtDlp.Known, Sites().Version);
    }
}
