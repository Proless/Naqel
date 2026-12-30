using System.Globalization;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// Which of a playlist's or a channel's videos a transfer downloads: those chosen of the ones listed, how many, since when,
/// and what's left out; as yt-dlp's links and arguments, which ask a site for no more than that.
/// </summary>
public sealed class PlaylistChoices
{
    /// <summary>The key of how many videos to download at most, from the top; empty for all.</summary>
    public const string FirstKey = "first";

    /// <summary>The key of the day since when to download videos.</summary>
    public const string SinceKey = "since";

    /// <summary>The key of what of a channel to download (<c>videos</c>, <c>shorts</c>, <c>live</c>).</summary>
    public const string TabsKey = "tabs";

    /// <summary>The key of what of YouTube's to leave out.</summary>
    public const string LeaveOutKey = "leaveOut";

    // yt-dlp's filters, each of which lets pass what doesn't say
    private static readonly Dictionary<string, string> Filters = new()
    {
        ["shorts"] = "original_url!*=?/shorts/ & url!*=?/shorts/",
        ["live"] = "live_status!=?is_live & live_status!=?was_live & live_status!=?post_live",
        ["members"] = "availability!=?subscriber_only"
    };

    private PlaylistChoices(IReadOnlyList<Uri> links, IReadOnlyList<string> arguments, bool isFiltered)
    {
        Links = links;
        Arguments = arguments;
        IsFiltered = isFiltered;
    }

    /// <summary>A transfer's own settings about playlists, for the engine.</summary>
    public static IReadOnlyList<SettingDefinition> Settings { get; } =
    [
        new(TabsKey, "Channel content", SettingKind.Choice)
        {
            Choices = [.. YouTube.Tabs.Keys],
            ChoiceTitles = new Dictionary<string, string> { ["videos"] = "Videos", ["shorts"] = "Shorts", ["live"] = "Live streams" },
            Multiple = true
        },
        new(FirstKey, "Maximum videos", SettingKind.Number) { Description = "Counted from the top of the list. Leave empty for all videos." },
        new(LeaveOutKey, "Exclude", SettingKind.Choice)
        {
            Choices = [.. Filters.Keys],
            ChoiceTitles = new Dictionary<string, string> { ["shorts"] = "Shorts", ["live"] = "Live streams", ["members"] = "Members only" },
            Multiple = true
        },
        new(SinceKey, "Published since", SettingKind.Text) { Description = "Only videos published on or after this date, such as 2026-01-31.", Advanced = true }
    ];

    /// <summary>The links yt-dlp is given: the transfer's, or those of the parts of a channel.</summary>
    public IReadOnlyList<Uri> Links { get; }

    /// <summary>yt-dlp's arguments.</summary>
    public IReadOnlyList<string> Arguments { get; }

    /// <summary>Whether it may leave out every video there is, which isn't a failure of the site's.</summary>
    public bool IsFiltered { get; }

    /// <summary>
    /// The choices a transfer's settings make.
    /// </summary>
    /// <param name="link">The transfer's link</param>
    /// <param name="settings">Its settings</param>
    /// <param name="whole">Whether it's the whole playlist the link is in</param>
    /// <param name="easy">Whether to go easy on YouTube</param>
    /// <param name="many">Whether the transfer is one of many from YouTube in a short while</param>
    /// <exception cref="ArgumentException">A setting has a value it can't have</exception>
    public static PlaylistChoices Of(Uri link, IReadOnlyDictionary<string, string> settings, bool whole, bool easy, bool many = false)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(settings);
        List<string> arguments = [];
        if (ItemsOf(settings) is { } items)
        {
            arguments.AddRange(["--playlist-items", items]);
        }
        var since = SinceOf(settings.GetValueOrDefault(SinceKey));
        var channel = YouTube.IsChannel(link);
        if (since is { } day)
        {
            // A channel has its newest first, so what's older ends it there, instead of asking for each of the rest
            arguments.AddRange(channel ? ["--break-match-filters", $"upload_date>={day}", "--break-per-input", "--lazy-playlist"] : ["--dateafter", day]);
        }
        List<string> filters = [.. Several(LeaveOutKey).Where(Filters.ContainsKey).Select(kind => Filters[kind])];
        if (YouTube.Is(link) && (whole || YouTube.IsList(link)))
        {
            // One that hasn't begun can't be downloaded yet
            filters.Add("live_status!=?is_upcoming");
            many = true;
        }
        if (easy && many && YouTube.Is(link))
        {
            // yt-dlp's own for that: a pause before each video and between requests
            arguments.AddRange(["--preset-alias", "sleep"]);
        }
        if (filters.Count > 0)
        {
            arguments.AddRange(["--match-filters", string.Join(" & ", filters)]);
        }
        List<Uri> links = YouTube.IsWholeChannel(link) ? [.. TabsOf(settings).Select(tab => YouTube.TabOf(link, tab))] : [link];
        return new PlaylistChoices(links, arguments, since != null || Several(LeaveOutKey).Length > 0);

        string[] Several(string key) => (settings.GetValueOrDefault(key) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>The parts of a channel chosen, its videos unless others are.</summary>
    internal static IReadOnlyList<string> TabsOf(IReadOnlyDictionary<string, string> settings)
    {
        var chosen = (settings.GetValueOrDefault(TabsKey) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        return YouTube.Tabs.Keys.Where(chosen.Contains).ToList() is { Count: > 0 } tabs ? tabs : ["videos"];
    }

    // The places chosen of those listed, and beyond them as many as there may be in all; nothing said is all of them
    private static string? ItemsOf(IReadOnlyDictionary<string, string> settings)
    {
        var chosen = (settings.GetValueOrDefault(YtDlpEngine.VideosSetting) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (chosen.Any(place => PlaceOf(place) == null))
        {
            throw new ArgumentException($"'{string.Join(',', chosen)}' aren't places of videos in a playlist");
        }
        var most = settings.GetValueOrDefault(FirstKey) is { Length: > 0 } first
            ? PlaceOf(first.Trim()) ?? throw new RefusedChoiceException("notANumber", "“{number}” isn't a valid number of videos", ("number", first))
            : (int?)null;
        if (chosen.Length == 0)
        {
            return most is { } all ? $"1:{Text(all)}" : null;
        }
        var items = chosen.Where(place => most == null || PlaceOf(place) <= most).ToList();
        // With a number or, where it was emptied, without end: there are more than those listed
        if (settings.ContainsKey(FirstKey) && (most == null || most > YtDlpEngine.MostListed))
        {
            items.Add($"{Text(YtDlpEngine.MostListed + 1)}:{(most is { } last ? Text(last) : "")}");
        }
        return items.Count > 0 ? string.Join(',', items) : "0";
    }

    private static int? PlaceOf(string place) => int.TryParse(place, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 ? number : null;

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static string? SinceOf(string? since) => string.IsNullOrWhiteSpace(since) ? null
        : DateOnly.TryParseExact(since.Trim(), ["yyyy-MM-dd", "yyyyMMdd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
        : throw new RefusedChoiceException("notADay", "“{day}” isn't a valid date. Example: 2026-01-31", ("day", since.Trim()));
}
