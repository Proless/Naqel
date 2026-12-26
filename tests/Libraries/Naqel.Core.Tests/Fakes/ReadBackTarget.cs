namespace Naqel.Core.Tests.Fakes;

/// <summary>
/// Another target, with something done each time it's read back: spoiling what was written, as a disk or a server that
/// loses or changes something does, or breaking the read.
/// </summary>
/// <param name="target">The target it writes to</param>
/// <param name="reading">What's done before a read, by its number from 0, and returns the stream it's to be read through</param>
public sealed class ReadBackTarget(ITransferTarget target, Func<int, Func<Stream, Stream>?> reading) : ITransferTarget
{
    private readonly object _lock = new();

    /// <summary>How often it was read back.</summary>
    public int Reads { get; private set; }

    public TargetCapabilities Capabilities => target.Capabilities;

    public async Task<ITargetSession> OpenAsync(TargetOpenRequest request, CancellationToken cancellationToken) =>
        new Session(this, await target.OpenAsync(request, cancellationToken));

    private Func<Stream, Stream>? OnRead()
    {
        lock (_lock)
        {
            return reading(Reads++);
        }
    }

    private sealed class Session(ReadBackTarget owner, ITargetSession session) : ITargetSession, IVerifiableSession
    {
        public string? ResumeToken => session.ResumeToken;

        public string? Location => session.Location;

        public IReadOnlyDictionary<string, string> Metadata => session.Metadata;

        public Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken) => session.WritePartAsync(range, content, cancellationToken);

        public async Task<Stream> OpenReadAsync(ByteRange range, CancellationToken cancellationToken)
        {
            var wrap = owner.OnRead();
            var content = await ((IVerifiableSession)session).OpenReadAsync(range, cancellationToken);
            return wrap?.Invoke(content) ?? content;
        }

        public Task CompleteAsync(CancellationToken cancellationToken) => session.CompleteAsync(cancellationToken);

        public Task AbortAsync(CancellationToken cancellationToken) => session.AbortAsync(cancellationToken);

        public ValueTask DisposeAsync() => session.DisposeAsync();
    }
}
