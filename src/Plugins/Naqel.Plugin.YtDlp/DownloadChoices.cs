using System.Globalization;
using System.Text.RegularExpressions;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// What a transfer downloads of a video, and as what: its quality, or the formats picked, the file to put them in, the
/// subtitles, which part of it, and what its preset says besides; from the transfer's own settings and its preset, and as
/// yt-dlp's arguments.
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
    public string Container => Preset.Container;

    /// <summary>The kind of file to save the sound alone as, one of <see cref="AudioFiles"/>.</summary>
    public string AudioFile => Preset.AudioFile;

    /// <summary>Which of a playlist's videos to download, by their places in it, from 1; empty for all.</summary>
    public IReadOnlyList<string> Videos { get; init; } = [];

    /// <summary>The languages of the subtitles to put into the video's file, or <c>null</c> for the preset's, where it has them.</summary>
    public IReadOnlyList<string>? Subtitles { get; init; }

    /// <summary>Where in the video to start, in seconds, or <c>null</c> for its start.</summary>
    public double? From { get; init; }

    /// <summary>Where in the video to end, in seconds, or <c>null</c> for its end.</summary>
    public double? To { get; init; }

    /// <summary>Whether it's only a part of the video.</summary>
    public bool IsPart => From != null || To != null;

    /// <summary>The preset, with what the transfer chooses itself instead.</summary>
    public Preset Preset { get; init; } = new(Preset.None, "");

    /// <summary>yt-dlp's own options, which come last, so they win over what the fields say.</summary>
    public ExtraOptions Extra { get; init; } = ExtraOptions.None;

    /// <summary>Whether the subtitles are kept as files of their own.</summary>
    public bool KeepsSubtitles => Preset.Beside.Contains("subtitles") || Extra.Has("--write-subs") || Extra.Has("--write-auto-subs");

    /// <summary>Whether an id, such as a format's or a language's, is one yt-dlp takes as it is, rather than as an expression.</summary>
    public static bool IsPlainId(string id) => PlainId().IsMatch(id);

    /// <summary>
    /// The choices a transfer's own settings make, with <paramref name="quality"/> as found out for it, and else its preset's.
    /// </summary>
    /// <exception cref="ArgumentException">A setting has a value it can't have</exception>
    public static DownloadChoices Of(string quality, IReadOnlyDictionary<string, string> settings, Preset? preset = null)
    {
        preset = (preset ?? new Preset(Preset.None, "")).With(settings);
        preset.Check();
        ArgumentNullException.ThrowIfNull(quality);
        ArgumentNullException.ThrowIfNull(settings);
        var choices = new DownloadChoices(quality)
        {
            VideoFormat = settings.GetValueOrDefault(YtDlpEngine.VideoFormatSetting) is { Length: > 0 } video ? video : null,
            AudioFormat = settings.GetValueOrDefault(YtDlpEngine.AudioFormatSetting) is { Length: > 0 } audio ? audio : null,
            Subtitles = settings.GetValueOrDefault(YtDlpEngine.SubtitlesSetting)?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            From = TimeOf(settings.GetValueOrDefault(YtDlpEngine.FromSetting)),
            To = TimeOf(settings.GetValueOrDefault(YtDlpEngine.ToSetting)),
            Preset = preset,
            Extra = ExtraOptions.Parse(preset.Options),
            Videos = (settings.GetValueOrDefault(YtDlpEngine.VideosSetting) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        };
        if (choices.Videos.Any(place => !int.TryParse(place, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1))
        {
            throw new ArgumentException($"'{string.Join(',', choices.Videos)}' aren't places of videos in a playlist");
        }
        // Each goes into an expression of yt-dlp's, which must not take it for more than it is
        foreach (var id in (choices.Subtitles ?? []).Append(choices.VideoFormat).Append(choices.AudioFormat).OfType<string>().Where(id => !IsPlainId(id)))
        {
            throw new ArgumentException($"'{id}' isn't a format or a language yt-dlp takes");
        }
        if (!Containers.Contains(choices.Container) || !AudioFiles.Contains(choices.AudioFile))
        {
            throw new ArgumentException($"A video can't be saved as '{(Containers.Contains(choices.Container) ? choices.AudioFile : choices.Container)}'");
        }
        return choices.To <= (choices.From ?? 0) ? throw new RefusedChoiceException("notAPart", "The part to download ends before it starts") : choices;
    }

    /// <summary>
    /// A time in a video in seconds, from seconds, <c>1:30</c> or <c>1:02:30</c>, or <c>null</c> for none.
    /// </summary>
    /// <exception cref="RefusedChoiceException">It isn't a time</exception>
    public static double? TimeOf(string? time)
    {
        if (string.IsNullOrWhiteSpace(time))
        {
            return null;
        }
        return Time().IsMatch(time.Trim())
            ? time.Trim().Split(':').Aggregate(0.0, (seconds, part) => seconds * 60 + double.Parse(part, CultureInfo.InvariantCulture))
            : throw new RefusedChoiceException("notATime", "{time} isn't a time in the video, such as 1:30", ("time", time.Trim()));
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
            // One that's in the file wanted already needn't be converted, which costs some of it
            var fitting = AudioFile switch
            {
                "m4a" => "[acodec^=mp4a]",
                "mp3" => "[acodec^=mp3]",
                "opus" => "[acodec=opus]",
                _ => ""
            };
            // In the language wanted, where there's one
            var language = Preset.AudioLanguage is { } wanted and not Preset.AnyLanguage ? $"[language~='^{Regex.Escape(wanted)}(-|$)']" : "";
            switch (Quality)
            {
                case VideoQuality.Audio:
                    return AudioFormat != null ? audio + "/ba/b"
                        : string.Join('/', new[] { fitting + language, language, fitting }.Where(filter => filter.Length > 0).Distinct().Select(filter => "ba" + filter).Append("ba/b"));
                case VideoQuality.Formats:
                    var video = VideoFormat is { } picture ? $"bv*[format_id={picture}]" : throw new ArgumentException("No format was picked for the video");
                    // A picture that has its own sound may be all there is
                    return AudioFormat == null ? video : $"{video}+{audio}";
                case VideoQuality.Best:
                    return Pairs("", language) + "/b";
                default:
                    var height = VideoQuality.HeightOf(Quality) ?? throw new ArgumentException($"{Quality} isn't a quality");
                    var most = $"[height<={height}]";
                    // The smallest where none is that low, which is the last in the order asked for: of the codec preferred
                    // first, as the last of all has another
                    return $"{Pairs(most, language)}/b{most}/{(Preferred is { Length: > 0 } preferred ? $"wv*{preferred}+ba/" : "")}wv*+ba/w";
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
            if (Order is { Length: > 0 } order)
            {
                arguments.AddRange(["-S", order]);
            }
            if (IsPart)
            {
                arguments.AddRange(["--download-sections", string.Create(CultureInfo.InvariantCulture, $"*{From ?? 0}-{(To is { } end ? end.ToString(CultureInfo.InvariantCulture) : "inf")}")]);
            }
            if (Videos.Count > 0)
            {
                arguments.AddRange(["--playlist-items", string.Join(',', Videos)]);
            }
            if (Quality == VideoQuality.Audio)
            {
                arguments.Add("--extract-audio");
                if (AudioFile != OriginalAudio)
                {
                    // The best there is, where it's converted
                    arguments.AddRange(["--audio-format", AudioFile, "--audio-quality", "0"]);
                }
                if (Preset.Beside.Contains("subtitles"))
                {
                    // Such as a song's words, beside its sound
                    arguments.AddRange(["--write-subs", "--sub-langs", Languages]);
                }
                arguments.AddRange([.. Embedded, .. Extra.Arguments]);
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
            else if (Preset.Cover)
            {
                // As it comes, but for what can't hold a cover
                arguments.AddRange(["--remux-video", "mp4>mp4/m4v>mp4/mov>mov/mkv"]);
            }
            if (Subtitles is { Count: > 0 })
            {
                // The video's own, and those made from its sound where there are no others in the language
                arguments.AddRange(["--write-subs", "--write-auto-subs", "--sub-langs", string.Join(',', Subtitles), "--embed-subs"]);
            }
            else if (Subtitles == null && Preset.Subtitles.Count > 0)
            {
                // Those the video has; made from its sound, they'd be translated into each
                arguments.AddRange(["--write-subs", "--sub-langs", Languages, "--embed-subs"]);
            }
            else if (Preset.Beside.Contains("subtitles"))
            {
                arguments.AddRange(["--write-subs", "--sub-langs", Languages]);
            }
            arguments.AddRange([.. Embedded, .. Extra.Arguments]);
            return arguments;
        }
    }

    // The preset's languages, in any variety of each, or every one, but for the chats some sites list among them
    private string Languages => Preset.Subtitles.Count == 0 || Preset.Subtitles.Contains(Preset.AllSubtitles)
        ? "all,-live_chat,-rechat,-danmaku"
        : string.Join(',', Preset.Subtitles.Select(language => $"{Regex.Escape(language)}(-.*)?"));

    // What to prefer among the formats, before what yt-dlp would
    private string? Order
    {
        get
        {
            if (Quality is VideoQuality.Audio or VideoQuality.Formats)
            {
                return null;
            }
            List<string> order = [];
            if (Preset.Codec != Preset.AnyCodec)
            {
                order.Add("vcodec:" + Preset.Codec);
            }
            if (Preset.StandardRange)
            {
                order.Add("hdr:sdr");
            }
            if (Preset.Codec == "h264")
            {
                // What plays it everywhere plays this sound everywhere
                order.Add("acodec:aac");
            }
            return string.Join(',', order);
        }
    }

    // The formats the preset prefers, where they're filtered rather than ordered
    private string Preferred => (Preset.Codec switch
    {
        "h264" => "[vcodec~='^(avc|h264)']",
        "h265" => "[vcodec~='^(hev|hvc|h265)']",
        "vp9" => "[vcodec~='^vp0?9']",
        "av01" => "[vcodec~='^av0?1']",
        _ => ""
    }) + (Preset.StandardRange ? "[dynamic_range!~=?'^(HDR|DV|HLG)']" : "");

    // What the preset puts into the file, cuts out, and keeps beside it
    private IEnumerable<string> Embedded
    {
        get
        {
            List<string> arguments = [];
            if (Preset.Cover && (Quality == VideoQuality.Audio || Container != "webm"))
            {
                arguments.Add("--embed-thumbnail");
            }
            if (Preset.Details)
            {
                arguments.Add("--embed-metadata");
            }
            var segments = string.Join(',', Preset.SegmentsOf.Where(Preset.SegmentKinds.ContainsKey));
            var marks = Preset.Segments == Preset.MarkSegments && segments.Length > 0;
            if (Preset.Chapters || marks)
            {
                arguments.Add("--embed-chapters");
            }
            else if (Preset.Details)
            {
                // Which would bring them along
                arguments.Add("--no-embed-chapters");
            }
            if (marks)
            {
                arguments.AddRange(["--sponsorblock-mark", segments]);
            }
            else if (Preset.Segments == Preset.RemoveSegments && segments.Length > 0)
            {
                arguments.AddRange(["--sponsorblock-remove", segments]);
            }
            if (Preset.Split)
            {
                arguments.Add("--split-chapters");
            }
            foreach (var (kind, option) in new[] { ("thumbnail", "--write-thumbnail"), ("description", "--write-description"), ("info", "--write-info-json") })
            {
                if (Preset.Beside.Contains(kind))
                {
                    arguments.Add(option);
                }
            }
            return arguments;
        }
    }

    // A picture and a sound: in the language wanted first, and those that fit in WebM, where that's the file wanted
    private string Pairs(string filter, string language) => string.Join('/', new[] { language, "" }.Distinct().SelectMany(sound =>
        Container == "webm" ? [$"bv*{filter}[ext=webm]+ba[ext=webm]{sound}", $"bv*{filter}+ba{sound}"] : new[] { $"bv*{filter}+ba{sound}" }));

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._-]*$")]
    private static partial Regex PlainId();

    [GeneratedRegex(@"^\d{1,6}(:[0-5]?\d){0,2}(\.\d{1,3})?$")]
    private static partial Regex Time();
}

/// <summary>
/// A choice of a transfer's, a preset's or the settings' that can't be, worded in the plugin's catalogs.
/// </summary>
/// <param name="key">The message's key there, among its messages</param>
/// <param name="english">The message in English, each argument as <c>{name}</c></param>
/// <param name="arguments">Its arguments</param>
public sealed class RefusedChoiceException(string key, string english, params (string Name, string Value)[] arguments)
    : ArgumentException(arguments.Aggregate(english, (text, argument) => text.Replace($"{{{argument.Name}}}", argument.Value, StringComparison.Ordinal)))
{
    /// <summary>The message's key in the plugin's catalogs.</summary>
    public string Key { get; } = "messages." + key;

    /// <summary>The message's arguments.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; } = arguments.ToDictionary(argument => argument.Name, argument => argument.Value);

    /// <summary>The message in Naqel's language.</summary>
    public string Worded(IPluginLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer.Format(key, english, Arguments.ToDictionary(argument => argument.Key, argument => (object?)argument.Value));
    }
}
