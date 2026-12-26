using Naqel.Storage;

namespace Naqel.Contracts;

/// <summary>
/// Naqel's own settings.
/// </summary>
public interface ISettingsOperations
{
    /// <summary>
    /// The settings as they are.
    /// </summary>
    Task<NaqelSettings> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes the settings; they take effect right away.
    /// </summary>
    /// <returns>The settings as they are now</returns>
    /// <exception cref="NaqelException">A value isn't valid (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task<NaqelSettings> SetAsync(NaqelSettings settings, CancellationToken cancellationToken = default);
}

/// <summary>
/// Naqel's own settings.
/// </summary>
public sealed record NaqelSettings
{
    /// <summary>How many jobs may transfer at once.</summary>
    public int MaxActiveJobs { get; init; } = 3;

    /// <summary>
    /// How many jobs may transfer at once from one site, or 0 for no limit but <see cref="MaxActiveJobs"/>, for sites
    /// that let only so many run at once; the others wait, while jobs from other sites go on. A site's plugin can have a
    /// limit of its own.
    /// </summary>
    public int MaxActiveJobsPerHost { get; init; }

    /// <summary>How many connections a new job uses at most, unless it says otherwise.</summary>
    public int ConnectionsPerJob { get; init; } = 4;

    /// <summary>The most bytes per second all jobs together may transfer, or 0 for no limit.</summary>
    public long MaxBytesPerSecond { get; init; }

    /// <summary>
    /// Where jobs save to when they're added without a destination and none of the <see cref="Rules"/> is for them, or
    /// <c>null</c>.
    /// </summary>
    public Uri? DefaultDestination { get; init; }

    /// <summary>
    /// Where jobs added without a destination go by what they are, such as videos into a folder of their own: the first
    /// rule that's for a job says, once its engine knows what it holds, before anything is saved.
    /// </summary>
    public IReadOnlyList<DestinationRule> Rules { get; init; } = [];

    /// <summary>
    /// What a new job's writes do when a file is there already, unless it says otherwise: keep both, the new file
    /// under another name such as <c>a (1).txt</c>, replace it, or fail.
    /// </summary>
    public WriteMode WriteMode { get; init; } = WriteMode.KeepBoth;

    /// <summary>
    /// The names of the resolvers (<see cref="ResolverInfo.Name"/>) in the order a job goes to the first that takes its link,
    /// while none is chosen for it; empty for Naqel's own order. One that isn't named, as its plugin is new, comes before
    /// Naqel's own, and a name nothing has now is kept for when its plugin is back.
    /// </summary>
    public IReadOnlyList<string> ResolverOrder { get; init; } = [];

    /// <summary>
    /// Whether a job's finished files that another resolver takes continue as its jobs, into the same
    /// destination, such as a torrent file downloaded over HTTP as a torrent.
    /// </summary>
    public bool StartFollowUps { get; init; } = true;

    /// <summary>
    /// Whether each file is read back once it's saved and compared with what was transferred, before it gets its name; what
    /// differs is transferred again. A transfer takes longer for it, by about the time writing took. Files a job put in its
    /// destination without copying them, and those of a torrent, whose pieces are checked anyway, aren't read back. It
    /// takes effect for files whose transfer starts after.
    /// </summary>
    public bool CheckSavedFiles { get; init; }

    /// <summary>
    /// Where the catalog finds plugins, searched in this order after the plugins that come with Naqel: NuGet feeds or
    /// folders of packages, each with a name and turned on or off.
    /// </summary>
    public IReadOnlyList<PluginSource> PluginSources { get; init; } = [];

    /// <summary>Whether the UI is light, dark, or as the system it's shown on is.</summary>
    public ColorScheme Scheme { get; init; } = ColorScheme.System;

    /// <summary>
    /// The language the UI speaks, as a language tag such as <c>en</c> or <c>ar</c>, or <c>null</c> for the language of
    /// the browser or system it's shown on. The UI knows its languages; one it doesn't speak falls back as the
    /// browser's does.
    /// </summary>
    public string? Language { get; init; }
}

/// <summary>
/// Whether the UI is light or dark.
/// </summary>
public enum ColorScheme
{
    /// <summary>As the system it's shown on is, and changing with it.</summary>
    System,

    /// <summary>Light.</summary>
    Light,

    /// <summary>Dark.</summary>
    Dark
}

/// <summary>
/// Which Naqel this is.
/// </summary>
/// <param name="Version">Naqel's version</param>
public sealed record NaqelInfo(string Version)
{
    /// <summary>The versions of these contracts it supports.</summary>
    public IReadOnlyList<int> ContractVersions { get; init; } = [NaqelContract.Version];

    /// <summary>
    /// Whether jobs may read and save local files anywhere, as on the desktop; otherwise only through storage
    /// locations, as on a server.
    /// </summary>
    public bool LocalFiles { get; init; }
}

/// <summary>
/// The version of these contracts.
/// </summary>
public static class NaqelContract
{
    /// <summary>
    /// The version, which changes when an operation or event changes in a way that older clients or servers don't
    /// understand.
    /// </summary>
    public const int Version = 1;
}

/// <summary>
/// A place the catalog finds plugins: a NuGet feed or a folder of packages.
/// </summary>
/// <param name="Name">What the UIs call it, such as <c>nuget.org</c></param>
/// <param name="Address">A NuGet feed's address, such as <c>https://api.nuget.org/v3/index.json</c>, or a folder of
/// packages where Naqel runs</param>
public sealed record PluginSource(string Name, string Address)
{
    /// <summary>Whether the catalog searches it, and looks for updates in it.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Whether it's the folder of plugins that come with Naqel, which the catalog always searches first; it isn't one of
    /// the settings' sources, and can't be changed.
    /// </summary>
    public bool BuiltIn { get; init; }
}
