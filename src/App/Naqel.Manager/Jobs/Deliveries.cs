using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// What's on its way now from the folders jobs' engines work in to where the jobs go, which keeps to each job's own limits, also
/// as they change.
/// </summary>
/// <param name="limitsOf">Says the limits a job has now</param>
/// <param name="connections">Says how many connections a transfer of Naqel's own has, for a job that doesn't</param>
internal sealed class Deliveries(Func<string, JobLimits> limitsOf, Func<int> connections)
{
    private readonly Lock _lock = new();
    private readonly List<(string JobId, TransferOperation Operation)> _running = [];

    /// <summary>Has a transfer of a job's keep to its limits until what this returns is disposed of.</summary>
    public IDisposable Add(string jobId, TransferOperation operation)
    {
        var delivery = (jobId, operation);
        lock (_lock)
        {
            _running.Add(delivery);
            Apply(operation, limitsOf(jobId));
        }
        return new Delivery(this, delivery);
    }

    /// <summary>Has a job's running transfers keep to the limits it has now.</summary>
    public void Update(string jobId)
    {
        lock (_lock)
        {
            foreach (var (_, operation) in _running.Where(delivery => delivery.JobId == jobId))
            {
                Apply(operation, limitsOf(jobId));
            }
        }
    }

    private void Apply(TransferOperation operation, JobLimits limits)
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
