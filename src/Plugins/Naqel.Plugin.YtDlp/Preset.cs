using System.Text.Json.Serialization;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// How a video is downloaded and saved, chosen at once: its quality and codec, the kind of file and what goes into it,
/// what's cut out, what's kept beside it, and its name. Naqel has some of its own (<see cref="BuiltIn"/>), and the user adds
/// others as entries of the plugin's (<see cref="Kind"/>); without one it's as the plugin's settings say
/// (<see cref="PluginSettings"/>). What a transfer chooses itself, such as another quality, wins (<see cref="With"/>).
/// </summary>
/// <param name="Id">Its id: a name for Naqel's own, the entry's for the user's</param>
/// <param name="Title">Its name, to show</param>
public sealed record Preset(string Id, string Title)
{
    /// <summary>The kind of entry the user's presets are.</summary>
    public const string KindName = "preset";

    /// <summary>The id of Naqel's own for music.</summary>
    public const string Music = "music";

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

    /// <summary>The value of <see cref="AudioLanguage"/> for the one the site would play.</summary>
    public const string AnyLanguage = "any";

    /// <summary>The key of the group of the plugin's settings these are in.</summary>
    public const string SettingsGroup = "videos";

    /// <summary>
    /// The key of a transfer's languages of subtitles for a playlist, whose videos each have their own, by their codes;
    /// a video's are chosen of those it has (<see cref="YtDlpEngine.SubtitlesSetting"/>).
    /// </summary>
    public const string LanguagesKey = "languages";

    /// <summary>The key of the codec to prefer.</summary>
    public const string CodecKey = "codec";

    /// <summary>The key of the language of the sound.</summary>
    public const string AudioLanguageKey = "audioLanguage";

    /// <summary>The key of whether there's a file for each chapter.</summary>
    public const string SplitKey = "split";

    /// <summary>The key of what's kept beside the video.</summary>
    public const string BesideKey = "beside";

    /// <summary>The key of yt-dlp's own options (<see cref="ExtraOptions"/>).</summary>
    public const string OptionsKey = "options";

    /// <summary>The key of what to do with sponsors and the like.</summary>
    public const string SegmentsKey = "segments";

    /// <summary>The key of which kinds of segments.</summary>
    public const string SegmentKindsKey = "segmentKinds";

    /// <summary>The key of the file's name.</summary>
    public const string NameKey = "name";

    /// <summary>The key of whether to leave out HDR.</summary>
    public const string StandardRangeKey = "sdr";

    /// <summary>The key of whether to put the chapters into the file.</summary>
    public const string ChaptersKey = "chapters";

    private const string QualityKey = YtDlpEngine.QualitySetting;
    private const string ContainerKey = YtDlpEngine.ContainerSetting;
    private const string AudioFileKey = YtDlpEngine.AudioFileSetting;
    private const string SubtitlesKey = YtDlpEngine.SubtitlesSetting;
    private const string CoverKey = "cover";
    private const string DetailsKey = "details";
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

    // Those nobody misses
    private static readonly string[] DefaultSegments = ["sponsor", "selfpromo", "interaction"];

    /// <summary>What can be kept beside a video's file.</summary>
    public static IReadOnlyDictionary<string, string> BesideKinds { get; } = new Dictionary<string, string>
    {
        ["thumbnail"] = "Thumbnail",
        ["subtitles"] = "Subtitles",
        ["description"] = "Description",
        ["info"] = "All that's known of it (JSON)"
    };

