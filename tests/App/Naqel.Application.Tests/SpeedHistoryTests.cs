using Naqel.Contracts;
using Naqel.Manager.Tests.Fakes;

namespace Naqel.Application.Tests;

public sealed class SpeedHistoryTests
{
    private readonly ManualTime _time = new();
    private readonly SpeedHistory _history;

    public SpeedHistoryTests() => _history = new SpeedHistory(_time);

    [Fact]
    public void Speeds_are_kept_every_two_seconds_and_the_last_one_is_as_new_as_can_be()
    {
        var start = _time.GetUtcNow();
        for (var report = 0; report < 9; report++)
        {
            _history.Add(report);
            _time.Advance(TimeSpan.FromMilliseconds(500));
        }

        Assert.Equal([new SpeedSample(start, 3), new SpeedSample(start.AddSeconds(2), 7), new SpeedSample(start.AddSeconds(4), 8)], _history.Samples);
    }

    [Fact]
    public void Only_the_last_five_minutes_are_kept()
    {
        for (var second = 0; second < 600; second += 2)
        {
            _history.Add(second);
            _time.Advance(TimeSpan.FromSeconds(2));
        }

        Assert.Equal(150, _history.Samples.Count);
        Assert.Equal((300, 598), (_history.Samples[0].BytesPerSecond, _history.Samples[^1].BytesPerSecond));
        _time.Advance(TimeSpan.FromMinutes(6));
        Assert.Empty(_history.Samples);
    }
}
