using Naqel.Contracts;
using Naqel.Data;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// How a host runs Naqel: where it keeps its data, and what's different about where it runs.
/// </summary>
public sealed class NaqelAppOptions
{
    /// <summary>
    /// The one folder Naqel keeps everything in: the database, the plugins and their data, and the keys for secrets.
    /// </summary>
    public required string DataDirectory { get; init; }

    /// <summary>
    /// Encrypts secrets, such as account tokens and passwords. By default, data protection with its keys in the data
    /// folder; a desktop host can use the OS's secure storage instead.
    /// </summary>
    public ISecretProtector? SecretProtector { get; init; }

    /// <summary>
    /// Whether transfers may read and save local files anywhere, as the desktop app does. A server says no, so transfers reach
    /// its files only through the storage locations set up on it.
    /// </summary>
    public bool LocalFiles { get; init; } = true;

    /// <summary>
    /// The catalog's sources until the user changes them.
    /// </summary>
    public IReadOnlyList<PluginSource> DefaultPluginSources { get; init; } = [SourceAt("https://api.nuget.org/v3/index.json")];

    /// <summary>
    /// A plugin source at an address, named after it: a feed after its host, without an <c>api.</c> in front
    /// (<c>nuget.org</c>), a folder after its own name.
    /// </summary>
    /// <param name="address">A NuGet feed's address, or a folder of packages</param>
    public static PluginSource SourceAt(string address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        var name = Uri.TryCreate(address, UriKind.Absolute, out var uri) && !uri.IsFile
            ? (uri.Host.StartsWith("api.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host)
            : Path.GetFileName(Path.TrimEndingDirectorySeparator(address));
        return new PluginSource(name is { Length: > 0 } ? name : address, address);
    }

    /// <summary>
    /// The ids of plugins Naqel installs from the catalog's sources as it starts, each once: one the user removes stays
    /// removed for as long as it's named here.
    /// </summary>
    public IReadOnlyList<string> Plugins { get; init; } = [];

    /// <summary>
    /// A folder with packages of Naqel's own plugins that came with the app: installed as Naqel starts and updated with the app,
    /// where one the user removes stays removed. The packages with all plugins have <see cref="IncludedPluginsBesideApp"/>;
    /// without the folder there are none.
    /// </summary>
    public string? IncludedPlugins { get; init; }

    /// <summary>
    /// Where <c>build/package.py</c> and the image put the plugins that come with the app.
    /// </summary>
    public static string IncludedPluginsBesideApp => Path.Combine(AppContext.BaseDirectory, "plugins");

    /// <summary>
    /// A folder made a storage location on the first start, named <see cref="DefaultLocationName"/>, and where transfers go
    /// unless told otherwise, such as the system's Downloads folder. Made once: removed, it stays removed. <c>null</c>
    /// for none.
    /// </summary>
    public string? DefaultLocation { get; init; }

    /// <summary>
    /// The name of the location made of <see cref="DefaultLocation"/>.
    /// </summary>
    public string DefaultLocationName { get; init; } = "files";

    /// <summary>
    /// The full path of the folder transfers work in where they need one, such as a video's while it's downloaded, until the
    /// user sets another; one that's there, as Naqel doesn't make it. <c>null</c> for <c>work</c> in the data folder.
    /// </summary>
    public string? WorkFolder { get; init; }

    /// <summary>
    /// The most bytes transfers may have in <see cref="WorkFolder"/> together, or 0 for no limit but its disk's, of which
    /// 2 GB always stay available. <c>null</c> for no limit in a folder named, and 10 GB in the data folder.
    /// </summary>
    public long? WorkFolderLimit { get; init; }

    /// <summary>What the work folder is used for until the user says otherwise.</summary>
    public WorkFolderUse WorkFolderUse { get; init; }

    /// <summary>
    /// What the host builds in besides Naqel's own, registered like a plugin and ordered with the plugins.
    /// </summary>
    public IList<BuiltInPlugin> BuiltIns { get; } = new List<BuiltInPlugin>();

    /// <summary>
    /// How often the progress of running transfers is reported.
    /// </summary>
    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Naqel's version, as <see cref="Contracts.NaqelInfo"/> reports it.
    /// </summary>
    public string Version { get; init; } = typeof(NaqelAppOptions).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), inherit: false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
        .FirstOrDefault()?.InformationalVersion ?? "0.0.0";

    /// <summary>
    /// The clock; tests replace it.
    /// </summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// What sends Naqel's requests over HTTP, or <c>null</c> for the network; tests replace it.
    /// </summary>
    internal HttpMessageHandler? Web { get; init; }

    /// <summary>
    /// The folders Firefox keeps its profiles in, whose cookies the user can sign in to websites with; tests replace them.
    /// </summary>
    internal IReadOnlyList<string> FirefoxProfiles { get; init; } = Firefox.ProfileFolders;
}

/// <summary>
/// Something a host builds in, registered like a plugin.
/// </summary>
/// <param name="Id">Its id, among the plugins</param>
/// <param name="Register">Adds what it offers</param>
public sealed record BuiltInPlugin(string Id, Action<IPluginRegistry> Register);
