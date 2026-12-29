using Naqel.Contracts;

namespace Naqel.Application;

/// <summary>
/// Reads a file of a location from wherever it's asked for, goes on after a connection that broke, and stops once the file
/// isn't the one it was.
/// </summary>
/// <param name="path">The file, for the user</param>
/// <param name="source">Reads it</param>
/// <param name="expected">What the file is, which it has to be still; its version is one of the source's, and the source is
/// asked whether it can be read from anywhere, once that's needed, unless this says so</param>
/// <param name="time">The clock</param>
internal sealed class FileReader(string path, ITransferSource source, SourceInfo expected, TimeProvider time) : IAsyncDisposable
{
    private const int MostAttempts = 4;

    // A storage may say a file's time more exactly in one place than in another, where it's to the second
    private static readonly TimeSpan SameTime = TimeSpan.FromSeconds(1);

    private Stream? _content;
    private long _position;
    // The source's version of it, once it said one
    private string? _version = expected.Version;
    private bool _supportsRanges = expected.SupportsRanges;

    /// <summary>
    /// Reads what's at <paramref name="position"/>: at least a byte where the file's length is known, which it has to have.
    /// </summary>
    /// <exception cref="NaqelException">The file changed or can't be read</exception>
    public async ValueTask<int> ReadAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (_content == null || _position != position)
                {
                    await OpenAsync(position, cancellationToken).ConfigureAwait(false);
                }
                var read = await _content!.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0 && expected.Length is { } length && position < length)
                {
                    throw new TransferException($"'{path}' ended after {position} bytes of {length}", TransferErrorKind.Network, isTransient: true, side: TransferSide.Source);
                }
                _position += read;
                return read;
            }
            catch (Exception ex) when (ex is TransferException or IOException)
            {
                await CloseAsync().ConfigureAwait(false);
                // Without a version, there's no telling whether what's read next goes with what was read before
                var goesOn = ex is not TransferException { IsTransient: false } && (position == 0 || _version != null || expected.LastModified != null);
                if (ex is TransferException { Kind: TransferErrorKind.SourceChanged or TransferErrorKind.NotFound })
                {
                    throw Changed(ex);
                }
                if (!goesOn || attempt == MostAttempts)
                {
                    throw ErrorMessages.Create(NaqelErrorCode.Failed, "locations.failed", ex, ("reason", ex.Message));
                }
                await Task.Delay(TimeSpan.FromSeconds(attempt), time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task OpenAsync(long position, CancellationToken cancellationToken)
    {
        await CloseAsync().ConfigureAwait(false);
        if (position > 0 && !_supportsRanges)
        {
            _supportsRanges = (await source.GetInfoAsync(cancellationToken).ConfigureAwait(false)).SupportsRanges;
        }
        var range = _supportsRanges ? new ByteRange(position) : ByteRange.All;
        var read = await source.OpenReadAsync(new ReadRequest(range, _version), cancellationToken).ConfigureAwait(false);
        _content = read.Content;
        _position = position;
        _version ??= read.Info.Version;
        if (read.Info.Length is { } length && expected.Length is { } wanted && length != wanted
            || read.Info.LastModified is { } modified && expected.LastModified is { } before && (modified - before).Duration() >= SameTime)
        {
            throw new TransferException($"'{path}' changed", TransferErrorKind.SourceChanged, side: TransferSide.Source);
        }
        if (range.Start != position)
        {
            await SkipAsync(position, cancellationToken).ConfigureAwait(false);
        }
    }

    // As far as it was read before, from a server that sends files only whole
    private async Task SkipAsync(long count, CancellationToken cancellationToken)
    {
        var buffer = new byte[(int)Math.Min(count, 81920)];
        while (count > 0)
        {
            var read = await _content!.ReadAsync(buffer.AsMemory(0, (int)Math.Min(count, buffer.Length)), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new TransferException($"'{path}' ended early", TransferErrorKind.Network, isTransient: true, side: TransferSide.Source);
            }
            count -= read;
        }
    }

    private NaqelException Changed(Exception inner) => ErrorMessages.Create(NaqelErrorCode.InvalidState, "locations.contentChanged", inner, ("path", path));

    private async ValueTask CloseAsync()
    {
        if (_content is { } content)
        {
            _content = null;
            await content.DisposeAsync().ConfigureAwait(false);
        }
    }

    public ValueTask DisposeAsync() => CloseAsync();
}

/// <summary>
/// A file of a location.
/// </summary>
/// <param name="reader">Reads it</param>
/// <param name="length">Its length, where it's known</param>
/// <param name="seekable">Whether it can be read from anywhere</param>
internal sealed class FileContentStream(FileReader reader, long? length, bool seekable) : ContentStream(length, seekable)
{
    protected override ValueTask<int> ReadAtAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken) =>
        reader.ReadAsync(position, buffer, cancellationToken);

    protected override ValueTask CloseAsync() => reader.DisposeAsync();
}
