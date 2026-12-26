using Naqel.Storage;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// What a session knows of its writes: only what was flushed counts, however a part ended, and nothing after a flush that
/// failed.
/// </summary>
public sealed class DurableWritesTests
{
    private static readonly TimeSpan Never = TimeSpan.FromHours(1);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Writes pieces of the given sizes, then fails if asked to
    private static Func<Func<int, Task>, Task> Writing(int[] sizes, Exception? fails = null, Action? after = null) => async written =>
    {
        foreach (var size in sizes)
        {
            await written(size);
            after?.Invoke();
        }
        if (fails != null)
        {
            throw fails;
        }
    };

    [Fact]
    public async Task A_part_counts_once_its_flushed_at_its_end()
    {
        var writes = new DurableWrites(Never);
        var before = new List<long>();

        await writes.WriteAsync(100, Writing([10, 20], after: () => before.Add(writes.LengthFrom(100))), _ => Task.CompletedTask, Token);

        Assert.Equal([0, 0], before);
        Assert.Equal((0, 30, 5, 0), (writes.LengthFrom(0), writes.LengthFrom(100), writes.LengthFrom(125), writes.LengthFrom(130)));
        Assert.Equal(130, writes.End);
    }

    [Fact]
    public async Task A_part_is_flushed_now_and_then_too()
    {
        var writes = new DurableWrites(TimeSpan.Zero);
        var flushes = 0;
        var during = new List<long>();

        await writes.WriteAsync(0, Writing([10, 20, 5], after: () => during.Add(writes.LengthFrom(0))), _ => { flushes++; return Task.CompletedTask; }, Token);

        Assert.Equal([10, 30, 35], during);
        // Nothing was left for the end
        Assert.Equal(3, flushes);
    }

    [Fact]
    public async Task A_part_that_fails_counts_what_could_still_be_flushed()
    {
        var writes = new DurableWrites(Never);

        var failed = await Assert.ThrowsAsync<IOException>(() => writes.WriteAsync(0, Writing([10, 20], new IOException("Broken off")), _ => Task.CompletedTask, Token));

        Assert.Equal("Broken off", failed.Message);
        Assert.Equal(30, writes.LengthFrom(0));
    }

    [Fact]
    public async Task Nothing_counts_after_a_flush_that_failed_and_it_isnt_tried_again()
    {
        var writes = new DurableWrites(TimeSpan.Zero);
        var flushes = 0;

        // A system that's asked again after a flush failed can say that all is there
        await Assert.ThrowsAsync<IOException>(() => writes.WriteAsync(0, Writing([10, 20, 5]), _ => ++flushes == 2 ? throw new IOException("The disk failed") : Task.CompletedTask, Token));

        Assert.Equal(2, flushes);
        Assert.Equal(10, writes.LengthFrom(0));
    }

    [Fact]
    public async Task The_error_that_ended_a_part_is_told_also_when_flushing_fails_then()
    {
        var writes = new DurableWrites(Never);

        var failed = await Assert.ThrowsAsync<IOException>(() => writes.WriteAsync(0, Writing([10], new IOException("Broken off")), _ => throw new IOException("The disk failed"), Token));

        Assert.Equal("Broken off", failed.Message);
        Assert.Equal(0, writes.LengthFrom(0));
    }

    [Fact]
    public async Task What_was_written_is_flushed_also_once_the_part_is_canceled()
    {
        var writes = new DurableWrites(Never);
        using var canceled = new CancellationTokenSource();
        var flushedWith = new List<bool>();

        await Assert.ThrowsAsync<OperationCanceledException>(() => writes.WriteAsync(0, async written =>
        {
            await written(10);
            canceled.Cancel();
            canceled.Token.ThrowIfCancellationRequested();
        }, token =>
        {
            flushedWith.Add(token.IsCancellationRequested);
            return Task.CompletedTask;
        }, canceled.Token));

        Assert.Equal([false], flushedWith);
        Assert.Equal(10, writes.LengthFrom(0));
    }

    [Fact]
    public async Task Parts_that_meet_count_as_one_and_a_gap_ends_it()
    {
        var writes = new DurableWrites(Never);
        foreach (var (position, size) in new[] { (50, 10), (0, 20), (100, 5), (20, 10), (25, 30) })
        {
            await writes.WriteAsync(position, Writing([size]), _ => Task.CompletedTask, Token);
        }

        Assert.Equal((60, 0, 5), (writes.LengthFrom(0), writes.LengthFrom(60), writes.LengthFrom(100)));
        Assert.Equal(105, writes.End);
    }
}
