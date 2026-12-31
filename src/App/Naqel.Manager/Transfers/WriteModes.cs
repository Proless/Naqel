using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// What a transfer's write mode is to the storage it writes to.
/// </summary>
internal static class WriteModes
{
    // A server's times are often in whole seconds, and FAT's in every second one
    private static readonly TimeSpan SameTime = TimeSpan.FromSeconds(2);

    /// <summary>
    /// What the storage does with a file that's there. One to be skipped is found before anything is written, so it's only there
    /// then if it came meanwhile.
    /// </summary>
    public static WriteMode ForStorage(this TransferWriteMode mode) => mode switch
    {
        TransferWriteMode.KeepBoth => WriteMode.KeepBoth,
        TransferWriteMode.Fail or TransferWriteMode.Skip => WriteMode.Fail,
        _ => WriteMode.Overwrite
    };

    /// <summary>Whether a file that's there may be left as it is.</summary>
    public static bool Skips(this TransferWriteMode mode) => mode is TransferWriteMode.Skip or TransferWriteMode.SkipUnchanged;

    /// <summary>Whether a file at the destination is the one at the source, as far as size and time tell.</summary>
    /// <param name="there">The one at the destination</param>
    /// <param name="source">The one at the source</param>
    /// <param name="keepsModified">Whether a file there has the time of its source, rather than when it was written</param>
    public static bool IsUnchanged(StorageItem there, SourceInfo source, bool keepsModified) =>
        there.Size is { } size && size == source.Length && there.Modified is { } written && source.LastModified is { } changed &&
        (keepsModified ? (written - changed).Duration() <= SameTime : written >= changed);
}
