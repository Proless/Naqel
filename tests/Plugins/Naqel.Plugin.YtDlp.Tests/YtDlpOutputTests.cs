
using static Naqel.Plugin.YtDlp.Tests.FakeYtDlp;

namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// Reading what yt-dlp prints, and the format it's asked for each quality.
/// </summary>
public sealed class YtDlpOutputTests
{
    [Fact]
    public void Progress_adds_up_a_picture_and_a_sound_downloaded_one_after_the_other()
    {
        var output = new YtDlpOutput();

        Assert.True(output.Take(VideoLine("Me at the zoo", 475961)));
        Assert.Equal(("Me at the zoo", (long?)475961), (output.Title, output.Total));
        Assert.True(output.Take("[naqel-progress] 1024 223779 NA NA"));
        Assert.Equal((1024L, 0.0), (output.Transferred, output.Rate));
        output.Take("[naqel-progress] 130048 223779 NA 18275231.902435757");
        output.Take("[naqel-progress] 223779 223779 NA 21440417.4524522");
        // yt-dlp says the last one twice
        output.Take("[naqel-progress] 223779 223779 NA 5889015.34571875");
        Assert.Equal(223779, output.Transferred);
        Assert.Equal(5889015.34571875, output.Rate);

        // The sound starts from nothing, with a length that's only guessed
        output.Take("[naqel-progress] 1024 NA 252182 NA");
        Assert.Equal(223779 + 1024, output.Transferred);
        output.Take("[naqel-progress] 252182 NA 252182 1503313.7");
        Assert.Equal(475961, output.Transferred);
        Assert.Equal(475961, output.Total);

        Assert.True(output.Take(FileLine("/downloads/work/Me at the zoo [jNQXAC9IVRw].webm", "jNQXAC9IVRw")));
        Assert.Equal([("/downloads/work/Me at the zoo [jNQXAC9IVRw].webm", "fake jNQXAC9IVRw")], output.Files.Select(file => (file.Path, file.Id)));
        Assert.Equal(0, output.Rate);
        Assert.False(output.Take("[Merger] Merging formats into ..."));
    }

    [Fact]
    public void A_size_yt_dlp_doesnt_know_or_got_wrong_is_none()
    {
        var output = new YtDlpOutput();
        output.Take(VideoLine("A title with  spaces and \"quotes\" ", null));
        Assert.Equal(("A title with  spaces and \"quotes\"", (long?)null), (output.Title, output.Total));

        output.Take(VideoLine("Small", 100));
        output.Take("[naqel-progress] 150 150 NA NA");
        Assert.Null(output.Total);

        Assert.False(output.Take("[naqel-video] not what it was asked for"));
        Assert.False(output.Take("[naqel-file] []"));
        Assert.Empty(output.Files);
    }

    [Fact]
    public void A_playlist_adds_up_its_videos_and_knows_its_size_once_each_has_started()
    {
        var output = new YtDlpOutput();

        output.Take(VideoLine("First one", 1000, 2, "a"));
        output.Take("[naqel-progress] 1000 1000 NA 50");
        output.Take(FileLine("/work/A list/First one [a].mp4", "a"));
        Assert.Null(output.Total);
        Assert.Equal([("fake a", "First one", (long?)1000, 1000L)], output.Videos);

        output.Take(VideoLine("Second one", 500, 2, "b"));
        output.Take("[naqel-progress] 200 500 NA 50");
        Assert.Equal(("Second one", (long?)1500, 1200L), (output.Title, output.Total, output.Transferred));
        Assert.Equal([("fake a", "First one", (long?)1000, 1000L), ("fake b", "Second one", (long?)500, 200L)], output.Videos);
        output.Take("[naqel-progress] 500 500 NA 50");
        output.Take(FileLine("/work/A list/Second one [b].mp4", "b"));
        Assert.Equal(["/work/A list/First one [a].mp4", "/work/A list/Second one [b].mp4"], output.Files.Select(file => file.Path));
        Assert.Equal(1500, output.Transferred);
    }

    [Fact]
    public void It_says_what_room_a_video_needs_and_leaves_out_one_thats_passed_over()
    {
        var output = new YtDlpOutput();
        output.Take(FakeYtDlp.VideoLine("One", 1000, count: 2, id: "v0"));
        Assert.True(output.Take("""[naqel-room] {"answer": 1, "needs": 2000}"""));
        Assert.Equal(new YtDlpQuestion(1, 2000), output.Question);
        output.PassOver();
        output.TakeError("ERROR: Not enough space");

        output.Take(FakeYtDlp.VideoLine("Two", 500, count: 2, id: "v1"));
        Assert.True(output.Take("""[naqel-room] {"answer": 2, "needs": null}"""));
        Assert.False(output.Take("[naqel-room] nothing"));

        Assert.Equal(new YtDlpQuestion(2, null), output.Question);
        Assert.Equal((("Two", 500L), (long?)500), ((Assert.Single(output.Videos).Title!, output.Videos[0].Size!.Value), output.Total));
    }

