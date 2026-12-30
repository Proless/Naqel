using System.Reflection;
using Naqel.Http;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Where the plugin host finds plugins and keeps what belongs to them.
/// </summary>
public sealed class PluginHostOptions
{
    /// <summary>
    /// The folder plugins are installed in, one folder each, named by the plugin's id.
    /// </summary>
    public required string PluginsDirectory { get; init; }

    /// <summary>
    /// The folder each plugin gets a folder of its own in, for data it keeps; it stays when a plugin is updated.
    /// </summary>
    public required string DataDirectory { get; init; }

    /// <summary>
    /// Where the plugins' settings are kept; in memory by default.
    /// </summary>
    public ISettingsStore Settings { get; init; } = new MemorySettingsStore();

    /// <summary>
    /// Where the entries of the plugins' lists are kept.
    /// </summary>
    public IPluginEntryStore Entries { get; init; } = new MemoryPluginEntryStore();

    /// <summary>
    /// Naqel as the plugins see it, its version and language; the app sets the language from its settings.
    /// </summary>
    public IAppEnvironment Environment { get; init; } = new AppEnvironment(
        typeof(PluginHostOptions).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0");

    /// <summary>
    /// What downloads over HTTP for the plugins.
    /// </summary>
    public IDownloads Downloads { get; init; } = new HttpDownloads(HttpTransport.Default);

    /// <summary>
    /// The websites the user signed in to, for the plugins that say they use them; signed in nowhere by default.
    /// </summary>
    public IWebsites Websites { get; init; } = new NoWebsites();

    /// <summary>
    /// How long a plugin has to register what it brings; one that takes longer is left out.
    /// </summary>
    public TimeSpan LoadsWithin { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a plugin has to answer what it's asked at once, such as whether it takes a link; one that takes longer is
    /// asked nothing until it did.
    /// </summary>
    public TimeSpan AnswersWithin { get; init; } = PluginGuard.AnswersWithin;

    /// <summary>
    /// The clock that says when a plugin that doesn't stop is left behind.
    /// </summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    private sealed class NoWebsites : IWebsites
    {
        public Task<IReadOnlyList<WebsiteSignIn>> GetSignInsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<WebsiteSignIn>>([]);

        public Task RenewAsync(IReadOnlyList<WebsiteSignIn> given, IReadOnlyList<WebsiteCookie> cookies, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
