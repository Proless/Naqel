using System.Diagnostics;

namespace Naqel.Core.Tests.Transfers;

public sealed class BandwidthLimiterTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Lets_a_tenth_of_a_second_through_without_waiting()
    {
        var limiter = new BandwidthLimiter(1_000_000);

        Assert.True(limiter.WaitAsync(100_000, Token).IsCompleted);
    }

    [Fact]
    public async Task Waits_for_bytes_beyond_the_rate()
    {
        var limiter = new BandwidthLimiter(100_000);
        await limiter.WaitAsync(10_000, Token);

        var watch = Stopwatch.StartNew();
        await limiter.WaitAsync(50_000, Token);

        // 50 KB at 100 KB/s, with some room for timer resolution
        Assert.True(watch.ElapsedMilliseconds >= 400, $"Waited only {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Rejects_invalid_values()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BandwidthLimiter(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BandwidthLimiter(1).BytesPerSecond = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = new BandwidthLimiter(1).WaitAsync(-1, Token); });
    }

    [Fact]
    public void Zero_means_no_limit()
    {
        var limiter = new BandwidthLimiter(0);

        Assert.True(limiter.WaitAsync(1_000_000_000, Token).IsCompleted);
        Assert.True(limiter.WaitAsync(1_000_000_000, Token).IsCompleted);
    }

    [Fact]
    public async Task A_new_rate_applies_to_the_next_wait()
    {
        var limiter = new BandwidthLimiter(1_000);
        await limiter.WaitAsync(100, Token);

        limiter.BytesPerSecond = 0;
        Assert.True(limiter.WaitAsync(1_000_000, Token).IsCompleted);

        // From no limit to a low one: the bucket starts empty-ish, so a large read waits
        limiter.BytesPerSecond = 100_000;
        var watch = Stopwatch.StartNew();
        await limiter.WaitAsync(50_000, Token);
        Assert.True(watch.ElapsedMilliseconds >= 350, $"Waited only {watch.ElapsedMilliseconds} ms");
        Assert.Equal(100_000, limiter.BytesPerSecond);
    }

    [Fact]
    public async Task Lifting_the_limit_wakes_a_read_waiting_at_it()
    {
        var limiter = new BandwidthLimiter(1_000);
        // 5 KB at 1 KB/s, past the tenth of a second let through: almost five seconds
        var waiting = limiter.WaitAsync(5_000, Token);
        Assert.False(waiting.IsCompleted);

        var watch = Stopwatch.StartNew();
        limiter.BytesPerSecond = 0;
        await waiting;

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"Still waited {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task A_higher_rate_shortens_what_reads_waiting_have_left_and_keeps_their_order()
    {
        var limiter = new BandwidthLimiter(1_000);
        var first = limiter.WaitAsync(5_000, Token);
        var second = limiter.WaitAsync(35_000, Token);

        var watch = Stopwatch.StartNew();
        // About 5 and 40 seconds of waiting, at a hundred times the rate: 0.05 and 0.4 seconds, so far apart that a
        // busy machine, slow to wake the first, can't change their order
        limiter.BytesPerSecond = 100_000;
        var done = await Task.WhenAny(first, second);
        Assert.Same(first, done);
        await second;

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.5), $"Still waited {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task A_lower_rate_lengthens_what_a_read_waiting_has_left()
    {
        var limiter = new BandwidthLimiter(100_000);
        // 100 KB at 100 KB/s, past the 10 KB let through: 0.9 s, and twice what's left of it at half the rate
        var watch = Stopwatch.StartNew();
        var waiting = limiter.WaitAsync(100_000, Token);
        limiter.BytesPerSecond = 50_000;
        // A busy machine may take a while to get here, and that much was waited at the first rate
        var before = watch.ElapsedMilliseconds;
        await waiting;

        var least = before + (2 * (900 - before)) - 150;
        Assert.True(watch.ElapsedMilliseconds >= least, $"Waited only {watch.ElapsedMilliseconds} ms of {least}");
    }

    [Fact]
    public async Task What_was_owed_before_the_limit_was_lifted_doesnt_hold_up_a_new_limit()
    {
        var limiter = new BandwidthLimiter(1_000);
        var waiting = limiter.WaitAsync(5_000, Token);
        limiter.BytesPerSecond = 0;
        await waiting;

        limiter.BytesPerSecond = 1_000;

        // The bucket starts almost empty, as from no limit to any; but not five seconds in debt
        var watch = Stopwatch.StartNew();
        await limiter.WaitAsync(100, Token);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"Waited {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task A_read_waiting_can_be_canceled_after_the_rate_changed()
    {
        var limiter = new BandwidthLimiter(1_000);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var waiting = limiter.WaitAsync(5_000, cancel.Token);
        limiter.BytesPerSecond = 500;

        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }
}
