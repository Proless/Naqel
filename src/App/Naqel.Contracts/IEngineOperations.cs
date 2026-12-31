using Naqel.Plugins;

namespace Naqel.Contracts;

/// <summary>
/// The engines that run transfers: Naqel's own, and those plugins bring, in the order they were added.
/// </summary>
public interface IEngineOperations
{
    /// <summary>
    /// The engines there are now: those of plugins first, Naqel's own last.
    /// </summary>
    Task<IReadOnlyList<EngineInfo>> ListAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// An engine, as a UI shows it.
/// </summary>
/// <param name="Name">Its stable name, which each of its transfers has as <see cref="TransferInfo.Engine"/>, such as <c>bittorrent</c></param>
/// <param name="Title">Its name, to show, such as <c>BitTorrent</c></param>
public sealed record EngineInfo(string Name, string Title)
{
    /// <summary>What it can do with its transfers, such as pausing them or seeding.</summary>
    public EngineCapabilities Capabilities { get; init; } = new();

    /// <summary>The id of the plugin it comes from, or <c>null</c> for Naqel's own.</summary>
    public string? PluginId { get; init; }

    /// <summary>What it has to say about itself now, such as its port.</summary>
    public IReadOnlyList<Fact> Facts { get; init; } = [];
}

/// <summary>
/// An engine's facts as they are now.
/// </summary>
/// <param name="Name">The engine's name</param>
/// <param name="Facts">What it has to say about itself</param>
public sealed record EngineFacts(string Name, IReadOnlyList<Fact> Facts);
