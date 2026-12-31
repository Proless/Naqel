using System.Diagnostics;

namespace Naqel.Desktop.Tests;

/// <summary>
/// Quitting: everything is stopped in turn, and the app ends even where something can't be.
/// </summary>
public sealed class StoppingTests
{
    [Fact]
    public async Task What_fails_hangs_or_blocks_as_it_stops_keeps_neither_the_others_nor_the_app()
    {
        var stopped = new List<string>();
        var never = new TaskCompletionSource();
        using var blocked = new ManualResetEventSlim();
        var watch = Stopwatch.StartNew();

        await Stopping.AllAsync(TimeSpan.FromSeconds(2),
            () => throw new InvalidOperationException("It can't stop"),
            async () =>
            {
                await Task.Yield();
                throw new IOException("Nor can it");
            },
            () => new ValueTask(never.Task),
            () =>
            {
                blocked.Wait();
                return default;
            },
            async () =>
            {
                await Task.Delay(100);
                stopped.Add("the transfers");
            });

        Assert.Equal(["the transfers"], stopped);
        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        blocked.Set();
    }

    [Fact]
    public async Task Each_stops_only_once_the_one_before_it_has()
    {
        var order = new List<int>();

        await Stopping.AllAsync(TimeSpan.FromSeconds(10), [.. Enumerable.Range(0, 3).Select(i => new Func<ValueTask>(async () =>
        {
            await Task.Delay(30 - 10 * i);
            order.Add(i);
        }))]);

        Assert.Equal([0, 1, 2], order);
    }
}
