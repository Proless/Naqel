using Naqel.Contracts;

namespace Naqel.Application;

/// <summary>
/// The parts of the device's files that transfers want now, until whoever has the files sends them.
/// </summary>
internal sealed class DeviceRanges(TimeProvider time)
{
    /// <summary>The most bytes asked for at once, below the limits most reverse proxies have.</summary>
    public const int MostBytes = 8_000_000;

    /// <summary>The most ranges one device sends at once, as a browser has about six connections for all it does.</summary>
    public const int MostAtOnce = 3;

    // How long one asked for may take to begin, unless whoever sends it says so, before it's asked for again
    private static readonly TimeSpan ToBegin = TimeSpan.FromSeconds(15);

    // How often a transfer that waits looks whether the device is still there
    private static readonly TimeSpan BetweenLooks = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly List<WantedRange> _wanted = [];
    // The question each sender that says who it is waits for an answer to
    private readonly Dictionary<string, Device> _askers = new(StringComparer.Ordinal);
    private TaskCompletionSource _changed = NewSignal();

    public TimeProvider Time => time;

    /// <summary>Ends once there may be something else to answer.</summary>
    public Task Changed
    {
        get
        {
            lock (_lock)
            {
                return _changed.Task;
            }
        }
    }

    public WantedRange Want(DeviceStorage files, int file, long offset, long length)
    {
        var range = new WantedRange(this, files, file, offset, Math.Min(length, MostBytes));
        lock (_lock)
        {
            _wanted.Add(range);
        }
        Signal();
        return range;
    }

    /// <summary>Whether whoever asked asks anew, and no longer waits for this answer.</summary>
    public bool IsOver(Device device, string? sender)
    {
        lock (_lock)
        {
            return sender != null && _askers.GetValueOrDefault(sender) != device;
        }
    }

    /// <summary>The one asked for first among these files that nobody is about to send, for the caller to send.</summary>
    public DeviceRange? Take(IReadOnlySet<string> ids, Device device, string? sender)
    {
        lock (_lock)
        {
            if (sender != null && _askers.GetValueOrDefault(sender) != device)
            {
                return null;
            }
            var now = time.GetUtcNow();
            var range = _wanted.Find(range => ids.Contains(range.Files.Id) && !(now - range.TakenAt < ToBegin) && range.SentBy is not { IsAsking: true });
            if (range == null)
            {
                return null;
            }
            (range.TakenAt, range.SentBy, range.AskedOf) = (now, null, sender);
            return new DeviceRange(range.Files.Id, range.File, range.Offset, range.Length);
        }
    }

    /// <summary>
    /// Notes that a device asks, and is sending these, though nothing of them is here yet. What else its sender was asked for never
    /// reached it, or couldn't be sent, so it's to be asked for again.
    /// </summary>
    public void Ask(IReadOnlyCollection<DeviceRange> sending, Device device, string? sender)
    {
        lock (_lock)
        {
            if (sender != null)
            {
                _askers[sender] = device;
                foreach (var range in _wanted.Where(range => range.AskedOf == sender && !sending.Any(sent => (sent.Id, sent.File, sent.Offset) == (range.Files.Id, range.File, range.Offset))))
                {
                    (range.TakenAt, range.SentBy, range.AskedOf) = (null, null, null);
                }
            }
            foreach (var sent in sending)
            {
                if (Find(sent.Id, sent.File, sent.Offset) is { } range)
                {
                    (range.TakenAt, range.SentBy) = (time.GetUtcNow(), device);
                }
            }
        }
        // For a question it asked before to end, and for others it was kept from
        Signal();
    }

    /// <summary>Notes that a device doesn't wait for an answer anymore.</summary>
    public void EndAsking(Device device, string? sender)
    {
        lock (_lock)
        {
            if (sender != null && _askers.GetValueOrDefault(sender) == device)
            {
                _askers.Remove(sender);
            }
        }
    }

    /// <summary>The one that's being sent now, which nobody else is asked for from then on, or <c>null</c> where it isn't wanted.</summary>
    public WantedRange? Begin(string id, int file, long offset)
    {
        lock (_lock)
        {
            var range = Find(id, file, offset);
            if (range != null)
            {
                _wanted.Remove(range);
            }
            return range;
        }
    }

    /// <summary>Has the transfers that want parts of a file fail, as it can't be sent.</summary>
    public void Refuse(string id, int file, Exception reason)
    {
        List<WantedRange> refused;
        lock (_lock)
        {
            refused = _wanted.FindAll(range => range.Files.Id == id && range.File == file);
        }
        refused.ForEach(range => range.Refuse(reason));
    }

    public void Remove(WantedRange range)
    {
        lock (_lock)
        {
            _wanted.Remove(range);
        }
    }

