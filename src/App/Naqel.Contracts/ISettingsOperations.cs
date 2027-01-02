using Naqel.Plugins;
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

    /// <summary>
    /// The folder transfers work in where what they do needs one, such as a video's while it's downloaded: which it is, what
    /// holds it and how much room it has.
    /// </summary>
    Task<WorkFolderInfo> GetWorkFolderAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Tries whether transfers can work in a folder of the computer Naqel runs on, as is done before the settings keep it
    /// (<see cref="NaqelSettings.WorkFolder"/>): writes a file there, reads it back, renames and deletes it.
    /// </summary>
    /// <param name="path">The folder's full path; it must be there</param>
    /// <param name="cancellationToken">Stops waiting</param>
    /// <returns>What holds it, and how much room it has</returns>
    /// <exception cref="NaqelException">It isn't a folder (<see cref="NaqelErrorCode.InvalidArgument"/>), can't be used
    /// (<see cref="NaqelErrorCode.Failed"/>), or is one transfers worked in whose share or disk isn't there now
    /// (<see cref="NaqelErrorCode.InvalidState"/>)</exception>
    Task<LocationDetails> TestWorkFolderAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Goes on with a work folder whose share or disk isn't there and won't be back, by what's there now, so the transfers that
    /// wait for it start. What they had on it isn't found anymore. Until then nothing is written in the folder, as that would
    /// fill the disk below it.
    /// </summary>
    /// <param name="path">The folder's full path, which <see cref="WorkFolderInfo.Problem"/> is about</param>
    /// <param name="cancellationToken">Stops waiting</param>
    /// <returns>What holds it now, and how much room it has</returns>
    /// <exception cref="NaqelException">It isn't a folder (<see cref="NaqelErrorCode.InvalidArgument"/>), or can't be used
    /// (<see cref="NaqelErrorCode.Failed"/>)</exception>
    Task<LocationDetails> UseWorkFolderWithoutMountAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>
/// Naqel's own settings.
/// </summary>
public sealed record NaqelSettings
{
    /// <summary>How many transfers may run at once.</summary>
    public int MaxActiveTransfers { get; init; } = 3;

    /// <summary>
    /// How many transfers may run at once with one site or server, whether they read from it or save to it, or 0 for no limit but
    /// <see cref="MaxActiveTransfers"/>, for those that let only so many run at once; the others wait, while transfers with
    /// other ends go on. A location (<see cref="LocationInfo.MaxActiveTransfers"/>) and a site's plugin can have a limit of their own.
    /// </summary>
    public int MaxActiveTransfersPerHost { get; init; }

    /// <summary>How many connections a new transfer uses at most, unless it says otherwise.</summary>
    public int ConnectionsPerTransfer { get; init; } = 4;

    /// <summary>The most bytes per second all transfers together may use, or 0 for no limit.</summary>
    public long MaxBytesPerSecond { get; init; }

    /// <summary>
    /// Where transfers save to when they're added without a destination and none of the <see cref="Rules"/> is for them, or
    /// <c>null</c>. A user name and password in a link here, in a rule or in a plugin source is kept but not given out: the link
    /// comes without, and keeps them when it's set as it came.
    /// </summary>
    public Uri? DefaultDestination { get; init; }

    /// <summary>Whether a user name or password is kept for <see cref="DefaultDestination"/>. Only Naqel says so; what's set is ignored.</summary>
    public bool DefaultDestinationHasPassword { get; init; }

    /// <summary>
    /// Where transfers added without a destination go by what they are, such as videos into a folder of their own: the first
    /// rule that's for a transfer says, once its engine knows what it holds, before anything is saved.
    /// </summary>
    public IReadOnlyList<DestinationRule> Rules { get; init; } = [];

    /// <summary>
    /// What a new transfer's writes do when a file is there already, unless it says otherwise: keep both, the new file
    /// under another name such as <c>a (1).txt</c>, replace it, or fail.
    /// </summary>
    public TransferWriteMode WriteMode { get; init; } = TransferWriteMode.KeepBoth;

    /// <summary>
    /// The names of the resolvers (<see cref="ResolverInfo.Name"/>) in the order a transfer goes to the first that takes its link,
    /// while none is chosen for it; empty for Naqel's own order. One that isn't named, as its plugin is new, comes before
    /// Naqel's own, and a name nothing has now is kept for when its plugin is back.
    /// </summary>
    public IReadOnlyList<string> ResolverOrder { get; init; } = [];

    /// <summary>
    /// Whether a transfer's finished files that another resolver takes continue as its transfers, into the same
    /// destination, such as a torrent file downloaded over HTTP as a torrent.
    /// </summary>
    public bool StartFollowUps { get; init; } = true;

    /// <summary>
    /// Whether each file is read back once it's saved and compared with what was transferred, before it gets its name; what
    /// differs is transferred again. A transfer takes longer for it, by about the time writing took. Files a transfer put in its
    /// destination without copying them, and those of a torrent, whose pieces are checked anyway, aren't read back. It
    /// takes effect for files begun after.
    /// </summary>
    public bool CheckSavedFiles { get; init; }

