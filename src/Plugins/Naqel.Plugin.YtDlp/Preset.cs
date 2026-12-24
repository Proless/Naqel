using System.Text.Json.Serialization;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// How a video is downloaded and saved, chosen at once: its quality and codec, the kind of file and what goes into it,
/// what's cut out, and its name. Naqel has some of its own (<see cref="BuiltIn"/>), and the user adds others as entries of
/// the plugin's (<see cref="Kind"/>). What a transfer chooses itself, such as another quality, wins over its preset.
/// </summary>
/// <param name="Id">Its id: a name for Naqel's own, the entry's for the user's</param>
/// <param name="Title">Its name, to show</param>
public sealed record Preset(string Id, string Title)
{
    /// <summary>The kind of entry the user's presets are.</summary>
    public const string KindName = "preset";

    /// <summary>The value of a transfer's preset for none, also where the user has one for every transfer.</summary>
    public const string None = "none";

    /// <summary>The value of <see cref="Quality"/> that leaves it to the plugin's setting.</summary>
    public const string AsSetting = "setting";

    /// <summary>The value of <see cref="Codec"/> for the best there is, whichever.</summary>
    public const string AnyCodec = "any";

    /// <summary>The value of <see cref="Subtitles"/> for every language there is.</summary>
    public const string AllSubtitles = "all";

    /// <summary>The value of <see cref="Segments"/> that leaves them in the video.</summary>
    public const string KeepSegments = "keep";

    /// <summary>The value of <see cref="Segments"/> that marks them as chapters.</summary>
    public const string MarkSegments = "mark";

    /// <summary>The value of <see cref="Segments"/> that cuts them out.</summary>
    public const string RemoveSegments = "remove";

    private const string QualityKey = "quality";
    private const string CodecKey = "codec";
    private const string StandardRangeKey = "sdr";
    private const string ContainerKey = "container";
    private const string AudioFileKey = "audioFile";
    private const string SubtitlesKey = "subtitles";
    private const string CoverKey = "cover";
    private const string DetailsKey = "details";
    private const string ChaptersKey = "chapters";
    private const string SegmentsKey = "segments";
    private const string SegmentKindsKey = "segmentKinds";
    private const string NameKey = "name";
    private const string DefaultKey = "default";

    /// <summary>The codecs to prefer, by yt-dlp's names for them.</summary>
    public static IReadOnlyList<string> Codecs { get; } = [AnyCodec, "h264", "h265", "vp9", "av01"];

    /// <summary>The kinds of segments SponsorBlock knows that can be cut out, by its names for them.</summary>
    public static IReadOnlyDictionary<string, string> SegmentKinds { get; } = new Dictionary<string, string>
    {
        ["sponsor"] = "Sponsors",
        ["selfpromo"] = "Self-promotion",
        ["interaction"] = "Reminders to subscribe",
        ["intro"] = "Intros",
        ["outro"] = "Credits and end cards",
        ["preview"] = "Previews and recaps",
        ["hook"] = "Greetings and hooks",
        ["filler"] = "Digressions",
        ["music_offtopic"] = "Parts of music videos without music"
    };

    /// <summary>
    /// Naqel's own: music, a video any device plays, and one to keep with all there is to it.
    /// </summary>
    public static IReadOnlyList<Preset> BuiltIn { get; } =
    [
        new("music", "Music") { Quality = VideoQuality.Audio, AudioFile = "m4a", Cover = true, Details = true, Chapters = true, Name = "{title}" },
        new("anywhere", "Plays everywhere") { Quality = VideoQuality.OfHeight(1080), Codec = "h264", StandardRange = true, Container = "mp4", Cover = true, Details = true, Chapters = true },
        new("archive", "Archive") { Quality = VideoQuality.Best, Container = "mkv", Subtitles = [AllSubtitles], Cover = true, Details = true, Chapters = true }
    ];

    /// <summary>The quality (<see cref="VideoQuality"/>), or <see cref="AsSetting"/>.</summary>
    public string Quality { get; init; } = AsSetting;

    /// <summary>The codec to prefer, one of <see cref="Codecs"/>.</summary>
    public string Codec { get; init; } = AnyCodec;

    /// <summary>Whether to leave out HDR, where there's a picture without it.</summary>
    public bool StandardRange { get; init; }

