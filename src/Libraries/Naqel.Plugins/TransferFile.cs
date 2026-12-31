namespace Naqel.Plugins;

/// <summary>
/// One file of a transfer, such as one file of a folder or of a torrent.
/// </summary>
/// <param name="Path">Where it belongs within the transfer, in the form <see cref="RelativePath"/> describes; empty for a
/// transfer of one file</param>
/// <param name="Name">Its name, to show</param>
/// <param name="Length">Its length in bytes, or <c>null</c> while unknown</param>
/// <param name="Transferred">The bytes of it moved so far</param>
/// <param name="Done">Whether all of it was moved</param>
/// <param name="Location">Where it ended up once done, such as a file path or a URL, as
/// <c>TransferResult.Location</c> says</param>
public sealed record TransferFile(string Path, string Name, long? Length, long Transferred, bool Done, string? Location = null)
{
    /// <summary>
    /// The parts it moves over connections of their own while it's being transferred, for showing each part's
    /// progress; empty when it isn't, or when its engine doesn't say.
    /// </summary>
    public IReadOnlyList<TransferPart> Parts { get; init; } = [];

    /// <summary>
    /// Whether it's done without being transferred, as there was one at its destination already that was to be left
    /// (<see cref="TransferWriteMode.Skip"/>, <see cref="TransferWriteMode.SkipUnchanged"/>). That one isn't the transfer's, so it stays when
    /// the transfer is removed with its files.
    /// </summary>
    public bool Skipped { get; init; }
}

/// <summary>
/// One part of a file being transferred, moved over a connection of its own.
/// </summary>
/// <param name="Start">Where in the file it starts</param>
/// <param name="Length">How many bytes it has, or <c>null</c> for the rest of a file of unknown length</param>
/// <param name="Transferred">The bytes of it moved so far</param>
/// <param name="State">Whether it waits, runs, retries or is done</param>
public sealed record TransferPart(long Start, long? Length, long Transferred, PartState State);
