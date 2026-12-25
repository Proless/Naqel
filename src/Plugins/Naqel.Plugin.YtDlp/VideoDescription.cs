using System.Globalization;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// What yt-dlp says a link is (<c>--dump-single-json --flat-playlist</c>): a video, with its formats and subtitles, or a
/// playlist, with a quick list of its first videos, which says nothing of their formats.
/// </summary>
public sealed class VideoDescription
{
    private const string SubtitleOriginal = "-orig";

    private readonly JsonElement _root;
    private readonly JsonElement _video;
    private readonly IReadOnlyList<MediaFormat> _formats;

    /// <summary>
    /// A description from yt-dlp's JSON.
    /// </summary>
    /// <param name="root">The JSON, which the description keeps nothing of but copies</param>
    /// <param name="inPlaylist">Whether the video linked is in a playlist the link names too</param>
    /// <exception cref="TransferException">It's a playlist without a video</exception>
    public VideoDescription(JsonElement root, bool inPlaylist)
    {
        _root = root.Clone();
        InPlaylist = inPlaylist;
        IsPlaylist = _root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array;
        _video = IsPlaylist ? entries.EnumerateArray().FirstOrDefault(entry => entry.ValueKind == JsonValueKind.Object) : _root;
        if (_video.ValueKind != JsonValueKind.Object)
        {
            throw new TransferException("There's no video in the playlist", TransferErrorKind.NotFound, side: TransferSide.Source);
        }
        var duration = Number(_video, "duration");
        _formats = _video.TryGetProperty("formats", out var formats) && formats.ValueKind == JsonValueKind.Array
            ? [.. formats.EnumerateArray().Where(format => format.ValueKind == JsonValueKind.Object).Select(format => MediaFormat.From(format, duration))]
            : [];
    }

    /// <summary>Whether the link is a playlist, or a page of several videos.</summary>
    public bool IsPlaylist { get; }

    /// <summary>Whether the link names a playlist besides a video in it, so either can be downloaded.</summary>
    public bool InPlaylist { get; }

    /// <summary>The video's title, or the playlist's.</summary>
    public string? Title => Text(_root, "title");

    // Best first, as yt-dlp lists them worst first
    private IEnumerable<MediaFormat> Pictures => _formats.Reverse().Where(format => format.HasPicture);

    private IEnumerable<MediaFormat> Sounds => _formats.Reverse().Where(format => format.IsSound);

    /// <summary>
    /// The qualities it has: the best, each height, highest first, and its sound only; only that where there's no picture.
    /// </summary>
    public IReadOnlyList<string> Qualities =>
        _formats.Count > 0 && !Pictures.Any() ? [VideoQuality.Audio]
            : IsUnknown ? [.. VideoQuality.Choices.Where(quality => quality != VideoQuality.Ask)]
            : [VideoQuality.Best, .. Heights.Select(VideoQuality.OfHeight), VideoQuality.Audio];

    // A playlist whose videos aren't known, but for their titles: any quality may be there
    private bool IsUnknown => IsPlaylist && _formats.Count == 0;

    /// <summary>
    /// The videos of a playlist's quick list, to choose from, each by its place in it, from 1; none for a channel's parts,
    /// each a playlist of its own.
    /// </summary>
    public IReadOnlyList<ViewItem> Videos => IsPlaylist ? VideosOf(_root) : [];

    /// <summary>Whether a playlist may have more videos than were listed.</summary>
    public bool HasMore => IsPlaylist && Videos.Count >= YtDlpEngine.MostListed && !(Number(_root, "playlist_count") <= Videos.Count);

    private IReadOnlyList<int> Heights => [.. Pictures.Select(format => format.Height).OfType<int>().Distinct().OrderDescending()];

    /// <summary>
    /// The address of a small picture of it: the smallest that's wide enough, or else the one yt-dlp names.
    /// </summary>
    public Uri? Thumbnail => (IsPlaylist ? [_root, _video] : new[] { _video }).Select(element => ThumbnailOf(element, 320)).FirstOrDefault(url => url != null);