    /// <summary>The kind of file to save a video as (<see cref="DownloadChoices.Containers"/>).</summary>
    public string Container { get; init; } = DownloadChoices.AnyContainer;

    /// <summary>The kind of file to save the sound alone as (<see cref="DownloadChoices.AudioFiles"/>).</summary>
    public string AudioFile { get; init; } = DownloadChoices.OriginalAudio;

    /// <summary>The languages of the subtitles to put into the video's file, where it has them, or <see cref="AllSubtitles"/>.</summary>
    public IReadOnlyList<string> Subtitles { get; init; } = [];

    /// <summary>Whether to put the thumbnail into the file, as its cover.</summary>
    public bool Cover { get; init; }

    /// <summary>Whether to put its title, channel, date and description into the file.</summary>
    public bool Details { get; init; }

    /// <summary>Whether to put its chapters into the file.</summary>
    public bool Chapters { get; init; }

    /// <summary>What to do with the segments SponsorBlock knows of <see cref="SegmentsOf"/>.</summary>
    public string Segments { get; init; } = KeepSegments;

    /// <summary>Which kinds of segments (<see cref="SegmentKinds"/>).</summary>
    public IReadOnlyList<string> SegmentsOf { get; init; } = [];

    /// <summary>How to name the file (<see cref="VideoName"/>).</summary>
    public string Name { get; init; } = VideoName.Default;

    /// <summary>Whether it's for every transfer that doesn't choose another, or none.</summary>
    public bool IsDefault { get; init; }

    /// <summary>Whether it's for the sound alone.</summary>
    [JsonIgnore]
    public bool IsAudio => Quality == VideoQuality.Audio;