    /// <summary>
    /// Naqel's own: music, a video any device plays, and one to keep with all there is to it.
    /// </summary>
    public static IReadOnlyList<Preset> BuiltIn { get; } =
    [
        new(Music, "Music") { Quality = VideoQuality.Audio, AudioFile = "m4a", Cover = true, Details = true, Chapters = true, Name = "{title}" },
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

    /// <summary>The language of the sound, where the video has several, or <see cref="AnyLanguage"/>; <c>null</c> for as the plugin's settings say.</summary>
    public string? AudioLanguage { get; init; }

    /// <summary>Whether to save a file for each chapter instead of one, where the video has chapters.</summary>
    public bool Split { get; init; }

    /// <summary>What to keep beside the video's file, of <see cref="BesideKinds"/>.</summary>
    public IReadOnlyList<string> Beside { get; init; } = [];

    /// <summary>yt-dlp's own options for what has no field (<see cref="ExtraOptions"/>); <c>null</c> for as the plugin's settings say.</summary>
    public string? Options { get; init; }

    /// <summary>Whether to put the thumbnail into the file, as its cover.</summary>
    public bool Cover { get; init; }

    /// <summary>Whether to put its title, channel, date and description into the file.</summary>
    public bool Details { get; init; }

    /// <summary>Whether to put its chapters into the file.</summary>
    public bool Chapters { get; init; }

    /// <summary>What to do with the segments SponsorBlock knows of <see cref="SegmentsOf"/>.</summary>
    public string Segments { get; init; } = KeepSegments;

    /// <summary>Which kinds of segments (<see cref="SegmentKinds"/>).</summary>
    public IReadOnlyList<string> SegmentsOf { get; init; } = DefaultSegments;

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

    /// <summary>What it says for one of <see cref="TransferSettings"/>, by its key, or <c>null</c> for nothing.</summary>
    public string? ValueOf(string key) => key switch
    {
        CodecKey => Codec,
        StandardRangeKey => Text(StandardRange),
        NameKey => Name,
        CoverKey => Text(Cover),
        DetailsKey => Text(Details),
        ChaptersKey => Text(Chapters),
        SplitKey => Text(Split),
        SegmentsKey => Segments,
        SegmentKindsKey => Text(SegmentsOf),
        BesideKey => Text(Beside),
        OptionsKey => Options,
        _ => null
    };

    private static string Text(bool on) => on ? "true" : "false";

    private static string? Text(IReadOnlyList<string> several) => several.Count == 0 ? null : string.Join(',', several);

    /// <summary>What the user sets a preset of their own up with.</summary>
    public static EntryKind Kind { get; } = new(KindName, "Preset", Definitions(Level.Preset))
    {
        Description = "How videos are downloaded and saved, to choose at once in New, beside Naqel's own: Music, Plays everywhere and Archive."
    };

    /// <summary>The plugin's settings for what neither a preset nor a transfer says.</summary>
    public static IReadOnlyList<SettingDefinition> PluginSettings { get; } = [.. Definitions(Level.Plugin).Select(setting => setting with { Group = SettingsGroup })];

    /// <summary>
    /// A transfer's own settings that there are for any video, but for those whose choices depend on it; each starts from its
    /// preset, or the plugin's settings.
    /// </summary>
    public static IReadOnlyList<SettingDefinition> TransferSettings { get; } = Definitions(Level.Transfer);

    /// <summary>
    /// The user's preset an entry of the kind is.
    /// </summary>
    public static Preset Of(PluginEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Of(entry.Id, entry.Name, entry.Values.GetValueOrDefault);
    }

    /// <summary>
    /// What the plugin's settings say, as the preset of a transfer that has none.
    /// </summary>
    public static Preset OfSettings(Func<string, string?> setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        // Its quality is asked for apart, as it can also be to ask
        return Of(None, "", setting) with { Quality = AsSetting };
    }

    /// <summary>
    /// The preset with what a transfer's own settings say instead.
    /// </summary>
    public Preset With(IReadOnlyDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Read(this, settings.GetValueOrDefault);
    }

    private static Preset Of(string id, string title, Func<string, string?> value) => Read(new Preset(id, title), value);

    // What's said by key, over what's there; nothing said, not even that it's empty, leaves it
    private static Preset Read(Preset preset, Func<string, string?> value)
    {
        return preset with
        {
            Quality = Text(QualityKey) ?? preset.Quality,
            Codec = Text(CodecKey) ?? preset.Codec,
            StandardRange = IsOn(StandardRangeKey) ?? preset.StandardRange,
            Container = Text(ContainerKey) ?? preset.Container,
            AudioFile = Text(AudioFileKey) ?? preset.AudioFile,
            AudioLanguage = Text(AudioLanguageKey) ?? preset.AudioLanguage,
            Subtitles = Split(LanguagesKey, ',', ' ', ';') ?? Split(SubtitlesKey, ',', ' ', ';', '\n') ?? preset.Subtitles,
            Cover = IsOn(CoverKey) ?? preset.Cover,
            Details = IsOn(DetailsKey) ?? preset.Details,
            Chapters = IsOn(ChaptersKey) ?? preset.Chapters,
            Split = IsOn(SplitKey) ?? preset.Split,
            Segments = Text(SegmentsKey) ?? preset.Segments,
            SegmentsOf = Split(SegmentKindsKey, ',') ?? preset.SegmentsOf,
            Beside = Split(BesideKey, ',') ?? preset.Beside,
            Name = Text(NameKey) ?? preset.Name,
            Options = value(OptionsKey) ?? preset.Options,
            IsDefault = IsOn(DefaultKey) ?? preset.IsDefault
        };

        string? Text(string key) => value(key) is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

        bool? IsOn(string key) => bool.TryParse(Text(key), out var on) ? on : null;

        string[]? Split(string key, params char[] by) => value(key)?.Split(by, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// Refuses values no video can be downloaded with: a language that isn't one, or a name that names nothing. yt-dlp's own
    /// options are never refused, but left out.
    /// </summary>
    /// <exception cref="RefusedChoiceException">What's wrong</exception>
    public void Check()
    {
        if (Subtitles.Append(AudioLanguage).OfType<string>().FirstOrDefault(language => !DownloadChoices.IsPlainId(language)) is { } language)
        {
            throw new RefusedChoiceException("notALanguage", "{language} isn't a language's code, such as en", ("language", language));
        }
        VideoName.Check(Name);
    }

    /// <summary>
    /// Refuses values of the plugin's settings, or of an entry, as <see cref="Check()"/> does, in Naqel's language.
    /// </summary>
    /// <exception cref="ArgumentException">It says what's wrong</exception>
    public static void Check(IReadOnlyDictionary<string, string> values, IPluginLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(localizer);
        try
        {
            Of("", "", values.GetValueOrDefault).Check();
        }
        catch (RefusedChoiceException refused)
        {
            throw new ArgumentException(refused.Worded(localizer), refused);
        }
    }

    // Where the settings are set: the plugin's page, a preset, or a transfer
    private enum Level
    {
        Plugin,
        Preset,
        Transfer
    }

    private static List<SettingDefinition> Definitions(Level level)
    {
        // The plugin's settings are saved one by one, and a transfer's quality is the video's own
        var isPreset = level == Level.Preset;
        IReadOnlyList<string> qualities = isPreset ? [AsSetting, .. VideoQuality.Choices.Where(quality => quality != VideoQuality.Ask)] : VideoQuality.Choices;
        var qualityTitles = VideoQuality.ChoiceTitles.Where(title => qualities.Contains(title.Key)).ToDictionary();
        if (isPreset)
        {
            qualityTitles[AsSetting] = "As in the settings";
        }
        // As in the settings can be either
        var video = isPreset ? new SettingCondition(QualityKey, [.. qualities.Where(quality => quality != VideoQuality.Audio)]) : null;
        var audio = isPreset ? new SettingCondition(QualityKey, [AsSetting, VideoQuality.Audio]) : null;
        var cut = level == Level.Plugin ? null : new SettingCondition(SegmentsKey, [MarkSegments, RemoveSegments]);
        var on = isPreset ? "true" : "false";
        List<SettingDefinition> settings =
        [
            new(QualityKey, "Quality", SettingKind.Choice)
            {
                Description = isPreset ? null : "Which of a video's formats to download",
                Default = isPreset ? AsSetting : VideoQuality.Best,
                Choices = qualities,
                ChoiceTitles = qualityTitles
            },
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
                Description = level == Level.Plugin ? "For the sound alone." : null,
                Default = DownloadChoices.OriginalAudio,
                Choices = DownloadChoices.AudioFiles,
                ChoiceTitles = new Dictionary<string, string> { [DownloadChoices.OriginalAudio] = "As it comes" },
                ShownWhen = audio
            },
            new(AudioLanguageKey, "Audio language", SettingKind.Text)
            {
                Description = "The code of the language to hear, such as de, for videos that have several. Empty: as the site plays them."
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
            new(CoverKey, "Cover", SettingKind.Boolean) { Description = "Puts the thumbnail into the file. WebM can't hold one.", Default = on },
            new(DetailsKey, "Details", SettingKind.Boolean) { Description = "Puts the title, channel, date and description into the file.", Default = on },
            new(ChaptersKey, "Chapters", SettingKind.Boolean) { Description = "Puts them into the file, to jump between in the player.", Default = on },
            new(SplitKey, "A file for each chapter", SettingKind.Boolean) { Description = "In a folder of the video's name, such as an album's songs, where it has chapters.", Default = "false" },
            new(SegmentsKey, "Sponsors and more", SettingKind.Choice)
            {
                Description = "For YouTube: which parts these are, its viewers say at SponsorBlock, which yt-dlp asks at sponsor.ajay.app.",
                Default = KeepSegments,
                Choices = [KeepSegments, MarkSegments, RemoveSegments],
                ChoiceTitles = new Dictionary<string, string> { [KeepSegments] = "Leave in", [MarkSegments] = "Mark as chapters", [RemoveSegments] = "Cut out" }
            },
            new(SegmentKindsKey, "Which parts", SettingKind.Choice)
            {
                Default = string.Join(',', DefaultSegments),
                Choices = [.. SegmentKinds.Keys],
                ChoiceTitles = SegmentKinds,
                Multiple = true,
                Required = isPreset,
                ShownWhen = cut
            },
            new(BesideKey, "Keep beside it", SettingKind.Choice)
            {
                Description = "Files of their own next to the video's, as media servers read them.",
                Choices = [.. BesideKinds.Keys],
                ChoiceTitles = BesideKinds,
                Multiple = true
            },
            new(OptionsKey, "Extra options", SettingKind.Text)
            {
                Description = "yt-dlp's own, for what has no field, such as --proxy http://host:3128 or --sleep-interval 5. Those that could run programs or reach other files are left out.",
                Multiline = true
            }
        ];
        if (isPreset)
        {
            settings.Add(new(DefaultKey, "For every transfer", SettingKind.Boolean) { Description = "Used wherever a transfer doesn't choose another, or none.", Default = "false" });
        }
        // A transfer has those that depend on the video from what it's looked at
        return level != Level.Transfer ? settings :
        [
            .. settings.Where(setting => setting.Key is not (QualityKey or ContainerKey or AudioFileKey or SubtitlesKey))
                .Select(setting => setting.Key == AudioLanguageKey
                    ? new SettingDefinition(AudioLanguageKey, "Audio language", SettingKind.Choice) { ChoiceTitles = new Dictionary<string, string> { [AnyLanguage] = "As the site plays it" } }
                    : setting with { Default = null, Advanced = true })
        ];
    }
}