    /// <summary>How long it is and whose, or how many videos a playlist has, as far as yt-dlp says.</summary>
    public IReadOnlyList<EngineFact> Facts
    {
        get
        {
            var facts = new List<EngineFact>();
            if (!IsPlaylist && Number(_video, "duration") is > 0 and var duration)
            {
                facts.Add(EngineFact.NumberOf("duration", "Duration", FactKind.Duration, duration));
            }
            if (IsPlaylist && Number(_root, "playlist_count") is > 0 and var count)
            {
                facts.Add(EngineFact.NumberOf("videos", "Videos", FactKind.Count, count));
            }
            if ((Text(_root, "channel") ?? Text(_root, "uploader")) is { } channel)
            {
                facts.Add(EngineFact.TextOf("channel", "Channel", channel));
            }
            return facts;
        }
    }

    /// <summary>
    /// The settings a transfer of it can have, of those in <paramref name="settings"/> (the engine's
    /// <see cref="YtDlpEngine.JobSettings"/>), with the choices it has: its qualities, starting from
    /// <paramref name="quality"/>, the plugin's setting, or the nearest it has; a video's formats to pick by hand; what
    /// to save it as; its subtitles; the part of it; and the whole playlist, where the link names one besides the video.
    /// Each starts from what <paramref name="preset"/> says, which also decides between a video and its sound alone. For a
    /// playlist also how many of its videos, and of a channel (<paramref name="isChannel"/>) which part of it.
    /// </summary>
    public IReadOnlyList<SettingDefinition> SettingsFrom(IReadOnlyList<SettingDefinition> settings, string quality, Preset? preset = null, bool isChannel = false)
    {
        preset ??= new Preset(Preset.None, "");
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(quality);
        var form = new List<SettingDefinition> { Of(YtDlpEngine.PresetSetting) with { Default = preset.Id } };
        // A playlist's videos each have formats of their own, so there's none to pick for all
        var byHand = !IsPlaylist && !preset.IsAudio && Pictures.Any(format => DownloadChoices.IsPlainId(format.Id));
        var sound = Sounds.FirstOrDefault();
        var own = Qualities.Where(each => Qualities.Count == 1 || preset.Quality == Preset.AsSetting || (each == VideoQuality.Audio) == preset.IsAudio);
        IReadOnlyList<string> qualities = [.. own, .. byHand ? [VideoQuality.Formats] : Array.Empty<string>()];
        form.Add(Of(YtDlpEngine.QualitySetting) with
        {
            Choices = qualities,
            Default = Nearest(preset.Quality == Preset.AsSetting ? quality : preset.Quality),
            ChoiceTitles = (IsUnknown ? VideoQuality.ChoiceTitles : VideoQuality.OwnChoiceTitles).Where(title => qualities.Contains(title.Key)).ToDictionary(StringComparer.Ordinal),
            ChoiceFacts = IsPlaylist ? new Dictionary<string, IReadOnlyList<EngineFact>>() : FactsOf(qualities, sound)
        });
        var withPicture = qualities.Where(each => each != VideoQuality.Audio).ToList();
        if (byHand)
        {
            var pictures = Pictures.Where(format => DownloadChoices.IsPlainId(format.Id)).DistinctBy(format => format.Id).ToList();
            form.Add(Picked(YtDlpEngine.VideoFormatSetting, pictures, [VideoQuality.Formats]));
        }
        var sounds = Sounds.Where(format => DownloadChoices.IsPlainId(format.Id)).DistinctBy(format => format.Id).ToList();
        if (!IsPlaylist && sounds.Count > 0)
        {
            // One in the language wanted, and one that needn't be converted for the file it's saved as
            var fitting = preset.AudioFile switch { "m4a" => "mp4a", "mp3" => "mp3", "opus" => "opus", _ => "" };
            sounds = [.. sounds.OrderByDescending(format => IsIn(format.Language, preset.AudioLanguage))
                .ThenByDescending(format => fitting.Length > 0 && format.SoundCodec?.StartsWith(fitting, StringComparison.Ordinal) == true)];
            form.Add(Picked(YtDlpEngine.AudioFormatSetting, sounds, byHand ? [VideoQuality.Formats, VideoQuality.Audio] : [VideoQuality.Audio]));
        }
        if (withPicture.Count > 0)
        {
            var webm = IsUnknown || Pictures.Any(format => format.Extension == "webm");
            IReadOnlyList<string> containers = [.. DownloadChoices.Containers.Where(container => container != "webm" || webm)];
            form.Add(Of(YtDlpEngine.ContainerSetting) with
            {
                Choices = containers,
                Default = containers.Contains(preset.Container) ? preset.Container : DownloadChoices.AnyContainer,
                VisibleWhen = new SettingCondition(YtDlpEngine.QualitySetting, withPicture)
            });
        }
        if (qualities.Contains(VideoQuality.Audio))
        {
            form.Add(Of(YtDlpEngine.AudioFileSetting) with { Default = preset.AudioFile, VisibleWhen = new SettingCondition(YtDlpEngine.QualitySetting, [VideoQuality.Audio]) });
        }
        if (withPicture.Count > 0 && Subtitles() is { Count: > 0 } subtitles)
        {
            form.Add(Of(YtDlpEngine.SubtitlesSetting) with
            {
                Choices = [.. subtitles.Select(subtitle => subtitle.Language)],
                Default = string.Join(',', subtitles.Select(subtitle => subtitle.Language).Where(language => !language.EndsWith(SubtitleOriginal, StringComparison.Ordinal) && preset.Wants(language))) is { Length: > 0 } wanted ? wanted : null,
                ChoiceTitles = subtitles.ToDictionary(subtitle => subtitle.Language, subtitle => subtitle.Title, StringComparer.Ordinal),
                VisibleWhen = new SettingCondition(YtDlpEngine.QualitySetting, withPicture)
            });
        }
        if (IsUnknown && !preset.IsAudio)
        {
            form.Add(Of(Preset.LanguagesKey) with { Default = preset.Subtitles.Count > 0 ? string.Join(", ", preset.Subtitles) : null });
        }
        if (AudioLanguages is { Count: > 1 } languages)
        {
            form.Add(Of(Preset.AudioLanguageKey) with
            {
                Choices = [Preset.AnyLanguage, .. languages.Keys],
                ChoiceTitles = new Dictionary<string, string>(languages, StringComparer.Ordinal) { [Preset.AnyLanguage] = Of(Preset.AudioLanguageKey).ChoiceTitles[Preset.AnyLanguage] },
                Default = languages.Keys.FirstOrDefault(language => IsIn(language, preset.AudioLanguage)) ?? Preset.AnyLanguage
            });
        }
        if (InPlaylist)
        {
            form.Add(Of(YtDlpEngine.PlaylistSetting) with { Default = IsPlaylist ? "true" : "false" });
        }
        if (IsPlaylist)
        {
            var youTube = Text(_root, "extractor_key")?.StartsWith("Youtube", StringComparison.Ordinal) == true;
            form.AddRange(settings.Where(setting => setting.Key switch
            {
                PlaylistChoices.TabsKey => isChannel,
                PlaylistChoices.LeaveOutKey => youTube,
                PlaylistChoices.FirstKey => HasMore || isChannel,
                _ => false
            }).Select(setting => setting.Key switch
            {
                PlaylistChoices.TabsKey => setting with { Default = "videos" },
                // Not a whole channel by mistake
                PlaylistChoices.FirstKey => setting with { Default = YtDlpEngine.MostListed.ToString(CultureInfo.InvariantCulture) },
                _ => setting
            }));
        }
        form.AddRange(MoreFrom(settings, preset, withPicture));
        return form;

        SettingDefinition Of(string key) => settings.Single(setting => setting.Key == key);

        SettingDefinition Picked(string key, List<MediaFormat> formats, IReadOnlyList<string> qualities) => Of(key) with
        {
            Choices = [.. formats.Select(format => format.Id)],
            Default = formats[0].Id,
            ChoiceTitles = formats.ToDictionary(format => format.Id, format => format.Title, StringComparer.Ordinal),
            ChoiceFacts = formats.ToDictionary(format => format.Id, IReadOnlyList<EngineFact> (format) => FactsOf(format, format.Size), StringComparer.Ordinal),
            VisibleWhen = new SettingCondition(YtDlpEngine.QualitySetting, qualities)
        };
    }

