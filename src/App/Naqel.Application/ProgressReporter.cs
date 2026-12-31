using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// Publishes, a few times a second, the progress of the transfers that moved since the last time, and the facts of the engines
/// that changed, such as a speed; and keeps how fast the transfers go together.
/// </summary>
/// <param name="manager">Runs the transfers</param>
/// <param name="events">Where they're published</param>
/// <param name="speeds">Where their speed is kept</param>
/// <param name="time">The clock</param>
/// <param name="interval">How often</param>
internal sealed class ProgressReporter(TransferManager manager, EventHub events, SpeedHistory speeds, TimeProvider time, TimeSpan interval)
{
    private readonly Dictionary<string, TransferSnapshot> _progress = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<Fact>> _facts = new(StringComparer.Ordinal);
    private double _speed;

    /// <summary>Publishes them until it's cancelled.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(interval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (TakeProgress() is { Count: > 0 } moved)
                {
                    events.Publish(new TransfersProgressed { Time = time.GetUtcNow(), Transfers = moved });
                }
                if (TakeFacts() is { Count: > 0 } changed)
                {
                    events.Publish(new EnginesProgressed { Time = time.GetUtcNow(), Engines = changed });
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopping
        }
    }

    // The progress of the transfers that moved since this was last asked
    private List<TransferReport> TakeProgress()
    {
        var transfers = manager.Transfers;
        var moved = new List<TransferReport>();
        var speed = 0.0;
        foreach (var transfer in transfers)
        {
            speed += transfer.State is TransferStatus.Transferring or TransferStatus.Saving ? transfer.Progress.Rate : 0;
            if (_progress.TryGetValue(transfer.Id, out var before) && ReferenceEquals(before, transfer.Progress))
            {
                continue;
            }
            _progress[transfer.Id] = transfer.Progress;
            // A transfer just added has no progress yet; its TransferChanged said so
            if (before != null || !ReferenceEquals(transfer.Progress, TransferSnapshot.Empty))
            {
                moved.Add(new TransferReport(transfer.Id, transfer.Progress));
            }
        }
        // Every transfer is in it now, so there are more only where some are gone
        if (_progress.Count > transfers.Count)
        {
            var there = transfers.Select(transfer => transfer.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var gone in _progress.Keys.Where(id => !there.Contains(id)).ToList())
            {
                _progress.Remove(gone);
            }
        }
        // Also where none moved, as the one that did may be gone
        if (moved.Count > 0 || speed != _speed)
        {
            _speed = speed;
            speeds.Add(speed);
        }
        return moved;
    }

    // The facts of the engines whose facts changed since this was last asked
    private List<EngineFacts> TakeFacts()
    {
        var changed = new List<EngineFacts>();
        foreach (var engine in manager.Engines)
        {
            var facts = EngineOperations.FactsOf(engine);
            if (_facts.TryGetValue(engine.Name, out var before) && before.SequenceEqual(facts))
            {
                continue;
            }
            _facts[engine.Name] = facts;
            if (before != null || facts.Count > 0)
            {
                changed.Add(new EngineFacts(engine.Name, facts));
            }
        }
        return changed;
    }
}
