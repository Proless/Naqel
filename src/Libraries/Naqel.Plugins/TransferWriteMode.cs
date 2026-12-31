using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// What a transfer does with a file that's at its destination already.
/// </summary>
/// <remarks>
/// A link's server says what it does with one, as nothing tells what's there. An engine that needs the file itself, as BitTorrent does to
/// share it, fails where one is to be skipped, and replaces one it can't compare.
/// </remarks>
public enum TransferWriteMode
{
    /// <summary>Keep both, giving the new file another name, such as <c>a (1).txt</c>.</summary>
    KeepBoth,

    /// <summary>Replace it.</summary>
    Overwrite,

    /// <summary>Fail with <see cref="TransferErrorKind.AlreadyExists"/>.</summary>
    Fail,

    /// <summary>Leave it, whatever is in it, and go on with the transfer's other files.</summary>
    Skip,

    /// <summary>
    /// Leave it where it's as large as the file at the source and was last changed at the same time, or, in a storage that doesn't
    /// keep a file's time (<see cref="StorageCapabilities.KeepsModified"/>), not before it; otherwise replace it, also where
    /// that's unknown.
    /// </summary>
    SkipUnchanged
}
