using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Storage;

/// <summary>
/// Which bytes a session wrote and flushed to its target's disk, for an <see cref="IDurableSession"/> to answer with: each
/// part it writes says how far it got, and is flushed every other second and when it ends.
/// </summary>
internal sealed class DurableWrites
{
    /// <summary>How long flushing may take once the part failed or was canceled, as nobody waits for more of it.</summary>
    private static readonly TimeSpan LongestLastFlush = TimeSpan.FromSeconds(5);

    private readonly object _lock = new();
    // Apart from each other and in order
    private readonly List<(long Start, long End)> _ranges = [];
    private readonly TimeSpan _interval;

    /// <summary>
    /// How often a part is flushed while it's written, when nothing else is asked for: every two seconds.
    /// </summary>
    public static TimeSpan DefaultInterval { get; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Flushes a part every <see cref="DefaultInterval"/> while it's written.
    /// </summary>
    public DurableWrites() : this(DefaultInterval)
    {
    }

    /// <summary>
    /// Flushes a part every <paramref name="interval"/> while it's written.
    /// </summary>
    public DurableWrites(TimeSpan interval)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(interval, TimeSpan.Zero);
        _interval = interval;
    }

    /// <summary>
    /// How many bytes from <paramref name="position"/> on are flushed, without a gap.
    /// </summary>
    public long LengthFrom(long position)
    {
        lock (_lock)
        {
            foreach (var (start, end) in _ranges)
            {
                if (start <= position && position < end)
                {
                    return end - position;
                }
            }
            return 0;
        }
    }

    /// <summary>
    /// Where the last of what was flushed ends; 0 before anything was.
    /// </summary>
    public long End
    {
        get
        {
            lock (_lock)
            {
                return _ranges.Count == 0 ? 0 : _ranges[_ranges.Count - 1].End;
            }
        }
    }

    /// <summary>
    /// Writes a part: <paramref name="write"/> writes it from <paramref name="position"/> on and says each time it has
    /// written some more, and <paramref name="flush"/> has all of that put on the disk, now and then and once the part ends,
    /// also when it failed.
    /// </summary>
    /// <param name="position">Where in the content the part starts</param>
    /// <param name="write">Writes the part, and calls what it's given with the number of bytes after each write</param>
    /// <param name="flush">Puts everything written so far on the disk, over what it was written with, so that it fails when
    /// some of it may be lost</param>
    /// <param name="cancellationToken">Cancels writing; what's written is flushed all the same, for a few seconds at most</param>
    public async Task WriteAsync(long position, Func<Func<int, Task>, Task> write, Func<CancellationToken, Task> flush, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(flush);
        var written = position;
        var flushed = position;
        var flushing = false;
        var since = Stopwatch.StartNew();
        using var limited = new CancellationTokenSource();
        using var canceled = cancellationToken.Register(() => limited.CancelAfter(LongestLastFlush));

        async Task FlushAsync()
        {
            if (written == flushed)
            {
                return;
            }
            var end = written;
            // Stays set when it fails: some of it may be lost then, and a system that's asked again can say it's all there
            flushing = true;
            await flush(limited.Token).ConfigureAwait(false);
            flushing = false;
            Add(position, end);
            flushed = end;
            since.Restart();
        }

        try
        {
            await write(async count =>
            {
                written += count;
                if (since.Elapsed >= _interval)
                {
                    await FlushAsync().ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }
        catch (Exception) when (!flushing)
        {
            // The part goes on from what's on the disk, so as much as possible of it should be
            limited.CancelAfter(LongestLastFlush);
            try
            {
                await FlushAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Then it goes on from further back; the error that ended the part is the one that matters
            }
            throw;
        }
        await FlushAsync().ConfigureAwait(false);
    }

    private void Add(long start, long end)
    {
        lock (_lock)
        {
            var at = 0;
            while (at < _ranges.Count && _ranges[at].End < start)
            {
                at++;
            }
            // Joined with every one it touches
            while (at < _ranges.Count && _ranges[at].Start <= end)
            {
                (start, end) = (Math.Min(start, _ranges[at].Start), Math.Max(end, _ranges[at].End));
                _ranges.RemoveAt(at);
            }
            _ranges.Insert(at, (start, end));
        }
    }
}
