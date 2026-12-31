using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// What a transfer's state means to the manager.
/// </summary>
internal static class TransferStatusExtensions
{
    /// <summary>Whether a transfer in this state holds a place among those that run at once.</summary>
    public static bool IsActive(this TransferStatus state) =>
        state is TransferStatus.Preparing or TransferStatus.Checking or TransferStatus.Transferring or TransferStatus.Saving or TransferStatus.AwaitingResponse;

    /// <summary>Whether a transfer in this state is running: its engine works on it, or shares what it has.</summary>
    public static bool IsRunning(this TransferStatus state) => state.IsActive() || state == TransferStatus.Seeding;

    /// <summary>Whether a transfer is done with all it has, whether or not it still shares it.</summary>
    public static bool IsCompleted(this TransferInfo transfer) =>
        transfer.State is TransferStatus.Completed or TransferStatus.Seeding || transfer.State == TransferStatus.Paused && transfer.Progress.ContentComplete;
}