    /// <summary>Whether it wants a video's subtitles in <paramref name="language"/>, as the video names it, such as <c>en-GB</c>.</summary>
    public bool Wants(string language)
    {
        ArgumentNullException.ThrowIfNull(language);
        return Subtitles.Any(wanted => wanted == AllSubtitles || language.Equals(wanted, StringComparison.OrdinalIgnoreCase) || language.StartsWith(wanted + "-", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What the user sets a preset of their own up with.</summary>
    public static EntryKind Kind { get; } = Define();

    /// <summary>
    /// The user's preset an entry of the kind is.
    /// </summary>
    public static Preset Of(PluginEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Of(entry.Id, entry.Name, entry.Values);
    }

    private static Preset Of(string id, string title, IReadOnlyDictionary<string, string> values)
    {
        return new Preset(id, title)
        {
            Quality = Text(QualityKey) ?? AsSetting,
            Codec = Text(CodecKey) ?? AnyCodec,
            StandardRange = IsOn(StandardRangeKey),
            Container = Text(ContainerKey) ?? DownloadChoices.AnyContainer,
            AudioFile = Text(AudioFileKey) ?? DownloadChoices.OriginalAudio,
            Subtitles = Split(SubtitlesKey, ',', ' ', ';', '\n'),
            Cover = IsOn(CoverKey),
            Details = IsOn(DetailsKey),
            Chapters = IsOn(ChaptersKey),
            Segments = Text(SegmentsKey) ?? KeepSegments,
            SegmentsOf = Split(SegmentKindsKey, ','),
            Name = Text(NameKey) ?? VideoName.Default,
            IsDefault = IsOn(DefaultKey)
        };

        string? Text(string key) => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

        bool IsOn(string key) => Text(key) == "true";

        string[] Split(string key, params char[] by) => (Text(key) ?? "").Split(by, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// Refuses an entry's values no video can be downloaded with: a language that isn't one, or a name that names nothing.
    /// </summary>
    /// <exception cref="ArgumentException">It says, in Naqel's language, what's wrong</exception>
    public static void Check(IReadOnlyDictionary<string, string> values, IPluginLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(localizer);
        var preset = Of("", "", values);
        if (preset.Subtitles.FirstOrDefault(language => !DownloadChoices.IsPlainId(language)) is { } language)
        {
            throw new ArgumentException(localizer.Format("notALanguage", "{language} isn't a language's code, such as en", new Dictionary<string, object?> { ["language"] = language }));
        }
        VideoName.Check(preset.Name, localizer);
    }

    private static EntryKind Define()
    {
        IReadOnlyList<string> qualities = [AsSetting, .. VideoQuality.Choices.Where(quality => quality != VideoQuality.Ask)];
        var qualityTitles = VideoQuality.ChoiceTitles.Where(title => title.Key != VideoQuality.Ask).ToDictionary();
        qualityTitles[AsSetting] = "As in the settings";
        // As in the settings can be either
        var video = new SettingCondition(QualityKey, [.. qualities.Where(quality => quality != VideoQuality.Audio)]);
        var audio = new SettingCondition(QualityKey, [AsSetting, VideoQuality.Audio]);
        return new EntryKind(KindName, "Preset",
        [
            new(QualityKey, "Quality", SettingKind.Choice) { Default = AsSetting, Choices = qualities, ChoiceTitles = qualityTitles },
            new(CodecKey, "Codec", SettingKind.Choice)
            {
                Description = "Where the video has it, even at a lower resolution. Every device plays H.264; AV1 is the smallest.",
                Default = AnyCodec,
                Choices = Codecs,
                ChoiceTitles = new Dictionary<string, string> { [AnyCodec] = "Any", ["h264"] = "H.264", ["h265"] = "H.265", ["vp9"] = "VP9", ["av01"] = "AV1" },
                ShownWhen = video
            },
            new(ContainerKey, "Save as", SettingKind.Choice)
            {
                Default = DownloadChoices.AnyContainer,
                Choices = DownloadChoices.Containers,
                ChoiceTitles = new Dictionary<string, string> { [DownloadChoices.AnyContainer] = "As it comes" },
                ShownWhen = video
            },
            new(AudioFileKey, "Save audio as", SettingKind.Choice)
            {
                Default = DownloadChoices.OriginalAudio,
                Choices = DownloadChoices.AudioFiles,
                ChoiceTitles = new Dictionary<string, string> { [DownloadChoices.OriginalAudio] = "As it comes" },
                ShownWhen = audio
            },
            new(SubtitlesKey, "Subtitles", SettingKind.Text)
            {
                Description = "The codes of the languages to put into the file, such as en, de, or all.",
                ShownWhen = video
            },
            new(NameKey, "File name", SettingKind.Text)
            {
                Description = "Of {title}, {artist}, {channel}, {date}, {number} in the playlist, {site} and {id}; a / makes a folder.",
                Default = VideoName.Default
            },
            new(StandardRangeKey, "No HDR", SettingKind.Boolean) { Description = "For screens that don't show it well.", Default = "false", ShownWhen = video },
            new(CoverKey, "Cover", SettingKind.Boolean) { Description = "Puts the thumbnail into the file. WebM can't hold one.", Default = "true" },
            new(DetailsKey, "Details", SettingKind.Boolean) { Description = "Puts the title, channel, date and description into the file.", Default = "true" },
            new(ChaptersKey, "Chapters", SettingKind.Boolean) { Description = "Puts them into the file, to jump between in the player.", Default = "true" },
            new(SegmentsKey, "Sponsors and more", SettingKind.Choice)
            {
                Description = "For YouTube: which parts these are, its viewers say at SponsorBlock, which yt-dlp asks at sponsor.ajay.app.",
                Default = KeepSegments,
                Choices = [KeepSegments, MarkSegments, RemoveSegments],
                ChoiceTitles = new Dictionary<string, string> { [KeepSegments] = "Leave in", [MarkSegments] = "Mark as chapters", [RemoveSegments] = "Cut out" }
            },
            new(SegmentKindsKey, "Which parts", SettingKind.Choice)
            {
                Default = "sponsor,selfpromo,interaction",
                Choices = [.. SegmentKinds.Keys],
                ChoiceTitles = SegmentKinds,
                Multiple = true,
                Required = true,
                ShownWhen = new SettingCondition(SegmentsKey, [MarkSegments, RemoveSegments])
            },
            new(DefaultKey, "For every transfer", SettingKind.Boolean) { Description = "Used wherever a transfer doesn't choose another, or none.", Default = "false" }
        ])
        {
            Description = "How videos are downloaded and saved, to choose at once in New, beside Naqel's own: Music, Plays everywhere and Archive."
        };
    }
}
