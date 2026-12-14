namespace Naqel.Manager;

/// <summary>
/// A plugin a catalog source offers.
/// </summary>
/// <param name="Id">Its package id, which is also the plugin's id</param>
/// <param name="Version">Its newest version this Naqel supports, or its newest when none is</param>
/// <param name="Title">Its name, to show</param>
/// <param name="Description">What it does, to show</param>
/// <param name="Authors">Who made it</param>
/// <param name="Source">The source it's from</param>
/// <param name="Compatible">Whether it's built for plugin contracts this Naqel supports, as its package's tags say</param>
public sealed record CatalogEntry(string Id, string Version, string Title, string? Description, string? Authors, string Source, bool Compatible);
