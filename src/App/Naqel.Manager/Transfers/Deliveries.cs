using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The files on their way now from the folders engines work in to where their transfers go, which keep to each transfer's own
/// limits, also as they change.
/// </summary>
/// <param name="limitsOf">Says the limits a transfer has now</param>
/// <param name="connections">Says how many connections Naqel's own engine uses, for a transfer that doesn't</param>
internal sealed class Deliveries(Func<string, TransferLimits> limitsOf, Func<int> connections)
{
    private readonly Lock _lock = new();
    private readonly List<(string TransferId, TransferOperation Operation)> _running = [];

    /// <summary>Has the moving of a transfer's file keep to its limits until what this returns is disposed of.</summary>
    public IDisposable Add(string transferId, TransferOperation operation)
    {
        var delivery = (transferId, operation);
        lock (_lock)
        {
            _running.Add(delivery);
            Apply(operation, limitsOf(transferId));
        }
        return new Delivery(this, delivery);
    }

    /// <summary>Has a transfer's files on their way keep to the limits it has now.</summary>
    public void Update(string transferId)
    {
        lock (_lock)
        {
            foreach (var (_, operation) in _running.Where(delivery => delivery.TransferId == transferId))
            {
                Apply(operation, limitsOf(transferId));
            }
        }
    }

    private void Apply(TransferOperation operation, TransferLimits limits)
    {
        operation.SetMaxBytesPerSecond(limits.MaxBytesPerSecond);
        operation.SetMaxConnections(limits.MaxConnections ?? connections());
    }

    private sealed class Delivery(Deliveries deliveries, (string, TransferOperation) delivery) : IDisposable
    {
        public void Dispose()
        {
            lock (deliveries._lock)
            {
                deliveries._running.Remove(delivery);
            }
        }
    }
}
