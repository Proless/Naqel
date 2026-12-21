using System.Globalization;
using System.Text.RegularExpressions;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// What a transfer downloads of a video, and as what: its quality, or the formats picked, the file to put them in, and
/// the subtitles; from the transfer's own settings, and as yt-dlp's arguments.
/// </summary>
/// <param name="Quality">The quality (<see cref="VideoQuality"/>), but for <see cref="VideoQuality.Ask"/></param>
public sealed partial record DownloadChoices(string Quality)
{
    /// <summary>The value of <see cref="Container"/> that keeps the video in the file it comes in.</summary>
    public const string AnyContainer = "auto";

    /// <summary>The value of <see cref="AudioFile"/> that keeps the sound as it comes.</summary>
    public const string OriginalAudio = "original";

    /// <summary>The files a video can be saved as; WebM only where it has formats that fit in one.</summary>
    public static IReadOnlyList<string> Containers { get; } = [AnyContainer, "mp4", "mkv", "webm"];

    /// <summary>The files the sound alone can be saved as.</summary>
    public static IReadOnlyList<string> AudioFiles { get; } = [OriginalAudio, "m4a", "mp3", "opus"];

    /// <summary>The id of the format to take the picture from, for <see cref="VideoQuality.Formats"/>.</summary>
    public string? VideoFormat { get; init; }

    /// <summary>The id of the format to take the sound from, for <see cref="VideoQuality.Formats"/> and <see cref="VideoQuality.Audio"/>.</summary>
    public string? AudioFormat { get; init; }

    /// <summary>The kind of file to save a video as, one of <see cref="Containers"/>.</summary>
    public string Container { get; init; } = AnyContainer;

    /// <summary>The kind of file to save the sound alone as, one of <see cref="AudioFiles"/>.</summary>
    public string AudioFile { get; init; } = OriginalAudio;

    /// <summary>Which of a playlist's videos to download, by their places in it, from 1; empty for all.</summary>
    public IReadOnlyList<string> Videos { get; init; } = [];

    /// <summary>The languages of the subtitles to put into the video's file.</summary>
    public IReadOnlyList<string> Subtitles { get; init; } = [];

    /// <summary>Whether an id, such as a format's or a language's, is one yt-dlp takes as it is, rather than as an expression.</summary>
    public static bool IsPlainId(string id) => PlainId().IsMatch(id);

    /// <summary>
    /// The choices a transfer's own settings make, with <paramref name="quality"/> as found out for it.
    /// </summary>
    /// <exception cref="ArgumentException">A setting has a value it can't have</exception>
    public static DownloadChoices From(string quality, IReadOnlyDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(quality);
        ArgumentNullException.ThrowIfNull(settings);
        var choices = new DownloadChoices(quality)
        {
            VideoFormat = settings.GetValueOrDefault(YtDlpEngine.VideoFormatSetting) is { Length: > 0 } video ? video : null,
            AudioFormat = settings.GetValueOrDefault(YtDlpEngine.AudioFormatSetting) is { Length: > 0 } audio ? audio : null,
            Container = settings.GetValueOrDefault(YtDlpEngine.ContainerSetting) ?? AnyContainer,
            AudioFile = settings.GetValueOrDefault(YtDlpEngine.AudioFileSetting) ?? OriginalAudio,
            Subtitles = (settings.GetValueOrDefault(YtDlpEngine.SubtitlesSetting) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Videos = (settings.GetValueOrDefault(YtDlpEngine.VideosSetting) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        };
        if (choices.Videos.Any(place => !int.TryParse(place, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1))
        {
            throw new ArgumentException($"'{string.Join(',', choices.Videos)}' aren't places of videos in a playlist");
        }
        // Each goes into an expression of yt-dlp's, which must not take it for more than it is
        foreach (var id in choices.Subtitles.Append(choices.VideoFormat).Append(choices.AudioFormat).OfType<string>().Where(id => !IsPlainId(id)))
        {
            throw new ArgumentException($"'{id}' isn't a format or a language yt-dlp takes");
        }
        if (!Containers.Contains(choices.Container) || !AudioFiles.Contains(choices.AudioFile))
        {
            throw new ArgumentException($"A video can't be saved as '{(Containers.Contains(choices.Container) ? choices.AudioFile : choices.Container)}'");
        }
        return choices;
    }

    /// <summary>
    /// yt-dlp's selection of formats: the best, the best up to a height or else the smallest there is, the best sound, or
    /// those picked.
    /// </summary>
    /// <exception cref="ArgumentException">The quality isn't one, or no format was picked</exception>
    public string Format
    {
        get
        {
            var audio = AudioFormat is { } id ? $"ba[format_id={id}]" : "ba";
            switch (Quality)
            {
                case VideoQuality.Audio:
                    return AudioFormat == null ? "ba/b" : audio + "/ba/b";
                case VideoQuality.Formats:
                    var video = VideoFormat is { } picture ? $"bv*[format_id={picture}]" : throw new ArgumentException("No format was picked for the video");
                    // A picture that has its own sound may be all there is
                    return AudioFormat == null ? video : $"{video}+{audio}";
                case VideoQuality.Best:
                    return Webm("") + "bv*+ba/b";
                default:
                    var height = VideoQuality.HeightOf(Quality) ?? throw new ArgumentException($"{Quality} isn't a quality");
                    var most = $"[height<={height}]";
                    return $"{Webm(most)}bv*{most}+ba/b{most}/wv*+ba/w";
            }
        }
    }

    /// <summary>yt-dlp's arguments for them.</summary>
    /// <exception cref="ArgumentException">The quality isn't one, or no format was picked</exception>
    public IReadOnlyList<string> Arguments
    {
        get
        {
            List<string> arguments = ["-f", Format];
            if (Videos.Count > 0)
            {
                arguments.AddRange(["--playlist-items", string.Join(',', Videos)]);
            }
            if (Quality == VideoQuality.Audio)
            {
                arguments.Add("--extract-audio");
                if (AudioFile != OriginalAudio)
                {
                    arguments.AddRange(["--audio-format", AudioFile]);
                }
                return arguments;
            }
            if (Container == "webm")
            {
                // Only some formats fit in WebM; the others go into Matroska, which holds any
                arguments.AddRange(["--merge-output-format", "webm/mkv"]);
            }
            else if (Container != AnyContainer)
            {
                arguments.AddRange(["--merge-output-format", Container, "--remux-video", Container]);
            }
            if (Subtitles.Count > 0)
            {
                // The video's own, and those made from its sound where there are no others in the language
                arguments.AddRange(["--write-subs", "--write-auto-subs", "--sub-langs", string.Join(',', Subtitles), "--embed-subs"]);
            }
            return arguments;
        }
    }

    // Formats that fit in WebM first, where that's the file wanted
    private string Webm(string filter) => Container == "webm" ? $"bv*{filter}[ext=webm]+ba[ext=webm]/" : "";

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._-]*$")]
    private static partial Regex PlainId();
}