    /// <summary>Has those who wait look again.</summary>
    public void Signal()
    {
        TaskCompletionSource changed;
        lock (_lock)
        {
            (changed, _changed) = (_changed, NewSignal());
        }
        changed.TrySetResult();
    }

    /// <summary>Waits until <paramref name="arrival"/>, for as long as the device is there.</summary>
    /// <exception cref="Plugins.TransferErrorException">The device isn't there</exception>
    public async Task<Stream> WaitAsync(WantedRange range, Task<Stream> arrival, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (!range.Files.IsPresent && !arrival.IsCompleted)
            {
                throw new Plugins.TransferErrorException(DeviceErrors.Absent(), TransferSide.Source);
            }
            try
            {
                return await arrival.WaitAsync(BetweenLooks, time, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Whoever was asked may have gone, so those who wait look again
                if (time.GetUtcNow() - range.TakenAt >= ToBegin)
                {
                    Signal();
                }
            }
        }
    }

    // Of those someone was asked for
    private WantedRange? Find(string id, int file, long offset) =>
        _wanted.Find(range => range.TakenAt != null && range.Files.Id == id && range.File == file && range.Offset == offset);

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

/// <summary>
/// Part of a file a transfer wants. The transfer reads it straight from what's sent, so nothing of it is kept, and it's sent no faster than
/// it's read.
/// </summary>
internal sealed class WantedRange(DeviceRanges ranges, DeviceStorage files, int file, long offset, long length) : IDisposable
{
    // How long what's sent may bring nothing before it counts as broken off
    private static readonly TimeSpan LongestSilence = TimeSpan.FromSeconds(30);

    private readonly Lock _lock = new();
    private readonly TaskCompletionSource<Stream> _arrival = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Outcome> _outcome = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _broken = new(Timeout.InfiniteTimeSpan, ranges.Time);
    private bool _reading;
    private bool _disposed;

    private enum Outcome
    {
        Read,
        BrokenOff,
        NotWanted
    }

    public DeviceStorage Files => files;

    public int File => file;

    public long Offset => offset;

    public long Length => length;

    /// <summary>When someone was asked for it last.</summary>
    public DateTimeOffset? TakenAt { get; set; }

    /// <summary>The device that said it's sending it, though nothing of it is here yet.</summary>
    public Device? SentBy { get; set; }

    /// <summary>Which sender was asked for it last, where it said who it is.</summary>
    public string? AskedOf { get; set; }

    /// <summary>How much of it the transfer has.</summary>
    public long Received { get; private set; }

    /// <summary>
    /// Has the transfer read it from <paramref name="content"/>, and ends once it doesn't use that anymore.
    /// </summary>
    public async Task SendAsync(Stream content, CancellationToken cancellationToken)
    {
        using var stopped = cancellationToken.Register(Break);
        _arrival.TrySetResult(content);
        switch (await _outcome.Task.ConfigureAwait(false))
        {
            case Outcome.BrokenOff:
                cancellationToken.ThrowIfCancellationRequested();
                throw Errors.Invalid("deviceFiles.incomplete");
            case Outcome.NotWanted:
                throw ErrorMessages.Create(NaqelErrorCode.InvalidState, "deviceFiles.notWanted");
            default:
                break;
        }
    }

    /// <summary>Has the transfer fail, as this can't be sent.</summary>
    public void Refuse(Exception reason)
    {
        _arrival.TrySetException(reason);
        // Seen, whether or not the transfer still reads
        _ = _arrival.Task.Exception;
    }

    /// <summary>Reads what comes next, or nothing where it broke off, after which the rest is to be asked for again.</summary>
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var content = await ranges.WaitAsync(this, _arrival.Task, cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _reading = true;
        }
        var read = 0;
        try
        {
            if (!_broken.IsCancellationRequested)
            {
                _broken.CancelAfter(LongestSilence);
                using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _broken.Token);
                read = await content.ReadAsync(buffer[..(int)Math.Min(buffer.Length, length - Received)], either.Token).ConfigureAwait(false);
                _broken.CancelAfter(Timeout.InfiniteTimeSpan);
            }
        }
#pragma warning disable CA1031 // However it broke off, it's asked for again
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            read = 0;
        }
        finally
        {
            lock (_lock)
            {
                _reading = false;
                Received += read;
                if (_disposed || read == 0 || Received == length)
                {
                    _outcome.TrySetResult(Received == length ? Outcome.Read : _disposed ? Outcome.NotWanted : Outcome.BrokenOff);
                }
            }
        }
        if (read > 0)
        {
            files.Seen();
        }
        return read;
    }

    /// <summary>The transfer doesn't read it anymore.</summary>
    public void Dispose()
    {
        ranges.Remove(this);
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (!_reading)
            {
                _outcome.TrySetResult(Outcome.NotWanted);
            }
        }
        Break();
    }

    private void Break() => _broken.Cancel();
}
