using System.Text.Json;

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

        Assert.True(output.Take("[naqel-video] 475961 0 Me at the zoo"));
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

        Assert.True(output.Take("[naqel-file] /downloads/work/Me at the zoo [jNQXAC9IVRw].webm"));
        Assert.Equal(["/downloads/work/Me at the zoo [jNQXAC9IVRw].webm"], output.Files);
        Assert.Equal(0, output.Rate);
        Assert.False(output.Take("[Merger] Merging formats into ..."));
    }

    [Fact]
    public void A_size_yt_dlp_doesnt_know_or_got_wrong_is_none()
    {
        var output = new YtDlpOutput();
        output.Take("[naqel-video] NA 0 A title with  spaces ");
        Assert.Equal(("A title with  spaces", (long?)null), (output.Title, output.Total));

        output.Take("[naqel-video] 100 0 Small");
        output.Take("[naqel-progress] 150 150 NA NA");
        Assert.Null(output.Total);
    }

    [Fact]
    public void A_playlist_adds_up_its_videos_and_knows_its_size_once_each_has_started()
    {
        var output = new YtDlpOutput();

        output.Take("[naqel-video] 1000 2 First one");
        output.Take("[naqel-progress] 1000 1000 NA 50");
        output.Take("[naqel-file] /work/A list/First one [a].mp4");
        Assert.Null(output.Total);
        Assert.Equal([("First one", (long?)1000, 1000L)], output.Videos);

        output.Take("[naqel-video] 500 2 Second one");
        output.Take("[naqel-progress] 200 500 NA 50");
        Assert.Equal(("Second one", (long?)1500, 1200L), (output.Title, output.Total, output.Transferred));
        Assert.Equal([("First one", (long?)1000, 1000L), ("Second one", (long?)500, 200L)], output.Videos);
        output.Take("[naqel-progress] 500 500 NA 50");
        output.Take("[naqel-file] /work/A list/Second one [b].mp4");
        Assert.Equal(["/work/A list/First one [a].mp4", "/work/A list/Second one [b].mp4"], output.Files);
        Assert.Equal(1500, output.Transferred);
    }

    [Theory]
    [InlineData("[youtube] abc: Video unavailable. This video has been removed", TransferErrorKind.NotFound, false)]
    [InlineData("Unsupported URL: https://example.test/page", TransferErrorKind.Unsupported, false)]
    [InlineData("[youtube] abc: Sign in to confirm your age", TransferErrorKind.Unauthorized, false)]
    [InlineData("Unable to download webpage: HTTP Error 429: Too Many Requests", TransferErrorKind.RateLimited, true)]
    [InlineData("Unable to download webpage: <urlopen error [Errno -3] Temporary failure in name resolution>", TransferErrorKind.Network, true)]
    [InlineData("[generic] Something it doesn't understand", TransferErrorKind.Protocol, false)]
    public void An_error_is_the_last_yt_dlp_wrote_as_the_kind_naqel_knows(string error, TransferErrorKind kind, bool transient)
    {
        var output = new YtDlpOutput();
        output.TakeError("WARNING: something else");
        output.TakeError("ERROR: an earlier error");
        output.TakeError("ERROR: " + error);

        var failure = output.Failure(1);

        Assert.Equal((error, kind, transient), (failure.Message, failure.Kind, failure.IsTransient));
    }

    [Fact]
    public void Without_an_error_it_says_how_yt_dlp_exited()
    {
        Assert.Equal("yt-dlp failed (it exited with 2)", new YtDlpOutput().Failure(2).Message);
    }

    [Theory]
    [InlineData("best", "bv*+ba/b")]
    [InlineData("1080", "bv*[height<=1080]+ba/b[height<=1080]/wv*+ba/w")]
    [InlineData("360", "bv*[height<=360]+ba/b[height<=360]/wv*+ba/w")]
    [InlineData("audio", "ba/b")]
    public void Each_quality_is_a_format_selection(string quality, string format)
    {
        Assert.Equal(format, VideoQuality.FormatOf(quality));
    }

    [Fact]
    public void Asking_isnt_a_format_selection()
    {
        Assert.Throws<ArgumentException>(() => VideoQuality.FormatOf(VideoQuality.Ask));
    }

    [Fact]
    public void A_video_is_asked_about_with_the_heights_it_has_highest_first()
    {
        using var video = JsonDocument.Parse("""
            {"formats": [
              {"vcodec": "none", "acodec": "opus", "height": null},
              {"vcodec": "avc1", "height": 360}, {"vcodec": "vp9", "height": 1080}, {"vcodec": "avc1", "height": 1080},
              {"height": 720}, {"vcodec": "none", "height": 144}
            ]}
            """);

        var choices = VideoQuality.ChoicesFor(video.RootElement);

        Assert.Equal(["best", "1080", "720", "360", "audio"], choices);
        Assert.Equal(["Best", "1080p", "720p", "360p", "Audio only"], choices.Select(VideoQuality.TitleOf));
        Assert.Equal(["best", "audio"], VideoQuality.ChoicesFor(JsonDocument.Parse("{}").RootElement));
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