    [Fact]
    public void A_playlists_size_is_known_once_whats_left_has_started_counting_whats_saved_and_what_cant_be_had()
    {
        var output = new YtDlpOutput(before: 1);

        output.TakeError("ERROR: [fake] b: Private video");
        output.Take(VideoLine("Third one", 700, 4, "c"));
        Assert.Equal((4, (long?)null), (output.Count, output.Total));
        output.Take(VideoLine("Fourth one", 300, 4, "d"));

        Assert.Equal(1000, output.Total);
        Assert.Equal(["[fake] b: Private video"], output.Errors);
    }

    [Fact]
    public void Being_asked_too_much_counts_before_what_a_site_says_next_and_is_tried_again_later()
    {
        var output = new YtDlpOutput();
        output.TakeError("ERROR: [youtube] a: The current session has been rate-limited by YouTube for up to an hour.");
        output.TakeError("ERROR: [youtube] b: Video unavailable");

        var failure = output.Failure(1);

        Assert.Equal((TransferErrorKind.RateLimited, YtDlpOutput.RateLimitDelay), (failure.Kind, failure.RetryDelay));
        Assert.Contains("up to an hour", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[youtube] abc: Video unavailable. This video has been removed", TransferErrorKind.NotFound, false)]
    [InlineData("Unsupported URL: https://example.test/page", TransferErrorKind.Unsupported, false)]
    [InlineData("[youtube] abc: Sign in to confirm your age", TransferErrorKind.Unauthorized, false)]
    [InlineData("Unable to download webpage: HTTP Error 429: Too Many Requests", TransferErrorKind.RateLimited, true)]
    [InlineData("Unable to download webpage: <urlopen error [Errno -3] Temporary failure in name resolution>", TransferErrorKind.Network, true)]
    [InlineData("[generic] Something it doesn't understand", TransferErrorKind.Protocol, false)]
    [InlineData("ffmpeg exited with code 146", TransferErrorKind.Network, true)]
    public void An_error_is_the_last_yt_dlp_wrote_as_the_kind_naqel_knows(string error, TransferErrorKind kind, bool transient)
    {
        var output = new YtDlpOutput();
        output.TakeError("WARNING: something else");
        output.TakeError("ERROR: an earlier error");
        output.TakeError("ERROR: " + error);

        var failure = output.Failure(1);

        Assert.Equal((error, kind, transient), (failure.Message, failure.Kind, failure.IsTransient));
    }

    [Theory]
    [InlineData("[youtube] abc: Sign in to confirm you’re not a bot. This helps protect our community. Use --cookies-from-browser or --cookies for the authentication. See  https://github.com/yt-dlp/yt-dlp/wiki/FAQ  for how to",
        "[youtube] abc: Sign in to confirm you’re not a bot. This helps protect our community.")]
    [InlineData("[site] 1: Members first. Use --username and --password, --netrc-cmd, or --netrc (site) to provide account credentials", "[site] 1: Members first.")]
    [InlineData("[site] 1: This video is only available for registered users", "[site] 1: This video is only available for registered users")]
    public void One_that_wants_a_sign_in_says_so_without_yt_dlps_own_options(string error, string message)
    {
        var output = new YtDlpOutput();
        output.TakeError("ERROR: " + error);

        var failure = output.Failure(1);

        Assert.Equal((message, TransferErrorKind.Unauthorized, false), (failure.Message, failure.Kind, failure.IsTransient));
    }

    [Fact]
    public void Without_an_error_it_says_how_yt_dlp_exited()
    {
        Assert.Equal("yt-dlp failed (it exited with 2)", new YtDlpOutput().Failure(2).Message);
    }

    [Theory]
    [InlineData("[youtube:tab] Downloading just the video abc because of --no-playlist", true)]
    [InlineData("[youtube:tab] Downloading playlist PL1 - add --no-playlist to download just the video abc", true)]
    [InlineData("[debug] Command-line config: ['--no-playlist', '-v']", false)]
    [InlineData("WARNING: [youtube] something else", false)]
    public void It_says_whether_the_link_names_a_playlist_too(string line, bool inPlaylist)
    {
        var output = new YtDlpOutput();

        output.TakeError(line);

        Assert.Equal((inPlaylist, 0), (output.InPlaylist, output.Errors.Count));
    }

    [Theory]
    [InlineData("youtube.com\nvimeo.com", new[] { "youtube.com", "vimeo.com" })]
    [InlineData(" https://www.YouTube.com/watch?v=1 \r\n\r\nvimeo.com, twitch.tv youtube.com", new[] { "youtube.com", "vimeo.com", "twitch.tv" })]
    [InlineData("", new string[0])]
    [InlineData(null, new string[0])]
    public void The_domains_are_read_as_one_may_paste_them(string? value, string[] domains)
    {
        Assert.Equal(domains, YtDlpPlugin.SitesOf(value));
    }
}
