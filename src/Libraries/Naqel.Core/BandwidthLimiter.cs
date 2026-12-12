using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel;

/// <summary>
/// Limits the average rate of one or more transfers. Share an instance between transfers to limit their combined rate.
/// </summary>
/// <remarks>
/// A token bucket: up to a tenth of a second's worth of bytes can pass at once, and every byte beyond that waits for
/// its share of time. Callers that go over the limit wait in turn, so parallel parts share the rate fairly. The rate
/// can change at any time, such as from a speed setting in an app: reads already waiting wait only for what's left of
/// their share at the new rate, or not at all once there's no limit.
/// </remarks>
public sealed class BandwidthLimiter
{
    // Below this, waiting costs more than it saves: the debt carries over to the next call instead
    private const double MinWaitSeconds = 0.001;

    private readonly object _lock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _bytesPerSecond;
    private double _burst;
    private double _tokens;
    private TimeSpan _lastRefill;
    // Completed, and replaced, each time the rate changes, so reads waiting at the old rate wake and wait again
    private TaskCompletionSource<bool> _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Creates a limiter.
    /// </summary>
    /// <param name="bytesPerSecond">The highest average rate, or 0 for no limit</param>
    public BandwidthLimiter(long bytesPerSecond)
    {
        BytesPerSecond = bytesPerSecond;
        _tokens = _burst;
    }

    /// <summary>
    /// The highest average rate in bytes per second, or 0 for no limit. Setting it takes effect at once: reads
    /// waiting at the old rate wait for what's left of their share at the new one, or not at all with no limit.
    /// </summary>
    public long BytesPerSecond
    {
        get => Interlocked.Read(ref _bytesPerSecond);
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value, nameof(BytesPerSecond));
            TaskCompletionSource<bool> changed;
            lock (_lock)
            {
                Refill(_clock.Elapsed);
                _bytesPerSecond = value;
                _burst = Math.Max(1, value / 10.0);
                // With no limit, what was owed at the old rate is let go, so it can't hold up a limit set later
                _tokens = value == 0 ? _burst : Math.Min(_tokens, _burst);
                changed = _changed;
                _changed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            changed.TrySetResult(true);
        }
    }

    /// <summary>
    /// Waits until <paramref name="bytes"/> may pass under the limit.
    /// </summary>
    public Task WaitAsync(long bytes, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        double waitSeconds;
        long rate;
        TimeSpan now;
        Task changed;
        lock (_lock)
        {
            if (_bytesPerSecond == 0)
            {
                return Task.CompletedTask;
            }
            now = _clock.Elapsed;
            Refill(now);
            _tokens -= bytes;
            waitSeconds = _tokens < 0 ? -_tokens / _bytesPerSecond : 0;
            rate = _bytesPerSecond;
            changed = _changed.Task;
        }

        return waitSeconds >= MinWaitSeconds
            ? WaitOutAsync(now + TimeSpan.FromSeconds(waitSeconds), rate, changed, cancellationToken)
            : Task.CompletedTask;
    }

    // Waits until the time a read may pass at the rate it was given; if the rate changes first, what's left of its
    // share is measured at the new rate, the order of the reads waiting staying the same, as they all scale alike
    private async Task WaitOutAsync(TimeSpan until, long rate, Task changed, CancellationToken cancellationToken)
    {
        while (true)
        {
            var left = until - _clock.Elapsed;
            if (left.TotalSeconds < MinWaitSeconds)
            {
                return;
            }
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var delay = Task.Delay(left, waiting.Token);
            if (await Task.WhenAny(delay, changed).ConfigureAwait(false) == delay)
            {
                await delay.ConfigureAwait(false);
                return;
            }
            // The rate changed: stop the timer, and wait again for the same bytes at the new rate
            waiting.Cancel();
            lock (_lock)
            {
                var now = _clock.Elapsed;
                var bytesLeft = Math.Max(0, (until - now).TotalSeconds) * rate;
                rate = _bytesPerSecond;
                if (rate == 0)
                {
                    return;
                }
                until = now + TimeSpan.FromSeconds(bytesLeft / rate);
                changed = _changed.Task;
            }
        }
    }

    private void Refill(TimeSpan now)
    {
        _tokens = Math.Min(_burst, _tokens + ((now - _lastRefill).TotalSeconds * _bytesPerSecond));
        _lastRefill = now;
    }
}
