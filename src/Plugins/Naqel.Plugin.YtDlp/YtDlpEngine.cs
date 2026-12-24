using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// Videos with yt-dlp: links to the sites it knows (<see cref="YtDlpSites"/>), but for the domains the user leaves out,
/// to those the user adds, and any page the user chooses the engine for. A job is one video, or a whole playlist where its transfer says so, downloaded into a
/// folder of the engine's own in the quality its transfer or the plugin's setting says, or asked; then moved into a folder
/// location, or copied into any other location through its storage.
/// </summary>
/// <remarks>
/// A paused job keeps what it downloaded, and yt-dlp continues it. The programs come on first use
/// (<see cref="YtDlpTools"/>), so a job prepares until they're there.
/// </remarks>
public sealed class YtDlpEngine : ITransferEngine
{
    /// <summary>The engine's name, kept with each of its jobs.</summary>
    public const string EngineName = "ytdlp";

    /// <summary>The key of a job's preset, among its settings: one's id, or <see cref="Preset.None"/>.</summary>
    public const string PresetSetting = "preset";

    /// <summary>The key of where in the video a job starts.</summary>
    public const string FromSetting = "from";

    /// <summary>The key of where in the video a job ends.</summary>
    public const string ToSetting = "to";

    /// <summary>The key of a job's own quality, among its settings.</summary>
    public const string QualitySetting = "quality";

    /// <summary>The key of a job's choice to download a link's whole playlist, among its settings.</summary>
    public const string PlaylistSetting = "playlist";

    /// <summary>The key of the format a job takes the picture from, where its quality is picked by hand.</summary>
    public const string VideoFormatSetting = "videoFormat";

    /// <summary>The key of the format a job takes the sound from.</summary>
    public const string AudioFormatSetting = "audioFormat";

    /// <summary>The key of the kind of file a job saves a video as.</summary>
    public const string ContainerSetting = "container";

    /// <summary>The key of the kind of file a job saves the sound alone as.</summary>
    public const string AudioFileSetting = "audioFile";

    /// <summary>The key of the languages of the subtitles a job puts into the video's file.</summary>
    public const string SubtitlesSetting = "subtitles";

    /// <summary>The key of the job setting for which of a playlist's videos to download, by their places in it, from 1, separated by commas.</summary>
    public const string VideosSetting = "videos";

    /// <summary>The most videos of a playlist listed to choose from, as each page of them is a request to its site.</summary>
    public const int MostListed = 100;

    /// <summary>How many transfers from YouTube, within <see cref="AskedWithin"/>, start without pausing first.</summary>
    internal const int AskedAtOnce = 5;

    // How long a transfer from YouTube counts among those of a short while
    private static readonly TimeSpan AskedWithin = TimeSpan.FromMinutes(10);

    /// <summary>The most videos a search finds.</summary>
    public const int MostFound = 20;

    // A site may never answer, and a picture is only a picture
    private static readonly TimeSpan DescribeTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ThumbnailTimeout = TimeSpan.FromSeconds(10);
    private const int MaxThumbnail = 2_000_000;

    // For choosing another preset, not for long, as addresses of formats end and videos change
    private static readonly TimeSpan LookedAt = TimeSpan.FromMinutes(5);
    private const int MostLooks = 20;
    private static readonly Uri YouTubeLink = new("https://www.youtube.com/");

    // Each look at a link is a process of its own
    private readonly SemaphoreSlim _inspecting = new(3);
    private readonly CancellationTokenSource _stopping = new();
    private readonly HttpClient _http;
    private readonly IPluginLocalizer _localizer;
    private readonly IPluginEntries _entries;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<(string Link, bool Whole, string Connection), Look> _looks = new();
    private readonly ConcurrentDictionary<string, YtDlpJob> _jobs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<YtDlpJob, bool> _downloading = new();
    private readonly Func<string, string?> _setting;
    private readonly Queue<DateTimeOffset> _asked = new();
    private long _limit;
    private long _sharedLimit;
    private int _sharing;
    private string? _sitesAsked;
    private IEngineHost? _host;

