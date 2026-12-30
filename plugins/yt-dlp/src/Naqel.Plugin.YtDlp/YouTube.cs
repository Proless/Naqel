using System.Text.RegularExpressions;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// What a YouTube link is of, from the link alone, as YouTube has more to choose from than other sites: a channel's videos,
/// Shorts and live streams apart, and playlists and channels too long to list whole.
/// </summary>
internal static partial class YouTube
{
    private static readonly string[] Domains = ["youtube.com", "youtu.be", "youtube-nocookie.com"];

    /// <summary>What a channel has, by the names a transfer's setting has them by, and by YouTube's in its links.</summary>
    public static IReadOnlyDictionary<string, string> Tabs { get; } = new Dictionary<string, string> { ["videos"] = "videos", ["shorts"] = "shorts", ["live"] = "streams" };

    /// <summary>Whether a link is to YouTube.</summary>
    public static bool Is(Uri link) => Domains.Any(domain => YtDlpSites.IsWithin(link.IdnHost, domain));

    /// <summary>Whether a link is to YouTube Music, whose links are of songs.</summary>
    public static bool IsMusic(Uri link) => YtDlpSites.IsWithin(link.IdnHost, "music.youtube.com");

    /// <summary>Whether a link is to a playlist or a channel, rather than to a video.</summary>
    public static bool IsList(Uri link) => Is(link) && (link.AbsolutePath.TrimEnd('/') == "/playlist" || Channel().IsMatch(link.AbsolutePath));

    /// <summary>Whether a link is to a channel, or to one of its tabs, which have the newest first.</summary>
    public static bool IsChannel(Uri link) => Is(link) && Channel().IsMatch(link.AbsolutePath);

    /// <summary>Whether a link is to a channel as a whole, of which <see cref="TabOf"/> is a part.</summary>
    public static bool IsWholeChannel(Uri link) => Is(link) && Channel().Match(link.AbsolutePath) is { Success: true } channel && channel.Groups["tab"].Value is "" or "/featured";

    /// <summary>The link to one of a channel's <see cref="Tabs"/>.</summary>
    public static Uri TabOf(Uri channel, string tab) => new($"https://www.youtube.com/{Channel().Match(channel.AbsolutePath).Groups["channel"].Value}/{Tabs[tab]}");

    [GeneratedRegex(@"^/(?<channel>@[^/]+|(?:channel|c|user)/[^/]+)(?<tab>/featured|/videos|/shorts|/streams)?/?$")]
    private static partial Regex Channel();
}