    // What most leave as it is, from what the preset says, as far as it's for this video
    private IEnumerable<SettingDefinition> MoreFrom(IReadOnlyList<SettingDefinition> settings, Preset preset, IReadOnlyList<string> withPicture)
    {
        var picture = new SettingCondition(YtDlpEngine.QualitySetting, [.. withPicture.Where(quality => quality != VideoQuality.Formats)]);
        // A playlist's other videos may have what its first hasn't
        var chapters = IsPlaylist || _video.TryGetProperty("chapters", out var listed) && listed.ValueKind == JsonValueKind.Array && listed.GetArrayLength() > 0;
        foreach (var setting in settings.Where(setting => setting.Advanced))
        {
            var (shown, value) = setting.Key switch
            {
                YtDlpEngine.FromSetting or YtDlpEngine.ToSetting => (!IsPlaylist, null),
                PlaylistChoices.SinceKey => (IsPlaylist, null),
                Preset.CodecKey or Preset.StandardRangeKey => (picture.Values.Count > 0, preset.ValueOf(setting.Key)),
                Preset.ChaptersKey or Preset.SplitKey => (chapters, preset.ValueOf(setting.Key)),
                Preset.SegmentsKey or Preset.SegmentKindsKey => (Text(_root, "extractor_key")?.StartsWith("Youtube", StringComparison.Ordinal) == true, preset.ValueOf(setting.Key)),
                _ => (true, preset.ValueOf(setting.Key))
            };
            if (shown)
            {
                yield return setting with
                {
                    Default = value,
                    VisibleWhen = setting.Key is Preset.CodecKey or Preset.StandardRangeKey ? picture : setting.VisibleWhen
                };
            }
        }
    }

