namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// What a transfer chose of a video, as yt-dlp's arguments.
/// </summary>
public sealed class DownloadChoicesTests
{
    [Theory]
    [InlineData("best", "auto", "bv*+ba/b")]
    [InlineData("1080p", "auto", "bv*[height<=1080]+ba/b[height<=1080]/wv*+ba/w")]
    [InlineData("360p", "mp4", "bv*[height<=360]+ba/b[height<=360]/wv*+ba/w")]
    [InlineData("best", "webm", "bv*[ext=webm]+ba[ext=webm]/bv*+ba/b")]
    [InlineData("720p", "webm", "bv*[height<=720][ext=webm]+ba[ext=webm]/bv*[height<=720]+ba/b[height<=720]/wv*+ba/w")]
    [InlineData("audio", "auto", "ba/b")]
    public void Each_quality_is_a_format_selection(string quality, string container, string format)
    {
        Assert.Equal(format, new DownloadChoices(quality) { Container = container }.Format);
    }

    [Theory]
    [InlineData("ask")]
    [InlineData("1080")]
    [InlineData("p")]
    [InlineData("-5p")]
    [InlineData("formats")]
    public void What_isnt_a_quality_or_has_no_format_picked_isnt_one(string quality)
    {
        Assert.Throws<ArgumentException>(() => new DownloadChoices(quality).Format);
    }

    [Fact]
    public void Formats_picked_are_taken_by_their_ids()
    {
        var choices = new DownloadChoices(VideoQuality.Formats) { VideoFormat = "hls-1080p.x" };

        Assert.Equal("bv*[format_id=hls-1080p.x]", choices.Format);
        Assert.Equal("bv*[format_id=hls-1080p.x]+ba[format_id=140]", (choices with { AudioFormat = "140" }).Format);
        // The sound alone falls back to the best, as it's the one offered first
        Assert.Equal("ba[format_id=140]/ba/b", (choices with { Quality = VideoQuality.Audio, AudioFormat = "140" }).Format);
    }

    [Theory]
    [InlineData("best", "auto", "original", new[] { "-f", "bv*+ba/b" })]
    [InlineData("best", "mp4", "mp3", new[] { "-f", "bv*+ba/b", "--merge-output-format", "mp4", "--remux-video", "mp4" })]
    [InlineData("audio", "mp4", "original", new[] { "-f", "ba/b", "--extract-audio" })]
    [InlineData("audio", "mp4", "mp3", new[] { "-f", "ba/b", "--extract-audio", "--audio-format", "mp3" })]
    public void The_file_is_saved_as_its_quality_asks(string quality, string container, string audioFile, string[] arguments)
    {
        Assert.Equal(arguments, new DownloadChoices(quality) { Container = container, AudioFile = audioFile }.Arguments);
    }

    [Fact]
    public void WebM_isnt_forced_on_what_doesnt_fit_in_one()
    {
        var arguments = new DownloadChoices(VideoQuality.Best) { Container = "webm" }.Arguments;

        Assert.Equal(["--merge-output-format", "webm/mkv"], arguments.Skip(2));
    }

    [Fact]
    public void Subtitles_go_into_a_video_but_not_into_sound_alone()
    {
        var video = new DownloadChoices(VideoQuality.Best) { Subtitles = ["de", "en-orig"] };

        Assert.Equal(["--write-subs", "--write-auto-subs", "--sub-langs", "de,en-orig", "--embed-subs"], video.Arguments.Skip(2));
        Assert.Equal(["-f", "ba/b", "--extract-audio"], (video with { Quality = VideoQuality.Audio }).Arguments);
    }

    [Fact]
    public void A_playlists_videos_are_chosen_by_their_places()
    {
        var choices = DownloadChoices.From(VideoQuality.Best, new Dictionary<string, string> { [YtDlpEngine.VideosSetting] = "1, 3,12" });

        Assert.Equal(["1", "3", "12"], choices.Videos);
        Assert.Equal(["--playlist-items", "1,3,12"], choices.Arguments.Skip(2));
        Assert.Empty(DownloadChoices.From(VideoQuality.Best, new Dictionary<string, string>()).Videos);
    }

    [Theory]
    [InlineData(YtDlpEngine.VideosSetting, "1,-2")]
    [InlineData(YtDlpEngine.VideosSetting, "1:3")]
    [InlineData(YtDlpEngine.VideoFormatSetting, "137]+ba[x")]
    [InlineData(YtDlpEngine.AudioFormatSetting, "a+b")]
    [InlineData(YtDlpEngine.SubtitlesSetting, "de,.*")]
    [InlineData(YtDlpEngine.SubtitlesSetting, "-de")]
    [InlineData(YtDlpEngine.ContainerSetting, "exe")]
    [InlineData(YtDlpEngine.AudioFileSetting, "mp4>mp3")]
    public void A_value_that_would_be_more_than_a_choice_is_refused(string key, string value)
    {
        Assert.Throws<ArgumentException>(() => DownloadChoices.From(VideoQuality.Best, new Dictionary<string, string> { [key] = value }));
    }
}
