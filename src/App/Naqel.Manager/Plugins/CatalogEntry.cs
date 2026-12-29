namespace Naqel.Manager;

/// <summary>
/// A plugin a catalog source offers.
/// </summary>
/// <param name="Id">Its package id, which is also the plugin's id</param>
/// <param name="Version">Its newest version this Naqel supports, or its newest when none is</param>
/// <param name="Title">Its name, to show</param>
/// <param name="Description">What it does, to show</param>
/// <param name="Authors">Who made it</param>
/// <param name="Category">What it's mostly for, one of <see cref="Naqel.Plugins.PluginCategories"/>, as its package's tags say, or <c>null</c></param>
/// <param name="Source">The source it's from</param>
/// <param name="Compatible">Whether it's built for plugin contracts this Naqel supports, as its package's tags say</param>
public sealed record CatalogEntry(string Id, string Version, string Title, string? Description, string? Authors, string? Category, string Source, bool Compatible)
{
    /// <summary>The accounts on nuget.org that own it, or none from another source, which can't be trusted to say.</summary>
    public IReadOnlyList<string> Owners { get; init; } = [];

    /// <summary>Whether nuget.org keeps the start of its id for its owners alone.</summary>
    public bool Verified { get; init; }

    /// <summary>Whether it's from the folder of plugins that come with Naqel.</summary>
    public bool ComesWithNaqel { get; init; }

    /// <summary>Whether it's from nuget.org.</summary>
    public bool FromNuGetOrg { get; init; }

    /// <summary>Its home page on the web, or <c>null</c>.</summary>
    public Uri? HomePage { get; init; }

    /// <summary>The licence it's under, such as <c>MIT</c>, or <c>null</c> where the source doesn't say.</summary>
    public string? License { get; init; }

    /// <summary>Where its licence can be read, or <c>null</c>.</summary>
    public Uri? LicensePage { get; init; }

    /// <summary>
    /// Who it's from, as a name each to remember: its owners on nuget.org, or another source itself, which the user chose; none
    /// where nuget.org doesn't say.
    /// </summary>
    public IReadOnlyList<string> Publishers => PublishersOf(Source, FromNuGetOrg, Owners);

    internal static IReadOnlyList<string> PublishersOf(string source, bool fromNuGetOrg, IReadOnlyList<string> owners) =>
        fromNuGetOrg ? [.. owners.Select(owner => $"nuget.org/{owner.ToLowerInvariant()}")] : [source];
}

/// <summary>
/// What a search of the catalog found.
/// </summary>
/// <param name="Entries">The plugins, those of the first source first</param>
/// <param name="Unreachable">The sources that couldn't be searched</param>
public sealed record CatalogSearch(IReadOnlyList<CatalogEntry> Entries, IReadOnlyList<string> Unreachable);

/// <summary>
/// A plugin the catalog installed.
/// </summary>
/// <param name="Manifest">Its manifest</param>
/// <param name="Publishers">Who it's from (<see cref="CatalogEntry.Publishers"/>)</param>
public sealed record InstalledPackage(Naqel.Plugins.PluginManifest Manifest, IReadOnlyList<string> Publishers);
