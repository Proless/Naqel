namespace Naqel.Application;

/// <summary>
/// A part of an upload while it's written: its content as it arrives, which ends where it breaks off, so what arrived until
/// then is kept as if that were all of it.
/// </summary>
/// <param name="content">What arrives</param>
/// <param name="offset">Where in the file it begins</param>
/// <param name="most">The most bytes it can have</param>
/// <param name="cancellationToken">Stops it</param>
internal sealed class UploadPart(Stream content, long offset, long most, CancellationToken cancellationToken) : ContentStream(null, seekable: false)
{
    // How long a storage has to keep what it was given, once no more comes
    private static readonly TimeSpan ToEnd = TimeSpan.FromSeconds(30);

    private readonly CancellationTokenSource _reading = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    private readonly CancellationTokenSource _writing = new();
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _given;
    private bool _ended;

    public long Offset => offset;

    /// <summary>How many bytes of it were read.</summary>
    public long Count => Position;

    /// <summary>How many of them were asked for more after, so whoever writes them had written them.</summary>
    public long Written => Interlocked.Read(ref _given);

    /// <summary>Whether the storage has kept every byte of it that was read.</summary>
    public bool IsKept { get; set; }

    /// <summary>Called before more of it is read.</summary>
    public Func<ValueTask>? Reading { get; set; }

    /// <summary>What broke it off, if anything did.</summary>
    public Exception? Failure { get; private set; }

    /// <summary>Whether there was more than there's room for in the file.</summary>
    public bool IsTooLong { get; private set; }

    /// <summary>Whether it was stopped from here, such as as another part goes on instead of it.</summary>
    public bool IsStopped { get; private set; }

    /// <summary>Stops writing it, once it's stopped and the storage doesn't end.</summary>
    public CancellationToken Writing => _writing.Token;

    protected override async ValueTask<int> ReadAtAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _given, position);
        if (Reading is { } reading)
        {
            await reading().ConfigureAwait(false);
        }
        if (_ended)
        {
            return 0;
        }
        var read = 0;
        try
        {
            read = position < most
                ? await content.ReadAsync(buffer[..(int)Math.Min(buffer.Length, most - position)], _reading.Token).ConfigureAwait(false)
                : 0;
            // Whether anything comes that there's no room for
            IsTooLong = position == most && await content.ReadAsync(new byte[1], _reading.Token).ConfigureAwait(false) > 0;
        }
        catch (Exception ex)
        {
            // Whoever sent it is gone, or it's stopped
            Failure = ex;
        }
        _ended = read == 0;
        return read;
    }

    /// <summary>Says that it's written, as far as it came.</summary>
    public void End()
    {
        _done.TrySetResult();
        _reading.Dispose();
        _writing.Dispose();
    }

    /// <summary>Ends it where it is, and waits until what arrived is kept.</summary>
    public async Task StopAsync()
    {
        IsStopped = true;
        try
        {
            await _reading.CancelAsync().ConfigureAwait(false);
            await _done.Task.WaitAsync(ToEnd).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await _writing.CancelAsync().ConfigureAwait(false);
            await _done.Task.ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // It ended just now
        }
    }

    protected override ValueTask CloseAsync() => default;
}
