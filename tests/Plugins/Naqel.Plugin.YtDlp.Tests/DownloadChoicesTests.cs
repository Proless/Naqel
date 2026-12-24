namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// What a transfer chose of a video, as yt-dlp's arguments.
/// </summary>
public sealed class DownloadChoicesTests
{
    private static Preset Saved(string container, string audioFile = "original") => new(Preset.None, "") { Container = container, AudioFile = audioFile };

    [Theory]
    [InlineData("best", "auto", "bv*+ba/b")]
    [InlineData("1080p", "auto", "bv*[height<=1080]+ba/b[height<=1080]/wv*+ba/w")]
    [InlineData("360p", "mp4", "bv*[height<=360]+ba/b[height<=360]/wv*+ba/w")]
    [InlineData("best", "webm", "bv*[ext=webm]+ba[ext=webm]/bv*+ba/b")]
    [InlineData("720p", "webm", "bv*[height<=720][ext=webm]+ba[ext=webm]/bv*[height<=720]+ba/b[height<=720]/wv*+ba/w")]
    [InlineData("audio", "auto", "ba/b")]
    public void Each_quality_is_a_format_selection(string quality, string container, string format)
    {
        Assert.Equal(format, new DownloadChoices(quality) { Preset = Saved(container) }.Format);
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
    [InlineData("audio", "mp4", "mp3", new[] { "-f", "ba[acodec^=mp3]/ba/b", "--extract-audio", "--audio-format", "mp3", "--audio-quality", "0" })]
    public void The_file_is_saved_as_its_quality_asks(string quality, string container, string audioFile, string[] arguments)
    {
        Assert.Equal(arguments, new DownloadChoices(quality) { Preset = Saved(container, audioFile) }.Arguments);
    }

    [Fact]
    public void A_preset_says_what_a_transfer_doesnt_choose_itself()
    {
        var preset = new Preset("own", "Mine")
        {
            Codec = "h264", StandardRange = true, Container = "mkv", AudioFile = "m4a", Subtitles = ["en", "pt"], Cover = true, Details = true, Chapters = true
        };

        Assert.Equal(["-f", "bv*+ba/b", "-S", "vcodec:h264,hdr:sdr,acodec:aac", "--merge-output-format", "mkv", "--remux-video", "mkv",
            "--write-subs", "--sub-langs", "en(-.*)?,pt(-.*)?", "--embed-subs", "--embed-thumbnail", "--embed-metadata", "--embed-chapters"], Arguments(VideoQuality.Best));
        // Its codec and its subtitles aren't for the sound, whose format needs no converting
        Assert.Equal(["-f", "ba[acodec^=mp4a]/ba/b", "--extract-audio", "--audio-format", "m4a", "--audio-quality", "0", "--embed-thumbnail", "--embed-metadata", "--embed-chapters"], Arguments(VideoQuality.Audio));
        // What the transfer chose wins, also no subtitles at all
        Assert.Equal(["-f", "bv*[ext=webm]+ba[ext=webm]/bv*+ba/b", "-S", "vcodec:h264,hdr:sdr,acodec:aac", "--merge-output-format", "webm/mkv", "--embed-metadata", "--embed-chapters"],
            Arguments(VideoQuality.Best, (YtDlpEngine.ContainerSetting, "webm"), (YtDlpEngine.SubtitlesSetting, "")));

        IReadOnlyList<string> Arguments(string quality, params (string Key, string Value)[] settings) =>
            DownloadChoices.Of(quality, settings.ToDictionary(setting => setting.Key, setting => setting.Value), preset).Arguments;
    }

    [Theory]
    [InlineData("h264", true, "wv*[vcodec~='^(avc|h264)'][dynamic_range!~=?'^(HDR|DV|HLG)']+ba/wv*+ba/w")]
    [InlineData("av01", false, "wv*[vcodec~='^av0?1']+ba/wv*+ba/w")]
    [InlineData("any", true, "wv*[dynamic_range!~=?'^(HDR|DV|HLG)']+ba/wv*+ba/w")]
    [InlineData("any", false, "wv*+ba/w")]
    public void The_smallest_where_none_is_low_enough_has_the_codec_preferred(string codec, bool standardRange, string smallest) => Assert.Equal(
        "bv*[height<=480]+ba/b[height<=480]/" + smallest,
        DownloadChoices.Of("480p", new Dictionary<string, string>(), new Preset("own", "Mine") { Codec = codec, StandardRange = standardRange }).Format);

    [Theory]
    [InlineData(true, false, "keep", new[] { "--remux-video", "mp4>mp4/m4v>mp4/mov>mov/mkv", "--embed-thumbnail" })]
    [InlineData(false, true, "keep", new[] { "--embed-metadata", "--no-embed-chapters" })]
    [InlineData(false, false, "remove", new[] { "--sponsorblock-remove", "sponsor,intro" })]
    [InlineData(false, true, "mark", new[] { "--embed-metadata", "--embed-chapters", "--sponsorblock-mark", "sponsor,intro" })]
    public void What_a_preset_puts_into_the_file_or_cuts_out(bool cover, bool details, string segments, string[] arguments)
    {
        var preset = new Preset("own", "Mine") { Cover = cover, Details = details, Segments = segments, SegmentsOf = ["sponsor", "intro", "all"] };

        Assert.Equal(arguments, DownloadChoices.Of(VideoQuality.Best, new Dictionary<string, string>(), preset).Arguments.Skip(2));
    }

    [Fact]
    public void Every_language_is_every_one_but_the_chats()
    {
        var arguments = DownloadChoices.Of(VideoQuality.Best, new Dictionary<string, string>(), Preset.BuiltIn.Single(preset => preset.Id == "archive")).Arguments;

        Assert.Equal("all,-live_chat,-rechat,-danmaku", FakeYtDlp.ValueOf(arguments, "--sub-langs"));
        Assert.DoesNotContain("--write-auto-subs", arguments);
    }

    [Theory]
    [InlineData("90", null, "*90-inf")]
    [InlineData("1:30", "2:00", "*90-120")]
    [InlineData(null, "1:02:03.25", "*0-3723.25")]
    public void A_part_is_from_a_time_to_another(string? from, string? to, string section)
    {
        var choices = DownloadChoices.Of(VideoQuality.Best, new Dictionary<string, string> { [YtDlpEngine.FromSetting] = from ?? "", [YtDlpEngine.ToSetting] = to ?? " " });

        Assert.Equal((section, true), (FakeYtDlp.ValueOf(choices.Arguments, "--download-sections"), choices.IsPart));
    }

    [Theory]
    [InlineData("soon", "", "messages.notATime")]
    [InlineData("1:75", "", "messages.notATime")]
    [InlineData("-5", "", "messages.notATime")]
    [InlineData("1:30", "1:30", "messages.notAPart")]
    [InlineData("", "0", "messages.notAPart")]
    public void What_isnt_a_part_is_refused(string from, string to, string key) =>
        Assert.Equal(key, Assert.Throws<RefusedChoiceException>(() =>
            DownloadChoices.Of(VideoQuality.Best, new Dictionary<string, string> { [YtDlpEngine.FromSetting] = from, [YtDlpEngine.ToSetting] = to })).Key);

    [Fact]
    public void WebM_isnt_forced_on_what_doesnt_fit_in_one()
    {
        var arguments = new DownloadChoices(VideoQuality.Best) { Preset = Saved("webm") }.Arguments;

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
        var choices = DownloadChoices.Of(VideoQuality.Best, new Dictionary<string, string> { [YtDlpEngine.VideosSetting] = "1, 3,12" });

        Assert.Equal(["1", "3", "12"], choices.Videos);
        Assert.Equal(["--playlist-items", "1,3,12"], choices.Arguments.Skip(2));
        Assert.Empty(DownloadChoices.Of(VideoQuality.Best, new Dictionary<string, string>()).Videos);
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
        Assert.ThrowsAny<ArgumentException>(() => DownloadChoices.Of(VideoQuality.Best, new Dictionary<string, string> { [key] = value }));
    }
}
