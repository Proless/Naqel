namespace Naqel.Plugins;

/// <summary>
/// What an engine can do with its transfers, so the manager and the UI offer only that.
/// </summary>
public sealed record EngineCapabilities
{
    /// <summary>Transfers can be paused and resumed, continuing where they stopped.</summary>
    public bool Pause { get; init; }

    /// <summary>Transfers can change their own limits, also while they run.</summary>
    public bool TransferLimits { get; init; }

    /// <summary>All transfers together can be limited, also while they run.</summary>
    public bool EngineLimits { get; init; }

    /// <summary>Removing a transfer can also delete what it transferred.</summary>
    public bool DeleteData { get; init; }

    /// <summary>Transfers can keep uploading after their content is complete, such as torrents that seed.</summary>
    public bool Seeding { get; init; }

    /// <summary>
    /// The user can choose the engine for a link it doesn't take by itself (<see cref="ITransferEngine.CanHandle"/>), such
    /// as a video engine for a page of a site it doesn't list; it tries the link, and the transfer fails when it can't.
    /// </summary>
    public bool AcceptsAnyLink { get; init; }

    /// <summary>
    /// Its transfers show what they're doing as views of their own (<see cref="IEngineTransfer.GetViewAsync"/>), such as a
    /// torrent's peers and trackers, which the UIs ask for again and again while they show them.
    /// </summary>
    public bool TransferViews { get; init; }
}
