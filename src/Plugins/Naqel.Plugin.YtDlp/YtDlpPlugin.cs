using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// yt-dlp for the Naqel app: an engine that downloads videos, or only their sound, with yt-dlp, from every site yt-dlp
/// knows, but for those the user leaves out, signed in to those that want it, and from any other page the user chooses it for, and a page that searches YouTube for videos to download; yt-dlp,
/// Deno and ffmpeg come into the plugin's folder on first use, and yt-dlp is kept up to date.
/// </summary>
public sealed class YtDlpPlugin : INaqelPlugin
{
    /// <summary>The setting for the domains whose links go to yt-dlp besides those of the sites it knows, one per line.</summary>
    public const string SitesSetting = "sites";

    /// <summary>The setting for the domains whose links don't go to yt-dlp, though it knows their sites, one per line.</summary>
    public const string ExcludedSetting = "excluded";

    /// <summary>The setting for which of a video's formats to download, unless a transfer says another.</summary>
    public const string QualitySetting = "quality";

    /// <summary>The setting for looking for a new yt-dlp once a day.</summary>
    public const string AutoUpdateSetting = "autoUpdate";

    /// <summary>The setting for pausing between a playlist's videos on YouTube.</summary>
    public const string EasySetting = "easy";

    /// <summary>The action that gets the newest programs now.</summary>
    public const string UpdateAction = "update";

    /// <summary>The action that has yt-dlp check the extra options typed, on the settings and in a preset.</summary>
    public const string TryOptionsAction = "tryOptions";

    /// <summary>
    /// The domains left out unless the user changes the list: cloud drives, whose links are of files of any kind, though
    /// yt-dlp knows how to look for a video there.
    /// </summary>
    public static IReadOnlyList<string> DefaultExcluded { get; } = ["drive.google.com", "docs.google.com", "dropbox.com", "box.com", "sharepoint.com"];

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
            new SettingDefinition(ExcludedSetting, "Excluded domains", SettingKind.Text)
            {
                Description = "Links to every site yt-dlp knows go to it, but not to these domains and their subdomains, one per line.",
                Default = string.Join('\n', DefaultExcluded),
                Multiline = true
            },
            new SettingDefinition(SitesSetting, "More domains", SettingKind.Text)
            {
                Description = "Links to these domains go to yt-dlp too, one per line, such as a site it doesn't know whose pages have videos.",
                Multiline = true
            },
            new SettingDefinition(AutoUpdateSetting, "Keep yt-dlp up to date", SettingKind.Boolean)
            {
                Description = "Look for a new version once a day, as sites change often.",
                Default = "true"
            },
            new SettingDefinition(EasySetting, "Limit requests to YouTube", SettingKind.Boolean)
            {
                Description = "Pauses between the videos of a playlist or a channel, and between many transfers, 10 to 20 seconds, as yt-dlp advises, so YouTube doesn't turn you away.",
                Default = "true"
            },
            .. Preset.PluginSettings
        ], values =>
        {
            foreach (var site in SitesOf(values.GetValueOrDefault(SitesSetting)).Concat(SitesOf(values.GetValueOrDefault(ExcludedSetting))))
            {
                if (Uri.CheckHostName(site) != UriHostNameType.Dns)
                {
                    throw new ArgumentException(NotADomain(localizer, site));
                }
            }
            Preset.Check(values, localizer);
        });
        registry.AddSettingGroup(new SettingGroup(Preset.SettingsGroup, "Videos")
        {
            Description = "How they're downloaded and saved, unless a preset or a transfer says otherwise."
        });

        registry.AddEntryKind(Preset.Kind, values => Preset.Check(values, localizer));

        var runner = new ProcessToolRunner();
        var tools = new YtDlpTools(Path.Combine(context.DataDirectory, "tools"), Client, runner);
        var engine = new YtDlpEngine(context.Settings.GetValue, tools, runner, context.DataDirectory, Client, context.Accounts, context.Entries, localizer, Browsers.OfThisComputer);
        registry.AddAction(new PluginAction(UpdateAction, "Update yt-dlp")
        {
            Description = "Get the newest yt-dlp, and Deno and ffmpeg with it, now."
        }, async (_, cancellationToken) =>
        {
            var version = await engine.UpdateAsync(cancellationToken).ConfigureAwait(false);
            return localizer.Format("updated", "yt-dlp {version} is ready", new Dictionary<string, object?> { ["version"] = version });
        });
        foreach (var kind in new[] { null, Preset.KindName })
        {
            registry.AddAction(new PluginAction(TryOptionsAction, "Try the options")
            {
                Description = kind == null ? "Has yt-dlp check the extra options, and says which are left out." : null,
                Group = kind == null ? Preset.SettingsGroup : null,
                EntryKind = kind
            }, (values, cancellationToken) => engine.TryOptionsAsync(values.GetValueOrDefault(Preset.OptionsKey), cancellationToken));
        }
        registry.AddEngine(engine);
        registry.AddAccountProvider(engine.SignIns);
        registry.AddPage(SearchPage.Page, new SearchPage(engine, localizer).ShowAsync);
    }

    /// <summary>What to say to one that isn't a domain, in Naqel's language.</summary>
    internal static string NotADomain(IPluginLocalizer localizer, string domain) =>
        localizer.Format("notADomain", "{domain} isn't a domain, such as youtube.com", new Dictionary<string, object?> { ["domain"] = domain });

    /// <summary>
    /// The domains in a setting's value: one per line, in lower case, without spaces, a leading <c>www.</c> or a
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
