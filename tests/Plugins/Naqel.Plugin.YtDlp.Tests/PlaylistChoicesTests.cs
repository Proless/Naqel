namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// Which of a playlist's or a channel's videos a transfer downloads, as yt-dlp's links and arguments, and what a YouTube
/// link is of.
/// </summary>
public sealed class PlaylistChoicesTests
{
    private static readonly Uri List = new("https://www.youtube.com/playlist?list=PL1");
    private static readonly Uri Channel = new("https://www.youtube.com/@someone");

    [Theory]
    [InlineData("https://www.youtube.com/@someone", true, true)]
    [InlineData("https://www.youtube.com/@someone/", true, true)]
    [InlineData("https://m.youtube.com/channel/UC123", true, true)]
    [InlineData("https://www.youtube.com/c/Someone/featured", true, true)]
    [InlineData("https://www.youtube.com/@someone/videos", true, false)]
    [InlineData("https://www.youtube.com/@someone/shorts", true, false)]
    [InlineData("https://www.youtube.com/playlist?list=PL1", true, false)]
    [InlineData("https://www.youtube.com/@someone/community", false, false)]
    [InlineData("https://www.youtube.com/watch?v=abc&list=PL1", false, false)]
    [InlineData("https://www.youtube.com/shorts/abc", false, false)]
    [InlineData("https://youtu.be/abc", false, false)]
    [InlineData("https://notyoutube.com/@someone", false, false)]
    public void A_link_says_what_its_of(string link, bool isList, bool isWholeChannel) =>
        Assert.Equal((isList, isWholeChannel), (YouTube.IsList(new Uri(link)), YouTube.IsWholeChannel(new Uri(link))));

    [Fact]
    public void Of_a_channel_its_videos_are_asked_for_unless_other_parts_are_chosen()
    {
        Assert.Equal(["https://www.youtube.com/@someone/videos"], Links());
        Assert.Equal(["https://www.youtube.com/@someone/shorts", "https://www.youtube.com/@someone/streams"], Links((PlaylistChoices.TabsKey, "live,shorts")));
        Assert.Equal([List], Of(List, (PlaylistChoices.TabsKey, "live")).Links);

        IEnumerable<string> Links(params (string, string)[] settings) => Of(Channel, settings).Links.Select(link => link.AbsoluteUri);
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("1, 3,12", null, "1,3,12")]
    [InlineData(null, "100", "1:100")]
    [InlineData(null, "", null)]
    // Chosen of the hundred listed, and what's beyond them as far as asked for
    [InlineData("1,3", "100", "1,3")]
    [InlineData("1,3", "250", "1,3,101:250")]
    [InlineData("1,3", "", "1,3,101:")]
    [InlineData("1,3,50", "10", "1,3")]
    [InlineData("50", "10", "0")]
    public void Those_chosen_and_how_many_are_places_in_the_list(string? videos, string? first, string? items)
    {
        List<(string, string)> settings = [];
        if (videos != null)
        {
            settings.Add((YtDlpEngine.VideosSetting, videos));
        }
        if (first != null)
        {
            settings.Add((PlaylistChoices.FirstKey, first));
        }

        var arguments = Of(List, [.. settings]).Arguments;

        Assert.Equal(items, arguments.Contains("--playlist-items") ? FakeYtDlp.ValueOf(arguments, "--playlist-items") : null);
    }

    [Fact]
    public void Since_a_day_ends_at_the_first_older_one_of_a_channel_but_not_of_a_playlist_in_any_order()
    {
        Assert.Equal(["--break-match-filters", "upload_date>=20260131", "--break-per-input", "--lazy-playlist"], Of(Channel, (PlaylistChoices.SinceKey, "2026-01-31")).Arguments.Take(4));
        Assert.Equal(["--dateafter", "20260131"], Of(List, (PlaylistChoices.SinceKey, "20260131")).Arguments.Take(2));
        Assert.True(Of(List, (PlaylistChoices.SinceKey, "2026-01-31")).IsFiltered);
    }

    [Fact]
    public void YouTubes_lists_are_gone_easy_on_and_leave_out_what_hasnt_begun_and_what_was_chosen()
    {
        Assert.Equal(["--preset-alias", "sleep", "--match-filters", "live_status!=?is_upcoming"], Of(List).Arguments);
        Assert.Equal("original_url!*=?/shorts/ & url!*=?/shorts/ & availability!=?subscriber_only & live_status!=?is_upcoming",
            FakeYtDlp.ValueOf(Of(List, (PlaylistChoices.LeaveOutKey, "shorts,members,--exec")).Arguments, "--match-filters"));
        // One video isn't waited for, nor is another site
        Assert.Empty(Of(new Uri("https://www.youtube.com/watch?v=abc&list=PL1")).Arguments);
        Assert.Empty(Of(new Uri("https://vimeo.com/showcase/1")).Arguments);
        // But each of many is, on YouTube, unless the user wants none of it
        var video = new Uri("https://www.youtube.com/watch?v=abc");
        Assert.Equal(["--preset-alias", "sleep"], PlaylistChoices.Of(video, new Dictionary<string, string>(), whole: false, easy: true, many: true).Arguments);
        Assert.Empty(PlaylistChoices.Of(video, new Dictionary<string, string>(), whole: false, easy: false, many: true).Arguments);
        Assert.Empty(PlaylistChoices.Of(new Uri("https://vimeo.com/1"), new Dictionary<string, string>(), whole: false, easy: true, many: true).Arguments);
        Assert.Contains("--preset-alias", PlaylistChoices.Of(new Uri("https://www.youtube.com/watch?v=abc&list=PL1"), new Dictionary<string, string>(), whole: true, easy: true).Arguments);
        Assert.DoesNotContain("--preset-alias", PlaylistChoices.Of(List, new Dictionary<string, string>(), whole: false, easy: false).Arguments);
    }

    [Theory]
    [InlineData(YtDlpEngine.VideosSetting, "1,-2")]
    [InlineData(YtDlpEngine.VideosSetting, "1:3")]
    [InlineData(PlaylistChoices.FirstKey, "0")]
    [InlineData(PlaylistChoices.FirstKey, "many")]
    [InlineData(PlaylistChoices.SinceKey, "yesterday")]
    public void What_isnt_a_choice_is_refused(string key, string value) => Assert.ThrowsAny<ArgumentException>(() => Of(List, (key, value)));

    private static PlaylistChoices Of(Uri link, params (string Key, string Value)[] settings) =>
        PlaylistChoices.Of(link, settings.ToDictionary(setting => setting.Key, setting => setting.Value), whole: false, easy: true);
}
