using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// yt-dlp for the Naqel app: an engine that downloads videos, or only their sound, with yt-dlp, from the sites in its
/// list and from any other page the user chooses it for, and a page that searches YouTube for videos to download; yt-dlp,
/// Deno and ffmpeg come into the plugin's folder on first use, and yt-dlp is kept up to date.
/// </summary>
public sealed class YtDlpPlugin : INaqelPlugin
{
    /// <summary>The setting for the domains whose links are videos, one per line.</summary>
    public const string SitesSetting = "sites";

    /// <summary>The setting for which of a video's formats to download, unless a transfer says another.</summary>
    public const string QualitySetting = "quality";

    /// <summary>The setting for looking for a new yt-dlp once a day.</summary>
    public const string AutoUpdateSetting = "autoUpdate";

    /// <summary>The action that gets the newest programs now.</summary>
    public const string UpdateAction = "update";

    /// <summary>The domains whose links are videos, unless the user changes the list.</summary>
    public static IReadOnlyList<string> DefaultSites { get; } =
    [
        "youtube.com", "youtu.be", "vimeo.com", "twitch.tv", "dailymotion.com", "tiktok.com", "bilibili.com", "nicovideo.jp",
        "rumble.com", "odysee.com", "streamable.com", "ted.com", "soundcloud.com", "bandcamp.com", "mixcloud.com"
    ];

    // GitHub's releases redirect to their files; a big file takes a while
    private static readonly HttpClient Client = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromMinutes(30),
        DefaultRequestHeaders = { { "User-Agent", "Naqel" } }
    };

    /// <inheritdoc />
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(context);
        var localizer = context.Localizer;
        registry.AddSettings(
        [
            new SettingDefinition(SitesSetting, "Domains", SettingKind.Text)
            {
                Description = "Links to these domains and their subdomains are videos, one per line. For a page elsewhere, choose the yt-dlp engine in New.",
                Default = string.Join('\n', DefaultSites),
                Multiline = true
            },
            new SettingDefinition(QualitySetting, "Quality", SettingKind.Choice)
            {
                Description = "Which of a video's formats to download, unless a transfer says another",
                Default = VideoQuality.Best,
                Choices = VideoQuality.Choices,
                ChoiceTitles = VideoQuality.ChoiceTitles
            },
            new SettingDefinition(AutoUpdateSetting, "Keep yt-dlp up to date", SettingKind.Boolean)
            {
                Description = "Look for a new version once a day, as sites change often.",
                Default = "true"
            }
        ], values =>
        {
            foreach (var site in SitesOf(values.GetValueOrDefault(SitesSetting)))
            {
                if (Uri.CheckHostName(site) != UriHostNameType.Dns)
                {
                    throw new ArgumentException(localizer.Format("notADomain", "{domain} isn't a domain, such as youtube.com",
                        new Dictionary<string, object?> { ["domain"] = site }));
                }
            }
        });

        var runner = new ProcessToolRunner();
        var tools = new YtDlpTools(Path.Combine(context.DataDirectory, "tools"), Client, runner);
        registry.AddAction(new PluginAction(UpdateAction, "Update yt-dlp")
        {
            Description = "Get the newest yt-dlp, and Deno and ffmpeg with it, now."
        }, async (_, cancellationToken) =>
        {
            var version = await tools.UpdateAsync(cancellationToken).ConfigureAwait(false);
            return localizer.Format("updated", "yt-dlp {version} is ready", new Dictionary<string, object?> { ["version"] = version });
        });
        var engine = new YtDlpEngine(context.Settings.GetValue, tools, runner, Path.Combine(context.DataDirectory, "work"), Client);
        registry.AddEngine(engine);
        registry.AddPage(SearchPage.Page, new SearchPage(engine, localizer).ShowAsync);
    }

    /// <summary>
    /// The domains in the setting's value: one per line, in lower case, without spaces, a leading <c>www.</c> or a
    /// scheme, as one may paste them.
    /// </summary>
    public static IReadOnlyList<string> SitesOf(string? value) =>
    [
        .. (value ?? "").Split(['\n', '\r', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(site =>
            {
                var bare = site.ToLowerInvariant();
                var scheme = bare.IndexOf("://", StringComparison.Ordinal);
                bare = scheme >= 0 ? bare[(scheme + 3)..] : bare;
                bare = bare.Split('/')[0];
                return bare.StartsWith("www.", StringComparison.Ordinal) ? bare[4..] : bare;
            })
            .Where(site => site.Length > 0)
            .Distinct(StringComparer.Ordinal)
    ];
}
