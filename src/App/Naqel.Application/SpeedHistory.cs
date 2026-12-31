using Naqel.Contracts;

namespace Naqel.Application;

/// <summary>
/// How fast all transfers together went over the last minutes, kept in memory only. It's written with the progress reports, so
/// while nothing moves there's nothing to do.
/// </summary>
/// <param name="time">The clock</param>
internal sealed class SpeedHistory(TimeProvider time)
{
    /// <summary>How far back it goes.</summary>
    internal static readonly TimeSpan Length = TimeSpan.FromMinutes(5);

    /// <summary>The time between two samples, however often the progress is reported.</summary>
    internal static readonly TimeSpan Spacing = TimeSpan.FromSeconds(2);

    private readonly Lock _lock = new();
    private readonly List<SpeedSample> _samples = [];

    /// <summary>The samples of the last minutes, the oldest first.</summary>
    public IReadOnlyList<SpeedSample> Samples
    {
        get
        {
            lock (_lock)
            {
                Trim();
                return [.. _samples];
            }
        }
    }

    /// <summary>Takes in how fast the transfers go now.</summary>
    public void Add(double bytesPerSecond)
    {
        lock (_lock)
        {
            Trim();
            var now = time.GetUtcNow();
            // Within the spacing the last sample takes the new speed, so the one left when all stops says so
            if (_samples.Count > 0 && now - _samples[^1].Time < Spacing)
            {
                _samples[^1] = _samples[^1] with { BytesPerSecond = bytesPerSecond };
            }
            else
            {
                _samples.Add(new SpeedSample(now, bytesPerSecond));
            }
        }
    }

    private void Trim()
    {
        var from = time.GetUtcNow() - Length;
        _samples.RemoveAll(sample => sample.Time < from);
    }
}
