namespace Naqel.Plugins;

/// <summary>
/// What happened to a transfer.
/// </summary>
public enum TransferEventKind
{
    /// <summary>The transfer was added.</summary>
    Added,

    /// <summary>The transfer left the queue and its engine started it, the first time or again after a pause.</summary>
    Started,

    /// <summary>The transfer's state changed, such as to <see cref="TransferStatus.Paused"/> or <see cref="TransferStatus.AwaitingResponse"/>.</summary>
    StateChanged,

    /// <summary>The transfer's content is complete.</summary>
    Completed,

    /// <summary>The transfer failed.</summary>
    Failed,

    /// <summary>The transfer was removed.</summary>
    Removed,

    /// <summary>The transfer's labels or data changed.</summary>
    DataChanged
}
