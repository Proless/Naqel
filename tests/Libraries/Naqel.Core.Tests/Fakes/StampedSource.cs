namespace Naqel.Core.Tests.Fakes;

/// <summary>
/// Another source, which says when it was last changed.
/// </summary>
public sealed class StampedSource(ITransferSource source, DateTimeOffset modified) : ITransferSource
{
    public async Task<SourceInfo> GetInfoAsync(CancellationToken cancellationToken) => (await source.GetInfoAsync(cancellationToken)) with { LastModified = modified };

    public async Task<SourceRead> OpenReadAsync(ReadRequest request, CancellationToken cancellationToken)
    {
        var read = await source.OpenReadAsync(request, cancellationToken);
        return new SourceRead(read.Content, read.Info with { LastModified = modified });
    }
}
