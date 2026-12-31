namespace Naqel.Plugins;

/// <summary>
/// Where a transfer stands. An engine reports the states that describe its work; the manager adds
/// <see cref="Queued"/>, which no engine reports.
/// </summary>
public enum TransferStatus
{
    /// <summary>
    /// Waiting for its turn; the manager starts it when fewer transfers run than it allows, and not before the time it was
    /// asked to come back at, if any (<see cref="TransferInfo.WaitsUntil"/>), nor while what holds its location is missing
    /// (<see cref="TransferInfo.Error"/>).
    /// </summary>
    Queued,

    /// <summary>Finding out what to transfer, such as resolving a link into files or getting a torrent's metadata.</summary>
    Preparing,

    /// <summary>Checking data that's there, such as a torrent's pieces after a restart, or a file just saved.</summary>
    Checking,

    /// <summary>Moving bytes.</summary>
    Transferring,

    /// <summary>Waiting for the user to respond to a prompt, such as for a password or a choice.</summary>
    AwaitingResponse,

    /// <summary>Stopped by the user; it continues where it stopped when resumed.</summary>
    Paused,

    /// <summary>Complete, and still uploading to others, such as a torrent that seeds.</summary>
    Seeding,

    /// <summary>Done.</summary>
    Completed,

    /// <summary>Stopped by an error, which the transfer's error describes; it can be resumed to try again.</summary>
    Failed,

    /// <summary>
    /// All of its content is on this computer, in the folder its engine works in, from where it's put where the transfer goes
    /// (<see cref="ITransferFiles.SaveAsync(string, string, string, IProgress{TransferProgress}, CancellationToken)"/>).
    /// </summary>
    Saving
}
