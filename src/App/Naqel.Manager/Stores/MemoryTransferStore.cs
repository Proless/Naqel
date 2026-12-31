namespace Naqel.Manager;

/// <summary>
/// A transfer store in memory: transfers survive a new manager in the same process, but not the process. For tests, and for
/// hosts that don't keep transfers.
/// </summary>
public sealed class MemoryTransferStore : ITransferStore
{
    private readonly Lock _lock = new();
    private readonly List<StoredTransfer> _transfers = [];
    private readonly Dictionary<(string TransferId, string Key), string> _state = [];

    /// <inheritdoc />
    public Task<IReadOnlyList<StoredTransfer>> LoadAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<StoredTransfer>>([.. _transfers]);
        }
    }

    /// <inheritdoc />
    public Task AddAsync(IReadOnlyCollection<StoredTransfer> transfers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transfers);
        lock (_lock)
        {
            _transfers.AddRange(transfers);
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SaveAsync(IReadOnlyCollection<StoredTransfer> transfers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transfers);
        lock (_lock)
        {
            foreach (var transfer in transfers)
            {
                var index = _transfers.FindIndex(kept => kept.Transfer.Id == transfer.Transfer.Id);
                if (index >= 0)
                {
                    _transfers[index] = transfer;
                }
                else
                {
                    _transfers.Add(transfer);
                }
            }
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeleteAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transferIds);
        lock (_lock)
        {
            _transfers.RemoveAll(kept => transferIds.Contains(kept.Transfer.Id));
            foreach (var key in _state.Keys.Where(key => transferIds.Contains(key.TransferId)).ToList())
            {
                _state.Remove(key);
            }
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ClearEngineStateAsync(string transferId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            foreach (var key in _state.Keys.Where(key => key.TransferId == transferId).ToList())
            {
                _state.Remove(key);
            }
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<string?> GetEngineStateAsync(string transferId, string key, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(_state.GetValueOrDefault((transferId, key)));
        }
    }

    /// <inheritdoc />
    public Task SetEngineStateAsync(string transferId, string key, string? value, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (value == null)
            {
                _state.Remove((transferId, key));
            }
            else
            {
                _state[(transferId, key)] = value;
            }
        }
        return Task.CompletedTask;
    }
}
