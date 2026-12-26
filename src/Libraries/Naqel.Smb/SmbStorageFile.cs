using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Storage;

namespace Naqel.Smb;

/// <summary>
/// A file of an <see cref="SmbStorage"/>, open to be read and written anywhere in it, over whichever of the shared
/// connections is free (<see cref="SmbFileConnections"/>).
/// </summary>
/// <remarks>
/// What's written is flushed over each connection that wrote it, so a server that restarted since makes the flush fail
/// instead of losing content without a word.
/// </remarks>
internal sealed class SmbStorageFile(SmbStorage storage, SmbFileConnections connections, string path, bool write) : IStorageFile
{
    // The connections that wrote what isn't flushed, each with the number it had then
    private readonly Dictionary<SmbFileConnection, int> _unflushed = [];
    private bool _lost;
    private volatile bool _closed;

    public string Path { get; } = path;

    public SmbOpenMode Mode { get; } = write ? SmbOpenMode.ReadWrite : SmbOpenMode.Read;

    public bool IsClosed => _closed;

    /// <summary>Opens it, so that one that isn't there says so now.</summary>
    public Task OpenAsync(CancellationToken cancellationToken) => connections.RunAsync(this, (_, _) => Task.FromResult(true), cancellationToken);

    public Task<int> ReadAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken) => connections.RunAsync(this, async (_, open) =>
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var next = await open.ReadAsync(position + read, buffer.Length - read, cancellationToken).ConfigureAwait(false);
            if (next.Length == 0)
            {
                break;
            }
            next.CopyTo(buffer.Slice(read));
            read += next.Length;
        }
        return read;
    }, cancellationToken);

    public Task WriteAsync(long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) => connections.RunAsync(this, async (connection, open) =>
    {
        await open.WriteAsync(position, content, cancellationToken).ConfigureAwait(false);
        lock (_unflushed)
        {
            // It isn't the connection that made its last writes anymore
            _lost |= _unflushed.TryGetValue(connection, out var number) && number != connection.Number;
            _unflushed[connection] = connection.Number;
        }
        return true;
    }, cancellationToken);

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        List<KeyValuePair<SmbFileConnection, int>> unflushed;
        bool lost;
        lock (_unflushed)
        {
            unflushed = [.. _unflushed];
            lost = _lost;
            _unflushed.Clear();
            _lost = false;
        }
        TransferException? error = null;
        while (unflushed.Count > 0)
        {
            var (connection, number) = (unflushed[0].Key, unflushed[0].Value);
            try
            {
                connection.Ask();
                lost |= !await connection.RunAsync(this, async open => connection.Number == number && await FlushAsync(open, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            }
            catch (TransferException ex)
            {
                error ??= ex;
            }
            catch
            {
                // Stopped before all was asked, so the rest is still to be flushed
                lock (_unflushed)
                {
                    _lost |= lost || error != null;
                    foreach (var each in unflushed)
                    {
                        _lost |= _unflushed.TryGetValue(each.Key, out var now) && now != each.Value;
                        _unflushed[each.Key] = each.Value;
                    }
                }
                throw;
            }
            unflushed.RemoveAt(0);
        }
        if (lost || error != null)
        {
            throw new TransferException($"The server may not have saved everything written to '{Path}'{(error == null ? "" : $": {error.Message}")}",
                error?.Kind ?? TransferErrorKind.Network, isTransient: true, side: TransferSide.Target, innerException: error);
        }
    }

    // A server that can't flush at all has written it once it says so, as far as anyone can know, if it's still there
    private async Task<bool> FlushAsync(ISmbFile open, CancellationToken cancellationToken)
    {
        if (storage.CanFlush != false)
        {
            return await open.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        await open.GetLengthAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        _closed = true;
        await connections.CloseAsync(this).ConfigureAwait(false);
    }
}
