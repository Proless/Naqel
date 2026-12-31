namespace Naqel.Storage;

/// <summary>
/// What a storage's paths and items are like.
/// </summary>
public sealed record StorageCapabilities
{
    /// <summary>
    /// Paths match whatever their case, as on Windows and most cloud drives.
    /// </summary>
    public bool IgnoresCase { get; init; }

    /// <summary>
    /// Items have ids of their own (<see cref="StorageItem.Id"/>), which stay the same when they move.
    /// </summary>
    public bool Ids { get; init; }

    /// <summary>
    /// Two items in one folder can have the same name, as in Google Drive, so a path doesn't always name one item; their
    /// ids tell them apart.
    /// </summary>
    public bool DuplicateNames { get; init; }

    /// <summary>
    /// A file written to it gets the time its source was last changed (<see cref="SourceInfo.LastModified"/>), where that's known, so
    /// one with the same size and time as its source is the same file. A server can still refuse to set it.
    /// </summary>
    public bool KeepsModified { get; init; }
}