    /// <summary>
    /// An engine that runs <paramref name="tools"/>' yt-dlp, with the plugin's settings.
    /// </summary>
    /// <param name="setting">The plugin's setting by key, read anew each time, as it may change</param>
    /// <param name="tools">The programs, which the engine disposes of with itself</param>
    /// <param name="runner">What runs them</param>
    /// <param name="directory">The plugin's folder: it downloads into <c>work</c> there, a folder for each job</param>
    /// <param name="http">Gets a video's thumbnail</param>
    /// <param name="accounts">The user's accounts, for the sites signed in to (<see cref="SignIns"/>)</param>
    /// <param name="entries">The plugin's lists, for the user's presets (<see cref="Presets"/>)</param>
    /// <param name="localizer">Words what it says of a link before there's a job</param>
    /// <param name="browsers">The browsers whose cookies it can sign in with</param>
    /// <param name="time">The clock; the system's unless given</param>
    public YtDlpEngine(Func<string, string?> setting, YtDlpTools tools, IToolRunner runner, string directory, HttpClient http, IAccounts accounts, IPluginEntries entries, IPluginLocalizer localizer, Browsers browsers, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(browsers);
        _localizer = localizer;
        _entries = entries;
        _time = time ?? TimeProvider.System;
        _setting = setting;
        _http = http;
        Tools = tools;
        Sites = new YtDlpSites(runner, Path.GetDirectoryName(tools.YtDlp)!);
        Runner = runner;
        Directory = Path.Combine(directory, "work");
        SignIns = new SiteSignIns(this, accounts, browsers, localizer, Path.Combine(directory, "sign-ins"), _time);
    }

    /// <inheritdoc />
    public string Name => EngineName;

    /// <inheritdoc />
    public string Title => "yt-dlp";

    /// <inheritdoc />
    public EngineCapabilities Capabilities { get; } = new() { Pause = true, JobLimits = true, EngineLimits = true, DeleteData = true, AnyLink = true };

    /// <inheritdoc />
    /// <remarks>
    /// Which qualities, formats and subtitles there are to choose from depends on the video (<see cref="InspectAsync"/>);
    /// the presets are those there are now.
    /// </remarks>
    public IReadOnlyList<SettingDefinition> JobSettings
    {
        get
        {
            var presets = Presets;
            return
            [
                new(PresetSetting, "Preset", SettingKind.Choice)
                {
                    Default = presets.FirstOrDefault(preset => preset.IsDefault)?.Id ?? Preset.None,
                    Choices = [Preset.None, .. presets.Select(preset => preset.Id)],
                    ChoiceTitles = presets.Prepend(new Preset(Preset.None, "None")).ToDictionary(preset => preset.Id, preset => preset.Title, StringComparer.Ordinal)
                },
                .. OwnSettings
            ];
        }
    }

    // Those a job has besides its preset
    private static IReadOnlyList<SettingDefinition> OwnSettings { get; } =
    [
        new(QualitySetting, "Quality", SettingKind.Choice) { ChoiceTitles = VideoQuality.OwnChoiceTitles },
        new(VideoFormatSetting, "Video format", SettingKind.Choice),
        new(AudioFormatSetting, "Audio format", SettingKind.Choice),
        new(ContainerSetting, "Save as", SettingKind.Choice)
        {
            Description = "Changing the kind of file keeps the picture and the sound as they are.",
            Default = DownloadChoices.AnyContainer,
            Choices = DownloadChoices.Containers,
            ChoiceTitles = new Dictionary<string, string> { [DownloadChoices.AnyContainer] = "As it comes" }
        },
        new(AudioFileSetting, "Save audio as", SettingKind.Choice)
        {
            Default = DownloadChoices.OriginalAudio,
            Choices = DownloadChoices.AudioFiles,
            ChoiceTitles = new Dictionary<string, string> { [DownloadChoices.OriginalAudio] = "As it comes" }
        },
        new(SubtitlesSetting, "Subtitles", SettingKind.Choice)
        {
            Description = "Put into the video's file, to turn on in the player.",
            Multiple = true
        },
        new(PlaylistSetting, "Whole playlist", SettingKind.Boolean)
        {
            Description = "Downloads every video of the playlist the link is in, into a folder of the playlist's name",
            Default = "false"
        },
        new(VideosSetting, "Videos", SettingKind.Choice) { Multiple = true },
        new(FromSetting, "Start at", SettingKind.Text) { Description = "Downloads only a part of the video, from there on, such as 1:30.", Advanced = true },
        new(ToSetting, "End at", SettingKind.Text) { Description = "Downloads only a part of the video, up to there, such as 4:00.", Advanced = true },
        .. PlaylistChoices.Settings,
        new(Preset.LanguagesKey, "Subtitles", SettingKind.Text) { Description = "The codes of the languages to put into the files, such as en, de, or all." },
        .. Preset.TransferSettings
    ];

