namespace Naqel.Manager;

/// <summary>
/// Where the manager keeps its transfers and the engines' state for them, so they survive a restart.
/// </summary>
/// <remarks>
/// The manager saves a transfer when its state, limits, labels or data change, not on every bit of progress. Calls can
/// come from several threads at once.
/// </remarks>
public interface ITransferStore
{
    /// <summary>
    /// Every transfer kept, in the order they were added.
    /// </summary>
    Task<IReadOnlyList<StoredTransfer>> LoadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Keeps new transfers, in their order after those there: all of them, or none when it fails.
    /// </summary>
    Task AddAsync(IReadOnlyCollection<StoredTransfer> transfers, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps transfers, replacing what was kept for each before, in one step: all of them, or none when it fails.
    /// </summary>
    Task SaveAsync(IReadOnlyCollection<StoredTransfer> transfers, CancellationToken cancellationToken);

    /// <summary>
    /// Forgets transfers and the engines' state for them, in one step.
    /// </summary>
    Task DeleteAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken);

    /// <summary>
    /// Forgets all the engine's state for a transfer, but not the transfer.
    /// </summary>
    Task ClearEngineStateAsync(string transferId, CancellationToken cancellationToken);

    /// <summary>
    /// The engine's value under <paramref name="key"/> for a transfer, or <c>null</c>.
    /// </summary>
    Task<string?> GetEngineStateAsync(string transferId, string key, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps the engine's value under <paramref name="key"/> for a transfer, or deletes it when it's <c>null</c>.
    /// </summary>
    Task SetEngineStateAsync(string transferId, string key, string? value, CancellationToken cancellationToken);
}
