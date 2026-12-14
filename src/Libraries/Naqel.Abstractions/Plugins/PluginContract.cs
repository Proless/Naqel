using System.Diagnostics.CodeAnalysis;

namespace Naqel.Plugins;

/// <summary>
/// The version of the plugin contracts, which is <c>Naqel.Abstractions</c>' own, and which plugins it supports. A
/// plugin's manifest names the version it was built against (<see cref="PluginManifest.AbstractionsVersion"/>), the
/// oldest it needs; <c>build/Naqel.Abstractions.targets</c> writes it there. The version follows semantic versioning: a
/// change that would break plugins raises the major version, an addition the minor one.
/// </summary>
public static class PluginContract
{
    /// <summary>
    /// The version of the contracts in this assembly, as major, minor and patch.
    /// </summary>
    public static Version Version { get; } = Normalize(typeof(PluginContract).Assembly.GetName().Version!);

    /// <summary>
    /// Whether a plugin built against <paramref name="builtAgainst"/> runs with these contracts: one of the same major
    /// version, and no newer, as it may use what a newer one added.
    /// </summary>
    /// <param name="builtAgainst">The version of <c>Naqel.Abstractions</c> the plugin was built against, such as <c>1.2.0</c>;
    /// a prerelease label or build metadata, such as <c>-preview</c>, doesn't count</param>
    public static bool Supports(string? builtAgainst) => Supports(builtAgainst, Version);

    /// <summary>
    /// Whether a plugin built against <paramref name="builtAgainst"/> runs with contracts of version
    /// <paramref name="contracts"/>: one of the same major version, and no newer.
    /// </summary>
    /// <param name="builtAgainst">The version of <c>Naqel.Abstractions</c> the plugin was built against</param>
    /// <param name="contracts">The version of the contracts it would run with</param>
    public static bool Supports(string? builtAgainst, Version contracts)
    {
        ArgumentNullException.ThrowIfNull(contracts);
        return TryParse(builtAgainst, out var version) && version.Major == contracts.Major && version <= Normalize(contracts);
    }

    /// <summary>
    /// Reads a version such as <c>1.2.0</c> or <c>1.2.0-preview</c> as major, minor and patch.
    /// </summary>
    /// <param name="text">The version</param>
    /// <param name="version">Its major, minor and patch, or <c>null</c></param>
    /// <returns>Whether it's a version</returns>
    public static bool TryParse(string? text, [NotNullWhen(true)] out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        var core = text.Split('-', '+')[0];
        if (!System.Version.TryParse(core, out var parsed) || core.Split('.').Length > 3)
        {
            return false;
        }
        version = Normalize(parsed);
        return true;
    }

    private static Version Normalize(Version version) => new(version.Major, Math.Max(version.Minor, 0), Math.Max(version.Build, 0));
}