    /// <inheritdoc />
    /// <remarks>yt-dlp's version, once it's there.</remarks>
    public IReadOnlyList<EngineFact> Facts => Tools.Version is { } version ? [EngineFact.TextOf("version", "yt-dlp", version)] : [];

    /// <summary>How long after the jobs that download changed their shares of the engine's limit do.</summary>
    public TimeSpan SharingDelay { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>The sites yt-dlp knows.</summary>
    public YtDlpSites Sites { get; }

    /// <summary>The presets there are: Naqel's own, then the user's.</summary>
    public IReadOnlyList<Preset> Presets => [.. Preset.BuiltIn, .. _entries.OfKind(Preset.KindName).Select(Preset.Of)];

    /// <summary>
    /// The preset a job's settings choose, or the user's for every transfer where they choose none, or else what the plugin's
    /// settings say, which also say what a preset leaves open: the language of the sound, and yt-dlp's own options.
    /// </summary>
    /// <exception cref="RefusedChoiceException">The preset chosen was removed</exception>
    internal Preset PresetOf(Uri reference, IReadOnlyDictionary<string, string> settings)
    {
        var defaults = Preset.OfSettings(_setting);
        var chosen = settings.GetValueOrDefault(PresetSetting) switch
        {
            Preset.None => null,
            { Length: > 0 } id => Presets.FirstOrDefault(preset => preset.Id == id) ?? throw new RefusedChoiceException("noPreset", "The preset it was added with is gone"),
            // A link to YouTube Music is to a song
            _ => Presets.FirstOrDefault(preset => preset.IsDefault) ?? (YouTube.IsMusic(reference) ? Preset.BuiltIn.Single(preset => preset.Id == Preset.Music) : null)
        };
        return chosen == null ? defaults : chosen with { AudioLanguage = chosen.AudioLanguage ?? defaults.AudioLanguage, Options = chosen.Options ?? defaults.Options };
    }

    /// <summary>The sites the user signed in to.</summary>
    public SiteSignIns SignIns { get; }

    /// <summary>The programs it runs.</summary>
    public YtDlpTools Tools { get; }

    internal IToolRunner Runner { get; }

    internal string Directory { get; }

    internal IEngineHost Host => _host ?? throw new InvalidOperationException("The engine hasn't started");

    /// <summary>The quality the plugin's setting says, for a job that doesn't say its own.</summary>
    internal string Quality => _setting(YtDlpPlugin.QualitySetting) is { } quality && VideoQuality.Choices.Contains(quality) ? quality : VideoQuality.Best;

    /// <summary>Whether to pause between a playlist's videos on YouTube, so it isn't asked too much.</summary>
    internal bool IsEasy => !bool.TryParse(_setting(YtDlpPlugin.EasySetting), out var easy) || easy;

    /// <summary>
    /// Counts a transfer that asks YouTube for a video, and says whether it's one of many in a short while, such as one for
    /// each of a playlist's: those pause as a playlist does.
    /// </summary>
    internal bool IsOneOfMany()
    {
        lock (_asked)
        {
            var now = _time.GetUtcNow();
            while (_asked.TryPeek(out var first) && now - first > AskedWithin)
            {
                _asked.Dequeue();
            }
            _asked.Enqueue(now);
            return _asked.Count > AskedAtOnce;
        }
    }

    /// <summary>Whether to look for a new yt-dlp once a day.</summary>
    internal bool KeepUpToDate => !bool.TryParse(_setting(YtDlpPlugin.AutoUpdateSetting), out var update) || update;

    /// <inheritdoc />
    /// <remarks>
    /// A web link to a site yt-dlp knows, unless the plugin's settings leave its domain out, or to a domain they add; a
    /// domain stands for its subdomains too, as <c>youtube.com</c> does for <c>m.youtube.com</c>.
    /// </remarks>
    public bool CanHandle(Uri reference) =>
        reference is { IsAbsoluteUri: true } && (reference.Scheme == Uri.UriSchemeHttps || reference.Scheme == Uri.UriSchemeHttp)
        && (IsIn(reference, _setting(YtDlpPlugin.SitesSetting))
            || !IsIn(reference, _setting(YtDlpPlugin.ExcludedSetting) ?? string.Join('\n', YtDlpPlugin.DefaultExcluded)) && Sites.Know(reference));

    /// <inheritdoc />
    /// <remarks>YouTube's links have several hosts, which are one site to ask only so much of.</remarks>
    public JobHost? HostOf(Uri reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return YouTube.Is(reference) ? new JobHost("youtube.com") : null;
    }

    private static bool IsIn(Uri reference, string? domains) => YtDlpPlugin.SitesOf(domains).Any(domain =>
        reference.IdnHost.Equals(domain, StringComparison.OrdinalIgnoreCase) || reference.IdnHost.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Gets the programs that aren't there, and a new yt-dlp once a day while it's kept up to date; and has a new one say
    /// the sites it knows, beside what waits for the programs.
    /// </summary>
    /// <exception cref="TransferException">A program couldn't be downloaded</exception>
    internal async Task ReadyAsync(CancellationToken cancellationToken)
    {
        await Tools.EnsureAsync(KeepUpToDate, cancellationToken).ConfigureAwait(false);
        // Once for each version, also for one that can't say them
        if (Tools.Version is { } version && Interlocked.Exchange(ref _sitesAsked, version) != version)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await Sites.KeepUpAsync(Tools.YtDlp, version, _stopping.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Naqel stops, or the plugin goes
                }
            }, CancellationToken.None);
        }
    }

    /// <summary>Gets the newest of each program now, with the sites yt-dlp knows then.</summary>
    /// <returns>yt-dlp's version</returns>
    /// <exception cref="TransferException">A program couldn't be downloaded</exception>
    public async Task<string> UpdateAsync(CancellationToken cancellationToken)
    {
        var version = await Tools.UpdateAsync(cancellationToken).ConfigureAwait(false);
        await Sites.KeepUpAsync(Tools.YtDlp, version, cancellationToken).ConfigureAwait(false);
        return version;
    }

    /// <inheritdoc />
    /// <remarks>
    /// yt-dlp describes the video, or the playlist it's in where <see cref="PlaylistSetting"/> says so; the first time, it
    /// gets the programs too, and goes on with that when the caller stops waiting. Looking again with another preset asks
    /// the site nothing anew.
    /// </remarks>
    public async Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(settings);
        await ReadyAsync(_stopping.Token).WaitAsync(cancellationToken).ConfigureAwait(false);
        Preset preset;
        try
        {
            preset = PresetOf(reference, settings);
        }
        catch (RefusedChoiceException refused)
        {
            throw new ArgumentException(refused.Worded(_localizer), refused);
        }
        var extra = ExtraOptions.Parse(preset.With(settings).Options);
        // Of a channel, the part chosen, or its videos where it's several
        var channel = YouTube.IsWholeChannel(reference);
        var tabs = PlaylistChoices.TabsOf(settings);
        var looked = channel ? YouTube.TabOf(reference, tabs[0]) : reference;
        var link = (looked.AbsoluteUri, IsWholePlaylist(settings), string.Join('\n', extra.Connection));
        // With what's chosen, it was looked at a moment ago
        if (settings.Count == 0 || !_looks.TryGetValue(link, out var look) || _time.GetUtcNow() - look.At > LookedAt)
        {
            look = await LookAsync(looked, link.Item2, extra.Connection, cancellationToken).ConfigureAwait(false);
            foreach (var old in _looks.OrderByDescending(each => each.Value.At).Where((each, i) => i >= MostLooks - 1 || _time.GetUtcNow() - each.Value.At > LookedAt).ToList())
            {
                _looks.TryRemove(old.Key, out _);
            }
            _looks[link] = look;
        }
        var description = look.Description;
        List<ViewBlock> blocks = [new FieldsBlock(description.SettingsFrom(JobSettings, Quality, preset, channel))];
        if (extra.Explain(_localizer) is { Length: > 0 } why)
        {
            blocks.Add(new NoticeBlock(NoticeTone.Warning, "Some options are left out")
            {
                Text = why,
                Key = "notices.leftOut",
                Arguments = new Dictionary<string, string> { ["why"] = why }
            });
        }
        // A playlist's videos, to choose from, the first of a long one; of a channel's several parts there's no one list
        if (description.Videos is { Count: > 1 } videos && (!channel || tabs.Count == 1))
        {
            blocks.Add(new ItemsBlock(VideosSetting, OwnSettings.Single(setting => setting.Key == VideosSetting).Title, videos)
            {
                ListSettings = [PlaylistSetting, .. PlaylistChoices.Settings.Select(setting => setting.Key)],
                HasMore = description.HasMore
            });
        }
        return new PluginView
        {
            Title = description.Title,
            Image = look.Image,
            ImageType = look.ImageType,
            Facts = description.Facts,
            Blocks = blocks,
            RefreshOn = [PresetSetting, Preset.AudioLanguageKey, Preset.OptionsKey, .. description.InPlaylist ? [PlaylistSetting] : Array.Empty<string>(), .. channel ? [PlaylistChoices.TabsKey] : Array.Empty<string>()]
        };
    }

    private async Task<Look> LookAsync(Uri reference, bool whole, IReadOnlyList<string> connection, CancellationToken cancellationToken)
    {
        var description = await WordedAsync(reference, () => DescribeAsync(reference, whole, connection, cancellationToken)).ConfigureAwait(false);
        var (image, type) = description.Thumbnail is { } thumbnail ? await ThumbnailAsync(thumbnail, cancellationToken).ConfigureAwait(false) : default;
        return new Look(_time.GetUtcNow(), description, image, type);
    }

    // What yt-dlp said of a link, and when
    private sealed record Look(DateTimeOffset At, VideoDescription Description, ReadOnlyMemory<byte> Image, string? ImageType);

    /// <inheritdoc />
    public string? CannotSaveTo(Uri destination) =>
        _host is { } host && host.LocalPath(destination) == null && !host.TryLocate(destination, out _, out _)
            ? "Videos are saved only into locations, or a folder of this computer in the desktop app"
            : null;

    /// <inheritdoc />
    public Task StartAsync(IEngineHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        SignIns.CleanUp();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IEngineJob> AddAsync(JobRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var job = _jobs.GetOrAdd(request.JobId, _ => new YtDlpJob(this, request));
        job.Start();
        return Task.FromResult<IEngineJob>(job);
    }

    /// <inheritdoc />
    public Task<IEngineJob?> AttachAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(engineJobId);
        // What it downloaded is in its folder, and what it chose and saved in the engine state
        return Task.FromResult<IEngineJob?>(_jobs.GetOrAdd(engineJobId, _ => new YtDlpJob(this, request)));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> FilesOfAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var kept = new YtDlpJob(this, request);
        return await (_jobs.GetValueOrDefault(engineJobId) ?? kept).FilesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task FilesMovedAsync(JobRequest request, string engineJobId, ItemMove move, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(move);
        // One that completed before Naqel started isn't here, but what's kept of it is
        using var kept = new YtDlpJob(this, request);
        await (_jobs.GetValueOrDefault(engineJobId) ?? kept).MovedAsync(move, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Each yt-dlp limits only itself, so the jobs that download share the limit evenly (<see cref="Share"/>), and a share
    /// that changes has their yt-dlps run anew with it.
    /// </remarks>
    public Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        Volatile.Write(ref _limit, limits.MaxBytesPerSecond);
        ShareAnew();
        return Task.CompletedTask;
    }

    /// <summary>What one of the jobs that download now may use of the engine's limit, in bytes per second, or 0 for no limit.</summary>
    internal long Share => Volatile.Read(ref _limit) is > 0 and var limit ? Math.Max(1, limit / Math.Max(1, _downloading.Count)) : 0;

    /// <summary>Counts a job among those that download, which share the engine's limit, until it's disposed of.</summary>
    internal IDisposable Downloading(YtDlpJob job)
    {
        _downloading[job] = true;
        ShareAnew();
        return new Download(this, job);
    }

    // A little later, as one job ending has the next one start, which leaves the shares as they were
    private void ShareAnew()
    {
        if (Volatile.Read(ref _limit) == 0 && Volatile.Read(ref _sharedLimit) == 0 || Interlocked.Exchange(ref _sharing, 1) == 1)
        {
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(SharingDelay, _stopping.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            Volatile.Write(ref _sharing, 0);
            Volatile.Write(ref _sharedLimit, Volatile.Read(ref _limit));
            foreach (var job in _downloading.Keys)
            {
                job.ApplyLimits();
            }
        });
    }

    private sealed class Download(YtDlpEngine engine, YtDlpJob job) : IDisposable
    {
        public void Dispose()
        {
            if (engine._downloading.TryRemove(job, out _))
            {
                engine.ShareAnew();
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var job in _jobs.Values)
        {
            await job.StopAsync().ConfigureAwait(false);
            job.Dispose();
        }
        _jobs.Clear();
        // After the jobs, which stop on their own terms: getting the programs, and looks at links
        await _stopping.CancelAsync().ConfigureAwait(false);
        Tools.Dispose();
    }

    /// <summary>Whether a job's settings say to take the whole playlist its link is in.</summary>
    internal static bool IsWholePlaylist(IReadOnlyDictionary<string, string> settings) =>
        bool.TryParse(settings.GetValueOrDefault(PlaylistSetting), out var whole) && whole;

    /// <summary>The arguments every run has: the programs, without the user's own yt-dlp configuration.</summary>
    internal IEnumerable<string> CommonArguments(bool wholePlaylist) =>
    [
        "--ignore-config", wholePlaylist ? "--yes-playlist" : "--no-playlist",
        "--js-runtimes", "deno:" + Tools.Deno,
        "--ffmpeg-location", Tools.Ffmpeg
    ];

    /// <summary>Has yt-dlp describe a link: a video, or a playlist with its first videos.</summary>
    /// <exception cref="TransferException">yt-dlp can't read it, saying why</exception>
    internal Task<VideoDescription> DescribeAsync(Uri reference, bool wholePlaylist, IReadOnlyList<string> connection, CancellationToken cancellationToken) =>
        // With -v it also says whether a video is in a playlist the link names. A playlist is listed quickly, without looking
        // at any of its videos, and only as far as is shown: the fewest requests its site can be asked with
        ReadAsync([.. CommonArguments(wholePlaylist), .. connection, "-v", "--flat-playlist", "--playlist-items", "1:" + MostListed.ToString(CultureInfo.InvariantCulture), "--dump-single-json", "--", reference.AbsoluteUri],
            (described, output) => new VideoDescription(described, output.InPlaylist), cancellationToken);

    /// <summary>
    /// Has yt-dlp take the options typed, without downloading anything, to try them before they're kept.
    /// </summary>
    /// <returns>What yt-dlp takes, and what's left out and why, in Naqel's language</returns>
    /// <exception cref="TransferException">yt-dlp refuses one, saying why</exception>
    internal async Task<string> TryOptionsAsync(string? options, CancellationToken cancellationToken)
    {
        var extra = ExtraOptions.Parse(options);
        if (extra.Arguments.Count > 0)
        {
            await ReadyAsync(_stopping.Token).WaitAsync(cancellationToken).ConfigureAwait(false);
            var output = new YtDlpOutput();
            var exit = await Runner.RunAsync(Tools.YtDlp, ["--ignore-config", "--plugin-dirs", await Sites.PluginsAsync(cancellationToken).ConfigureAwait(false), "--simulate", .. extra.Arguments, "--", YtDlpSites.NothingLink],
                _ => { }, output.TakeError, cancellationToken).ConfigureAwait(false);
            if (exit != 0)
            {
                throw output.Failure(exit);
            }
        }
        var taken = extra.Arguments.Count > 0 ? _localizer.Format("optionsTaken", "yt-dlp takes these options.") : _localizer.Format("noOptions", "There are no options for yt-dlp.");
        return extra.LeftOut.Count == 0 ? taken : $"{taken} {_localizer.Format("leftOut.title", "Left out:")} {extra.Explain(_localizer)}";
    }

    /// <summary>
    /// Has yt-dlp search YouTube: the first <see cref="MostFound"/> videos it finds, from a quick list that has no formats,
    /// each with its picture, which Naqel fetches; the first time, it gets the programs too, and goes on with that when the
    /// caller stops waiting.
    /// </summary>
    /// <exception cref="TransferException">yt-dlp can't search, saying why</exception>
    internal async Task<IReadOnlyList<FoundVideo>> SearchAsync(string query, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        await ReadyAsync(_stopping.Token).WaitAsync(cancellationToken).ConfigureAwait(false);
        var found = await WordedAsync(YouTubeLink, () => ReadAsync([.. CommonArguments(wholePlaylist: true), .. ExtraOptions.Parse(Preset.OfSettings(_setting).Options).Connection, "--flat-playlist", "--dump-single-json", "--", $"ytsearch{MostFound}:{query.Trim()}"],
            (results, _) => VideoDescription.FoundOf(results), cancellationToken)).ConfigureAwait(false);
        return await Task.WhenAll(found.Select(async video => video.Thumbnail is { } thumbnail
            && await ThumbnailAsync(thumbnail, cancellationToken).ConfigureAwait(false) is { Type: { } type } picture
                ? video with { Image = picture.Image, ImageType = type }
                : video)).ConfigureAwait(false);
    }

    /// <summary>
    /// What to say where a site wants a sign-in, after what yt-dlp said, <c>{reason}</c>: another one where the user signed in
    /// to it already. Its key, among the messages before there's a job and the errors of one, and its English.
    /// </summary>
    internal (string Key, string English) SignInError(Uri reference) => SignIns.IsSignedInTo(reference)
        ? ("signInAgain", "{reason} The sign-in to the site may have ended: sign in to it again under Accounts, then retry.")
        : ("signIn", "{reason} Sign in to the site under Accounts, then retry.");

    // What a site that wants a sign-in said, in Naqel's language, as there's no job to keep it by its key
    private async Task<T> WordedAsync<T>(Uri reference, Func<Task<T>> ask)
    {
        try
        {
            return await ask().ConfigureAwait(false);
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.Unauthorized)
        {
            var (key, english) = SignInError(reference);
            throw new TransferException(_localizer.Format(key, english, new Dictionary<string, object?> { ["reason"] = ex.Message }), ex.Kind, side: ex.Side, innerException: ex);
        }
    }

    /// <summary>
    /// Runs yt-dlp signed in wherever the user is (<see cref="SignIns"/>), and keeps the cookies the sites renewed.
    /// </summary>
    /// <returns>Its exit code</returns>
    internal async Task<int> RunAsync(IReadOnlyList<string> arguments, Action<string> output, Action<string> errors, CancellationToken cancellationToken)
    {
        using var signedIn = await SignIns.ForRunAsync(cancellationToken).ConfigureAwait(false);
        var exit = await Runner.RunAsync(Tools.YtDlp, [.. signedIn.Arguments, .. arguments], output, errors, cancellationToken).ConfigureAwait(false);
        await signedIn.EndedAsync(CancellationToken.None).ConfigureAwait(false);
        return exit;
    }

    // Runs yt-dlp for what it says as JSON, three at once at most, and reads that
    private async Task<T> ReadAsync<T>(IReadOnlyList<string> arguments, Func<JsonElement, YtDlpOutput, T> read, CancellationToken cancellationToken)
    {
        await _inspecting.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping.Token);
            timeout.CancelAfter(DescribeTimeout);
            var json = new StringBuilder();
            var output = new YtDlpOutput();
            var exit = await RunAsync(arguments, line => json.AppendLine(line), output.TakeError, timeout.Token).ConfigureAwait(false);
            if (exit != 0)
            {
                throw output.Failure(exit);
            }
            using var document = JsonDocument.Parse(json.ToString());
            return read(document.RootElement, output);
        }
        catch (JsonException ex)
        {
            throw new TransferException("yt-dlp didn't say what's there", TransferErrorKind.Protocol, side: TransferSide.Engine, innerException: ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TransferException("The site took too long to answer", TransferErrorKind.Timeout, isTransient: true, side: TransferSide.Source, innerException: ex);
        }
        finally
        {
            _inspecting.Release();
        }
    }

    // Naqel gets the picture, not the browser, which asks nothing of other hosts; without one the rest is still there
    internal async Task<(ReadOnlyMemory<byte> Image, string? Type)> ThumbnailAsync(Uri address, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ThumbnailTimeout);
        try
        {
            using var response = await _http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType is not { } type || !type.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return default;
            }
            using var image = new MemoryStream();
            var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    if (image.Length + read > MaxThumbnail)
                    {
                        return default;
                    }
                    image.Write(buffer, 0, read);
                }
            }
            return (image.ToArray(), type);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return default;
        }
    }

    internal void Forget(YtDlpJob job) => _jobs.TryRemove(job.Id, out _);
}
