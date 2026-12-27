namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// A target as a server's that takes a file only from its start, which has the partial file of a transfer that broke off
/// still, as one that finishes an upload after it was told to delete it, or that Naqel was stopped too soon to tell.
/// </summary>
/// <param name="target">What writes the file</param>
/// <param name="writing">Called once there's a partial file, before anything is written into it</param>
public sealed class LeavingTarget(ITransferTarget target, Action? writing = null) : ITransferTarget
{
    public TargetCapabilities Capabilities { get; } = target.Capabilities with { Resumable = false, ParallelParts = false, Verifiable = false };

    public async Task<ITargetSession> OpenAsync(TargetOpenRequest request, CancellationToken cancellationToken)
    {
        Assert.Null(request.ResumeToken);
        return new Session(await target.OpenAsync(request, cancellationToken), writing);
    }

    private sealed class Session(ITargetSession session, Action? writing) : ITargetSession
    {
        public string? ResumeToken => null;

        public string? Location => session.Location;

        public IReadOnlyDictionary<string, string> Metadata => session.Metadata;

        public Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken)
        {
            writing?.Invoke();
            return session.WritePartAsync(range, content, cancellationToken);
        }

        public Task CompleteAsync(CancellationToken cancellationToken) => session.CompleteAsync(cancellationToken);

        public Task AbortAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => session.DisposeAsync();
    }
}