    /// <summary>
    /// The full path of the folder transfers work in where what they do needs one, such as a video's while it's downloaded:
    /// one that's there on the computer Naqel runs on, which may be on another disk or a mounted share. Naqel has a folder
    /// of its own in it. <c>null</c> for the one Naqel was started with (<see cref="WorkFolderInfo.StartedWith"/>).
    /// Transfers that have content in the one before finish there.
    /// </summary>
    public string? WorkFolder { get; init; }

    /// <summary>
    /// The most bytes transfers may have in the work folder together, or 0 for no limit but its disk's, of which 2 GB always
    /// stay available. <c>null</c> for no limit in <see cref="WorkFolder"/>, or, where that's <c>null</c> too, for the one
    /// Naqel was started with (<see cref="WorkFolderInfo.LimitStartedWith"/>).
    /// </summary>
    public long? WorkFolderLimit { get; init; }

    /// <summary>
    /// What the work folder is used for: only what needs one, or, where there's room, also what gets by without. <c>null</c> for
    /// what Naqel was started with (<see cref="WorkFolderInfo.UseStartedWith"/>). It takes effect for transfers that start
    /// after.
    /// </summary>
    public WorkFolderUse? WorkFolderUse { get; init; }

    /// <summary>
    /// The <c>User-Agent</c> sent with every request over HTTP, which some sites decide by, or <c>null</c> for Naqel's own. It takes
    /// effect with the next request.
    /// </summary>
    public string? UserAgent { get; init; }

    /// <summary>
    /// Where the catalog finds plugins, searched in this order: NuGet feeds or folders of packages, each with a name
    /// and turned on or off.
    /// </summary>
    public IReadOnlyList<PluginSource> PluginSources { get; init; } = [];

    /// <summary>
    /// Whether the user has been offered plugins to choose from, which the UI does once, as Naqel comes without any.
    /// </summary>
    public bool PluginsOffered { get; init; }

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
/// The folder transfers work in where what they do needs one.
/// </summary>
/// <param name="Path">Its full path, on the computer Naqel runs on</param>
/// <param name="Source">Where it's set</param>
public sealed record WorkFolderInfo(string Path, WorkFolderSource Source)
{
    /// <summary>The most bytes transfers may have there together, or <c>null</c> for no limit but its disk's.</summary>
    public long? Limit { get; init; }

    /// <summary>The bytes transfers have there now, those of transfers that finish in one before not included.</summary>
    public long Used { get; init; }

    /// <summary>What holds it, such as <c>/dev/sda1</c> or <c>10.0.0.2:/work</c>, or <c>null</c> where that isn't known.</summary>
    public string? Backend { get; init; }

    /// <summary>The backend's file system, such as <c>ext4</c> or <c>nfs4</c>, or <c>null</c> where that isn't known.</summary>
    public string? BackendType { get; init; }

    /// <summary>The bytes its disk or share has available, or <c>null</c> where that isn't known.</summary>
    public long? Available { get; init; }

    /// <summary>All the bytes its disk or share has, or <c>null</c> where that isn't known.</summary>
    public long? Total { get; init; }

    /// <summary>
    /// Why transfers can't work there now, such as as its share isn't mounted, with which those that need it wait, or
    /// <c>null</c>.
    /// </summary>
    public TransferError? Problem { get; init; }

    /// <summary>
    /// The one Naqel was started with, which the settings go back to with none of their own: a server's as it's configured, or
    /// <c>work</c> in Naqel's data folder.
    /// </summary>
    public string StartedWith { get; init; } = "";

    /// <summary>The limit of <see cref="StartedWith"/>, or <c>null</c> for none.</summary>
    public long? LimitStartedWith { get; init; }

    /// <summary>What it's used for now.</summary>
    public WorkFolderUse Use { get; init; }

    /// <summary>What it's used for unless the settings say.</summary>
    public WorkFolderUse UseStartedWith { get; init; }
}

/// <summary>
/// A folder to try as the work folder, or to go on with as it is.
/// </summary>
/// <param name="Path">Its full path, on the computer Naqel runs on</param>
public sealed record WorkFolderRequest(string Path);

/// <summary>
/// What the work folder is used for.
/// </summary>
public enum WorkFolderUse
{
    /// <summary>
    /// What can't do without, such as a video. A torrent to a storage that takes files only from their start to their end goes
    /// through a small part of it.
    /// </summary>
    WhenNeeded,

    /// <summary>
    /// Also torrents to such a storage, and files to one that can't continue an interrupted one, each as a whole where there's
    /// room for it: a torrent's pieces then come in any order, and a file whose upload breaks off is sent again from there.
    /// What there's no room for goes the other way at once.
    /// </summary>
    WhenThereIsRoom
}

/// <summary>
/// Where a work folder is set.
/// </summary>
public enum WorkFolderSource
{
    /// <summary>Nowhere: it's <c>work</c> in Naqel's data folder.</summary>
    Default,

    /// <summary>In how Naqel was started, such as a server's configuration.</summary>
    Configuration,

    /// <summary>In the settings (<see cref="NaqelSettings.WorkFolder"/>).</summary>
    Settings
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
    /// Whether transfers may read and save local files anywhere, as on the desktop; otherwise only through storage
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

    /// <summary>Whether a user name or password is kept for <see cref="Address"/>. Only Naqel says so; what's set is ignored.</summary>
    public bool HasPassword { get; init; }
}
