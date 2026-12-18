using System.Collections.Concurrent;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// Videos with yt-dlp: links to the sites in the plugin's list, and any page the user chooses the engine for, which
/// yt-dlp knows thousands of. A job is one video, or a whole playlist where its transfer says so, downloaded into a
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

    /// <summary>The key of a job's own quality, among its settings.</summary>
    public const string QualitySetting = "quality";

    /// <summary>The key of a job's choice to download a link's whole playlist, among its settings.</summary>
    public const string PlaylistSetting = "playlist";

    private readonly ConcurrentDictionary<string, YtDlpJob> _jobs = new(StringComparer.Ordinal);
    private readonly Func<string, string?> _setting;
    private IEngineHost? _host;

    /// <summary>
    /// An engine that runs <paramref name="tools"/>' yt-dlp, with the plugin's settings.
    /// </summary>
    /// <param name="setting">The plugin's setting by key, read anew each time, as it may change</param>
    /// <param name="tools">The programs, which the engine disposes of with itself</param>
    /// <param name="runner">What runs them</param>
    /// <param name="directory">The folder it downloads into, a folder for each job</param>
    public YtDlpEngine(Func<string, string?> setting, YtDlpTools tools, IToolRunner runner, string directory)
    {
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _setting = setting;
        Tools = tools;
        Runner = runner;
        Directory = directory;
    }

    /// <inheritdoc />
    public string Name => EngineName;

    /// <inheritdoc />
    public string Title => "yt-dlp";

    /// <inheritdoc />
    public EngineCapabilities Capabilities { get; } = new() { Pause = true, JobLimits = true, DeleteData = true, AnyLink = true };

    /// <inheritdoc />
    public IReadOnlyList<SettingDefinition> JobSettings { get; } =
    [
        new(QualitySetting, "Quality", SettingKind.Choice)
        {
            Description = "Which of the video's formats to download",
            Choices = VideoQuality.Choices,
            ChoiceTitles = VideoQuality.ChoiceTitles
        },
        new(PlaylistSetting, "Whole playlist", SettingKind.Boolean)
        {
            Description = "A link to a playlist, or to a video in one, downloads every video in it, into a folder of the playlist's name",
            Default = "false"
        }
    ];

    /// <inheritdoc />
    /// <remarks>yt-dlp's version, once it's there.</remarks>
    public IReadOnlyList<EngineFact> Facts => Tools.Version is { } version ? [EngineFact.TextOf("version", "yt-dlp", version)] : [];

    /// <summary>The programs it runs.</summary>
    public YtDlpTools Tools { get; }

    internal IToolRunner Runner { get; }

    internal string Directory { get; }

    internal IEngineHost Host => _host ?? throw new InvalidOperationException("The engine hasn't started");

    /// <summary>The quality the plugin's setting says, for a job that doesn't say its own.</summary>
    internal string Quality => _setting(YtDlpPlugin.QualitySetting) is { } quality && VideoQuality.Choices.Contains(quality) ? quality : VideoQuality.Best;

    /// <summary>Whether to look for a new yt-dlp once a day.</summary>
    internal bool KeepUpToDate => !bool.TryParse(_setting(YtDlpPlugin.AutoUpdateSetting), out var update) || update;

    /// <inheritdoc />
    /// <remarks>A link to a site in the plugin's list, or to one of its subdomains, such as <c>m.youtube.com</c>.</remarks>
    public bool CanHandle(Uri reference) =>
        reference is { IsAbsoluteUri: true } && (reference.Scheme == Uri.UriSchemeHttps || reference.Scheme == Uri.UriSchemeHttp)
        && YtDlpPlugin.SitesOf(_setting(YtDlpPlugin.SitesSetting) ?? string.Join('\n', YtDlpPlugin.DefaultSites)).Any(site =>
            reference.IdnHost.Equals(site, StringComparison.OrdinalIgnoreCase)
            || reference.IdnHost.EndsWith("." + site, StringComparison.OrdinalIgnoreCase));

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
    /// <remarks>yt-dlp limits each job on its own, so there's nothing to do for all of them.</remarks>
    public Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var job in _jobs.Values)
        {
            await job.StopAsync().ConfigureAwait(false);
            job.Dispose();
        }
        _jobs.Clear();
        Tools.Dispose();
    }

    internal void Forget(YtDlpJob job) => _jobs.TryRemove(job.Id, out _);
}
