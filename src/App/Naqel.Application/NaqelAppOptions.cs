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
    /// Whether jobs may read and save local files anywhere, as the desktop app does. A server says no, so jobs reach
    /// its files only through the storage locations set up on it.
    /// </summary>
    public bool LocalFiles { get; init; } = true;

    /// <summary>
    /// The catalog's sources until the user changes them.
    /// </summary>
    public IReadOnlyList<string> DefaultPluginSources { get; init; } = ["https://api.nuget.org/v3/index.json"];

    /// <summary>
    /// A folder of plugin packages that comes with the host, such as <c>plugins</c> next to the app: installed as Naqel
    /// starts, each once, and a newer version of one still installed, and the catalog's first source (ADR-0022).
    /// <c>null</c> for none.
    /// </summary>
    public string? BundledPlugins { get; init; }

    /// <summary>
    /// A folder made a storage location named <c>downloads</c> on the first start, and where downloads go unless told
    /// otherwise, such as the system's Downloads folder (ADR-0022). Made once: removed, it stays removed. <c>null</c>
    /// for none.
    /// </summary>
    public string? DefaultLocation { get; init; }

    /// <summary>
    /// What the host builds in besides Naqel's own, registered like a plugin and ordered with the plugins.
    /// </summary>
    public IList<BuiltInPlugin> BuiltIns { get; } = new List<BuiltInPlugin>();

    /// <summary>
    /// How often the progress of running jobs is reported.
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
}

/// <summary>
/// Something a host builds in, registered like a plugin.
/// </summary>
/// <param name="Id">Its id, among the plugins</param>
/// <param name="Register">Adds what it offers</param>
public sealed record BuiltInPlugin(string Id, Action<IPluginRegistry> Register);
