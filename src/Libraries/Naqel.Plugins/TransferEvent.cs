namespace Naqel.Plugins;

/// <summary>
/// Something that happened to a transfer.
/// </summary>
/// <param name="Kind">What happened</param>
/// <param name="Transfer">The transfer right after it happened</param>
/// <param name="Time">When it happened</param>
public sealed record TransferEvent(TransferEventKind Kind, TransferInfo Transfer, DateTimeOffset Time)
{
    /// <summary>
    /// The state the transfer had before, for events that change it.
    /// </summary>
    public TransferStatus? PreviousState { get; init; }
}