    // The languages its sound is in, by their own names, where it says
    private IReadOnlyDictionary<string, string> AudioLanguages => IsPlaylist ? new Dictionary<string, string>() : _formats.Where(format => format.HasSound)
        .Select(format => format.Language).OfType<string>().Where(DownloadChoices.IsPlainId).Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(language => (language, title: NativeName(language) ?? language)).OrderBy(each => each.title, StringComparer.InvariantCultureIgnoreCase)
        .ToDictionary(each => each.language, each => each.title, StringComparer.Ordinal);

    // Whether a language is the one wanted, or a variety of it
    private static bool IsIn(string? language, string? wanted) => language != null && wanted != null
        && (language.Equals(wanted, StringComparison.OrdinalIgnoreCase) || language.StartsWith(wanted + "-", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The quality to choose when a job asks for one (<see cref="VideoQuality.Ask"/>), of those it has, the best first,
    /// each with how big it is, as <paramref name="quality"/>, the engine's setting, is.
    /// </summary>
    public SettingDefinition QualityToAsk(SettingDefinition quality)
    {
        ArgumentNullException.ThrowIfNull(quality);
        return quality with
        {
            Choices = Qualities,
            Default = Qualities[0],
            Required = true,
            ChoiceTitles = (IsUnknown ? VideoQuality.ChoiceTitles : VideoQuality.OwnChoiceTitles).Where(title => Qualities.Contains(title.Key)).ToDictionary(StringComparer.Ordinal),
            ChoiceFacts = IsPlaylist ? new Dictionary<string, IReadOnlyList<EngineFact>>() : FactsOf(Qualities, Sounds.FirstOrDefault())
        };
    }

    /// <summary>
    /// The videos of a playlist yt-dlp listed flat (<c>--flat-playlist</c>), each by its place in it, from 1, with its
    /// title, or its id where it has none, and how long it is.
    /// </summary>
    public static IReadOnlyList<ViewItem> VideosOf(JsonElement playlist)
    {
        if (!playlist.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        var folder = VideoName.FolderOf(Text(playlist, "title") ?? Text(playlist, "id"));
        return
        [
            .. entries.EnumerateArray().Select((entry, index) => (entry, index)).Where(each => each.entry.ValueKind == JsonValueKind.Object && Text(each.entry, "_type") != "playlist").Select(each =>
                new ViewItem((each.index + 1).ToString(CultureInfo.InvariantCulture), Text(each.entry, "title") ?? NameIn(LinkOf(each.entry)) ?? Text(each.entry, "id") ?? $"{each.index + 1}")
                {
                    // Not one that can't be had: gone, private, or not begun yet
                    Chosen = Text(each.entry, "title") is not ("[Private video]" or "[Deleted video]") && Text(each.entry, "live_status") != "is_upcoming",
                    Facts = Number(each.entry, "duration") is > 0 and var duration ? [EngineFact.NumberOf("duration", "Duration", FactKind.Duration, duration)] : [],
                    Link = LinkOf(each.entry),
                    Folder = folder
                })
        ];
    }

    /// <summary>
    /// The videos a search found, from yt-dlp's quick list of them, each by its link, the page's or else YouTube's for its
    /// id, with its title, channel, length, views and the address of a picture, as far as the list says; the same video
    /// once.
    /// </summary>
    internal static IReadOnlyList<FoundVideo> FoundOf(JsonElement results)
    {
        if (results.ValueKind != JsonValueKind.Object || !results.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        return
        [
            .. entries.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.Object)
                .Select(entry => (entry, link: WebLink(Text(entry, "url")) ?? (Text(entry, "id") is { } id ? new Uri("https://www.youtube.com/watch?v=" + Uri.EscapeDataString(id)) : null)))
                .Where(each => each.link != null)
                .Select(each => new FoundVideo(each.link!, Text(each.entry, "title") ?? each.link!.AbsoluteUri)
                {
                    Channel = Text(each.entry, "channel") ?? Text(each.entry, "uploader"),
                    Duration = Number(each.entry, "duration") is > 0 and var duration ? duration : null,
                    Views = Number(each.entry, "view_count") is >= 0 and var views ? views : null,
                    Thumbnail = ThumbnailOf(each.entry, FoundVideo.ThumbnailWidth)
                })
                .DistinctBy(video => video.Link.AbsoluteUri, StringComparer.Ordinal)
        ];
    }

    // The address of an element's picture: the smallest of its thumbnails at least so wide, else the one yt-dlp names,
    // else the last it lists, which it likes best; only on the web
    private static Uri? ThumbnailOf(JsonElement element, double width)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        var thumbnails = element.TryGetProperty("thumbnails", out var listed) && listed.ValueKind == JsonValueKind.Array
            ? [.. listed.EnumerateArray().Where(each => each.ValueKind == JsonValueKind.Object)]
            : new List<JsonElement>();
        var fitting = thumbnails.Where(each => Number(each, "width") >= width).OrderBy(each => Number(each, "width")).Select(each => Text(each, "url")).FirstOrDefault();
        return WebLink(fitting ?? Text(element, "thumbnail") ?? thumbnails.Select(each => Text(each, "url")).LastOrDefault(url => url != null));
    }

    // The link to a listed video's own page. A page of several videos has them all described already, with no page of their
    // own, and some sites' links in a list have in them what only yt-dlp reads
    private static Uri? LinkOf(JsonElement entry) =>
        Text(entry, "_type") is "url" or "url_transparent" && WebLink(Text(entry, "url")) is { } link && !link.Fragment.Contains("__youtubedl_smuggle", StringComparison.Ordinal) ? link : null;

    // What a link calls a video its list has no title of, as SoundCloud's songs, or null where that's in no path, as on YouTube
    private static string? NameIn(Uri? link) =>
        link is { Query: "" } && Uri.UnescapeDataString(link.Segments[^1].Trim('/')) is { Length: > 0 } name ? name : null;

    // An address of http or https, or null
    private static Uri? WebLink(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp) ? url : null;

    // The quality it has that downloads what the setting's would: the highest up to it, or else the smallest
    private string Nearest(string quality)
    {
        if (Qualities.Contains(quality))
        {
            return quality;
        }
        return VideoQuality.HeightOf(quality) is { } most && Heights is { Count: > 0 } heights
            ? VideoQuality.OfHeight(heights.Where(height => height <= most).DefaultIfEmpty(heights[^1]).First())
            : Qualities[0];
    }

    // How big each height is with its best format and the best sound, and the sound alone
    private Dictionary<string, IReadOnlyList<EngineFact>> FactsOf(IReadOnlyList<string> qualities, MediaFormat? sound)
    {
        var facts = new Dictionary<string, IReadOnlyList<EngineFact>>(StringComparer.Ordinal);
        foreach (var quality in qualities)
        {
            if (quality == VideoQuality.Audio)
            {
                if (sound != null && FactsOf(sound, sound.Size) is { Count: > 0 } ofSound)
                {
                    facts[quality] = ofSound;
                }
            }
            else if (VideoQuality.HeightOf(quality) is { } height)
            {
                var best = Pictures.First(format => format.Height == height);
                var size = best.HasSound ? best.Size : best.Size + (sound?.Size ?? 0);
                if (FactsOf(best, size) is { Count: > 0 } ofBest)
                {
                    facts[quality] = ofBest;
                }
            }
        }
        return facts;
    }

    private static List<EngineFact> FactsOf(MediaFormat format, double? size)
    {
        var facts = new List<EngineFact>();
        // Most videos have about 30 pictures a second, so only more is worth saying
        if (format.PicturesPerSecond is > 31 and var fps)
        {
            facts.Add(EngineFact.TextOf("fps", "Frame rate", Math.Round(fps).ToString(CultureInfo.InvariantCulture) + " fps"));
        }
        if (size is > 0 and var bytes)
        {
            facts.Add(EngineFact.NumberOf("size", "Size", FactKind.Bytes, bytes));
        }
        return facts;
    }

    // The languages it has subtitles in, by their own names, and the one its site wrote down from the sound, where the site
    // does; not a chat, which some sites list among them, nor the hundred languages a site would translate them into
    private List<(string Language, string Title)> Subtitles()
    {
        var found = new List<(string Language, string Title)>();
        if (_video.TryGetProperty("subtitles", out var subtitles) && subtitles.ValueKind == JsonValueKind.Object)
        {
            found.AddRange(subtitles.EnumerateObject().Where(each => each.Name is not ("live_chat" or "rechat" or "danmaku")).Select(each => (each.Name, LanguageName(each))));
        }
        if (_video.TryGetProperty("automatic_captions", out var captions) && captions.ValueKind == JsonValueKind.Object)
        {
            found.AddRange(captions.EnumerateObject().Where(each => each.Name.EndsWith(SubtitleOriginal, StringComparison.Ordinal)).Select(each => (each.Name, NameOf(each) ?? each.Name)));
        }
        return [.. found.Where(each => DownloadChoices.IsPlainId(each.Language)).DistinctBy(each => each.Language).OrderBy(each => each.Title, StringComparer.InvariantCultureIgnoreCase)];
    }

    private static string LanguageName(JsonProperty subtitle) => NativeName(subtitle.Name) ?? NameOf(subtitle) ?? subtitle.Name;

    // A language's own name for itself, or null for a code of the site's own
    private static string? NativeName(string language)
    {
        try
        {
            var culture = CultureInfo.GetCultureInfo(language, predefinedOnly: true);
            return culture.NativeName.Length > 0 && !culture.NativeName.StartsWith("Unknown", StringComparison.Ordinal) ? culture.NativeName : null;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    private static string? NameOf(JsonProperty subtitle) =>
        subtitle.Value.ValueKind == JsonValueKind.Array
            ? subtitle.Value.EnumerateArray().Where(each => each.ValueKind == JsonValueKind.Object).Select(each => Text(each, "name")).FirstOrDefault(name => name != null)
            : null;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    // One of a video's formats: a picture, a sound, or both
    private sealed record MediaFormat(string Id, string Extension, string? PictureCodec, string? SoundCodec, int? Height, double? PicturesPerSecond, double? Size, double? SoundRate, string? Language)
    {
        // yt-dlp says none for what isn't there, and nothing for what it doesn't know
        public bool HasPicture => PictureCodec != "none";

        public bool HasSound => SoundCodec != "none";

        public bool IsSound => !HasPicture && HasSound;

        // Its name among the formats: what it is, the codecs, and yt-dlp's id for it
        public string Title => string.Join(" · ", new[]
        {
            HasPicture && Height is { } height ? VideoQuality.OfHeight(height) : null,
            Extension,
            string.Join('+', new[] { PictureCodec, SoundCodec }.OfType<string>().Where(codec => codec != "none").Select(codec => codec.Split('.')[0])) is { Length: > 0 } codecs ? codecs : null,
            IsSound && SoundRate is > 0 and var rate ? Math.Round(rate).ToString(CultureInfo.InvariantCulture) + " kbps" : null,
            IsSound ? Language : null,
            Id
        }.OfType<string>());

        public static MediaFormat From(JsonElement format, double? duration)
        {
            var rate = Number(format, "tbr");
            return new MediaFormat(
                Text(format, "format_id") ?? "",
                Text(format, "ext") ?? "",
                Text(format, "vcodec"),
                Text(format, "acodec"),
                Number(format, "height") is > 0 and <= int.MaxValue and var height ? (int)height : null,
                Number(format, "fps"),
                // As yt-dlp knows or guesses it, or else from how much a second takes
                Number(format, "filesize") ?? Number(format, "filesize_approx") ?? (rate * 1000 / 8 * duration),
                Number(format, "abr") ?? rate,
                Text(format, "language"));
        }
    }
}
