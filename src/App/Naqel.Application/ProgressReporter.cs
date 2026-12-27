using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// Publishes, a few times a second, the progress of the jobs that moved since the last time, and the facts of the engines
/// that changed, such as a speed; and keeps how fast the jobs go together.
/// </summary>
/// <param name="manager">Runs the jobs</param>
/// <param name="events">Where they're published</param>
/// <param name="speeds">Where their speed is kept</param>
/// <param name="time">The clock</param>
/// <param name="interval">How often</param>
internal sealed class ProgressReporter(JobManager manager, EventHub events, SpeedHistory speeds, TimeProvider time, TimeSpan interval)
{
    private readonly Dictionary<string, JobSnapshot> _progress = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<EngineFact>> _facts = new(StringComparer.Ordinal);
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
                    events.Publish(new JobsProgressed { Time = time.GetUtcNow(), Jobs = moved });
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

    // The progress of the jobs that moved since this was last asked
    private List<JobProgress> TakeProgress()
    {
        var jobs = manager.Jobs;
        var moved = new List<JobProgress>();
        var speed = 0.0;
        foreach (var job in jobs)
        {
            speed += job.State is JobState.Transferring or JobState.Saving ? job.Progress.Rate : 0;
            if (_progress.TryGetValue(job.Id, out var before) && ReferenceEquals(before, job.Progress))
            {
                continue;
            }
            _progress[job.Id] = job.Progress;
            // A job just added has no progress yet; its JobChanged said so
            if (before != null || !ReferenceEquals(job.Progress, JobSnapshot.Empty))
            {
                moved.Add(new JobProgress(job.Id, job.Progress));
            }
        }
        // Every job is in it now, so there are more only where some are gone
        if (_progress.Count > jobs.Count)
        {
            var there = jobs.Select(job => job.Id).ToHashSet(StringComparer.Ordinal);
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
