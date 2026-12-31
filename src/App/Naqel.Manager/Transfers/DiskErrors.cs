using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// What transfers say when there isn't room for them on the disk they save to. The UIs word it themselves, by its key, and its
/// sizes, which are in bytes, as they do others.
/// </summary>
public static class DiskErrors
{
    /// <summary>The key of the message of a transfer that waits for room, whatever engine runs it, as Naqel's own words have it.</summary>
    public const string FullKey = "naqel.disk.full";

    /// <summary>Its English, with how much the transfer <c>needed</c> and how much was <c>available</c>.</summary>
    public const string Full = "Waiting for disk space: {needed} needed, {available} available";

    /// <summary>The key of the message of a transfer that needs more than there can ever be.</summary>
    public const string TooLargeKey = "naqel.disk.tooLarge";

    /// <summary>Its English, with how much the transfer <c>needed</c> and how much there can be at <c>most</c>.</summary>
    public const string TooLarge = "Not enough disk space: {needed} needed, {most} at most";

    internal static TransferError FullFor(long needed, long available) => WorkFolderErrors.ErrorFor(FullKey, Full, isTransient: true, (WorkFolderErrors.NeededArgument, needed), ("available", available));

    internal static TransferError TooLargeFor(long needed, long most) => WorkFolderErrors.ErrorFor(TooLargeKey, TooLarge, isTransient: false, (WorkFolderErrors.NeededArgument, needed), ("most", most));
}
