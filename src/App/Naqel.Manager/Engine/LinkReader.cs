using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Reads a small file a link leads to with the resolvers of Naqel's own engine, as they are when it's asked.
/// </summary>
internal sealed class LinkReader(NaqelEngine engine) : ILinkReader
{
    public async Task<byte[]> ReadAsync(Uri link, int maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        ResolvedSource? only = null;
        await foreach (var source in Resolve.SourcesAsync(link, NaqelEngine.Guarded(engine.SourceResolvers), cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            only = only == null ? source : throw new TransferException("The link leads to several files, not one", TransferErrorKind.Unsupported, side: TransferSide.Source);
        }
        if (only == null)
        {
            throw new TransferException("The link leads to no file", TransferErrorKind.NotFound, side: TransferSide.Source);
        }

        using var read = await only.Source.OpenReadAsync(new ReadRequest(ByteRange.All), cancellationToken).ConfigureAwait(false);
        // One more than it may have, so what's too long shows without reading all of it
        var buffer = new byte[read.Info.Length > maxBytes ? 0 : maxBytes + 1L];
        var length = await read.Content.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        return length < buffer.Length
            ? buffer[..length]
            : throw new TransferException($"The file has more than {maxBytes} bytes", TransferErrorKind.Unsupported, side: TransferSide.Source);
    }
}
