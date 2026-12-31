using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The manager's transfers, and the lock that guards them. Every part of the manager looks at them and changes them only under it
/// (<see cref="UnderLockAsync(Func{Task}, CancellationToken)"/>); anyone else gets them as they were when it was last let go,
/// or an event was last emitted (<see cref="Published"/>).
/// </summary>
/// <param name="store">Where the transfers are kept</param>
/// <param name="time">The clock</param>
/// <param name="shutdown">Cancelled as the manager stops, which is all that stops keeping a change once it's begun</param>
// The lock isn't disposed of: a command that comes after the manager stopped is refused under it, and it holds nothing the
// collector doesn't free
#pragma warning disable CA1001
internal sealed class TransferTable(ITransferStore store, TimeProvider time, CancellationToken shutdown)
#pragma warning restore CA1001
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile TransferInfo[] _published = [];
    private Together? _together;
    private bool _open;
    private bool _closed;

    /// <summary>The transfers, in the order they were added; only under the lock.</summary>
    public List<ManagedTransfer> All { get; } = [];

    /// <summary>The transfers as they were when the lock was last let go or an event was last emitted, from any thread.</summary>
    public IReadOnlyList<TransferInfo> Published => _published;

    /// <summary>Cancelled as the manager stops.</summary>
    public CancellationToken Shutdown => shutdown;

    /// <summary>What time it is.</summary>
    public DateTimeOffset Now => time.GetUtcNow();

    /// <summary>What happened to a transfer, as it happens, under the lock; <see cref="Published"/> has it already.</summary>
    public event Action<TransferEvent>? Emitted;

    /// <summary>The transfer with <paramref name="transferId"/> as <see cref="Published"/> has it, or <c>null</c>.</summary>
    public TransferInfo? Find(string transferId) => Array.Find(_published, transfer => transfer.Id == transferId);

    /// <summary>
    /// Does something with the transfers while nobody else does. It mustn't ask for the lock again, nor wait for anything that
    /// does.
    /// </summary>
    /// <param name="action">What to do</param>
    /// <param name="cancellationToken">Stops waiting for the lock, but not what's done under it</param>
    public async Task<T> UnderLockAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            Publish();
            _lock.Release();
        }
    }

    private void Publish() => _published = [.. All.Select(transfer => transfer.Info)];

    /// <inheritdoc cref="UnderLockAsync{T}(Func{Task{T}}, CancellationToken)"/>
    public Task UnderLockAsync(Func<Task> action, CancellationToken cancellationToken) => UnderLockAsync(async () =>
    {
        await action().ConfigureAwait(false);
        return true;
    }, cancellationToken);

    /// <summary>
    /// Does something as <see cref="UnderLockAsync{T}(Func{Task{T}}, CancellationToken)"/> does, once the manager has started
    /// and until it stops.
    /// </summary>
    /// <exception cref="InvalidOperationException">The manager hasn't started</exception>
    /// <exception cref="ObjectDisposedException">The manager stopped</exception>
    public Task<T> WhileRunningAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken) => UnderLockAsync(() =>
    {
        ThrowIfClosed();
        return _open ? action() : throw new InvalidOperationException("Start the manager first");
    }, cancellationToken);

    /// <inheritdoc cref="WhileRunningAsync{T}(Func{Task{T}}, CancellationToken)"/>
    public Task WhileRunningAsync(Func<Task> action, CancellationToken cancellationToken) => WhileRunningAsync(async () =>
    {
        await action().ConfigureAwait(false);
        return true;
    }, cancellationToken);

    /// <summary>
    /// Has the manager start with <paramref name="start"/>, once, after which it runs.
    /// </summary>
    /// <exception cref="InvalidOperationException">It started already</exception>
    /// <exception cref="ObjectDisposedException">It stopped</exception>
    public Task OpenAsync(Func<Task> start, CancellationToken cancellationToken) => UnderLockAsync(async () =>
    {
        ThrowIfClosed();
        if (_open)
        {
            throw new InvalidOperationException("The manager already started");
        }
        await start().ConfigureAwait(false);
        _open = true;
    }, cancellationToken);

    /// <summary>
    /// Has the manager stop taking commands, for good.
    /// </summary>
    /// <returns>Whether it still did</returns>
    public Task<bool> CloseAsync() => UnderLockAsync(() =>
    {
        var before = _closed;
        _closed = true;
        return Task.FromResult(!before);
    }, CancellationToken.None);

    private void ThrowIfClosed() => ObjectDisposedException.ThrowIf(_closed, typeof(TransferManager));

    /// <summary>Changes a transfer, keeps it, and emits the event; only under the lock.</summary>
    public async Task ChangeAsync(ManagedTransfer transfer, TransferInfo changed, TransferEventKind kind)
    {
        var previous = transfer.Info.State;
        transfer.Info = changed;
        await SaveAsync(transfer).ConfigureAwait(false);
        Emit(kind, transfer, previous);
    }

    /// <summary>Changes a transfer where its state stays as it is, keeps it, and emits the event; only under the lock.</summary>
    public async Task ChangeDataAsync(ManagedTransfer transfer, TransferInfo changed)
    {
        transfer.Info = changed;
        await SaveAsync(transfer).ConfigureAwait(false);
        Emit(TransferEventKind.DataChanged, transfer);
    }

    /// <summary>Keeps a transfer as it is now; only under the lock.</summary>
    public Task SaveAsync(ManagedTransfer transfer)
    {
        if (_together is { } together)
        {
            together.Changed.Add(transfer);
            return Task.CompletedTask;
        }
        return store.SaveAsync([transfer.Stored], shutdown);
    }

    /// <summary>Forgets a transfer that <see cref="All"/> no longer has, and emits that it's gone; only under the lock.</summary>
    public async Task ForgetAsync(ManagedTransfer transfer)
    {
        if (_together is { } together)
        {
            together.Changed.Remove(transfer);
            together.Removed.Add(transfer.Info.Id);
        }
        else
        {
            await store.DeleteAsync([transfer.Info.Id], shutdown).ConfigureAwait(false);
        }
        Emit(TransferEventKind.Removed, transfer);
    }

    /// <summary>Emits what happened to a transfer; only under the lock, so the events are in order.</summary>
    public void Emit(TransferEventKind kind, ManagedTransfer transfer, TransferStatus? previous = null)
    {
        var happened = new TransferEvent(kind, transfer.Info, Now) { PreviousState = previous };
        if (_together is { } together)
        {
            together.Events.Add(happened);
        }
        else
        {
            // First, as whoever is told may look at the transfers at once, such as for whether another has the file of one removed
            Publish();
            Emitted?.Invoke(happened);
        }
    }

    /// <summary>
    /// Makes changes to several transfers that are kept in one step once all are made, as keeping each by itself waits for the disk
    /// each time, and only then emits what happened; only under the lock.
    /// </summary>
    public async Task TogetherAsync(Func<Task> change)
    {
        var together = _together = new Together([], [], []);
        try
        {
            await change().ConfigureAwait(false);
        }
        finally
        {
            _together = null;
            if (together.Changed.Count > 0)
            {
                await store.SaveAsync([.. together.Changed.Select(transfer => transfer.Stored)], shutdown).ConfigureAwait(false);
            }
            if (together.Removed.Count > 0)
            {
                await store.DeleteAsync(together.Removed, shutdown).ConfigureAwait(false);
            }
            Publish();
            together.Events.ForEach(happened => Emitted?.Invoke(happened));
        }
    }

    // What changes made together leave to do at their end
    private sealed record Together(HashSet<ManagedTransfer> Changed, List<string> Removed, List<TransferEvent> Events);
}
