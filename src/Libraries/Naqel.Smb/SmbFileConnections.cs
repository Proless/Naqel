using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Smb;

/// <summary>
/// The connections the files of an <see cref="SmbStorage"/> opened to be read and written anywhere share: a few for all of
/// them, however many are open, as a connection does one thing at a time and a server lets in only so many, a Windows
/// computer that isn't one 20 at most.
/// </summary>
internal sealed class SmbFileConnections(SmbStorage storage)
{
    /// <summary>How many requests can run at once.</summary>
    internal const int Most = 6;

    private readonly SmbFileConnection[] _connections = [.. Enumerable.Range(0, Most).Select(_ => new SmbFileConnection(storage))];

    /// <summary>
    /// Has the connection that's free soonest make a <paramref name="request"/> of <paramref name="file"/>: one that has the
    /// file open already if it can be, and otherwise one that's connected.
    /// </summary>
    public async Task<T> RunAsync<T>(SmbStorageFile file, Func<SmbFileConnection, ISmbFile, Task<T>> request, CancellationToken cancellationToken)
    {
        SmbFileConnection connection;
        lock (_connections)
        {
            connection = _connections.OrderBy(each => each.Asked).ThenByDescending(each => each.Has(file)).ThenByDescending(each => each.IsOpen).First();
            connection.Ask();
        }
        return await connection.RunAsync(file, open => request(connection, open), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Closes <paramref name="file"/> wherever it's open, once what's asked of it is done.</summary>
    public async Task CloseAsync(SmbStorageFile file)
    {
        foreach (var connection in _connections.Where(each => each.Has(file)))
        {
            connection.Ask();
            await connection.CloseAsync(file).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// One of the connections open files share, connected while it has any of them open. Requests take turns with it.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "The turn never creates a wait handle, so it holds nothing to release")]
internal sealed class SmbFileConnection(SmbStorage storage)
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    // Changed only by who has the turn
    private readonly ConcurrentDictionary<SmbStorageFile, ISmbFile> _open = new();
    private volatile SmbStorage.Lease? _lease;
    private int _asked;

    /// <summary>How many requests have the turn or wait for it.</summary>
    public int Asked => Volatile.Read(ref _asked);

    public bool IsOpen => _lease != null;

    /// <summary>
    /// Counts the connections it had and gave up, so whoever has its turn knows whether it's still the one that took a write:
    /// a server that restarted meanwhile may have lost it.
    /// </summary>
    public int Number { get; private set; }

    public bool Has(SmbStorageFile file) => _open.ContainsKey(file);

    /// <summary>Counts a request that's going to be made, by <see cref="RunAsync"/> or <see cref="CloseAsync"/>.</summary>
    public void Ask() => Interlocked.Increment(ref _asked);

    public async Task<T> RunAsync<T>(SmbStorageFile file, Func<ISmbFile, Task<T>> request, CancellationToken cancellationToken)
    {
        await TakeTurnAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(file.IsClosed, file);
            if (_lease is { Connection.IsConnected: false })
            {
                Disconnect();
            }
            var lease = _lease ??= await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
            if (!_open.TryGetValue(file, out var open))
            {
                _open[file] = open = await lease.Connection.OpenAsync(storage.FullPath(file.Path), file.Mode, cancellationToken).ConfigureAwait(false);
            }
            return await request(open).ConfigureAwait(false);
        }
        catch
        {
            // Opened anew next time, in case it's the file that can't be used anymore and not the connection
            await CloseFileAsync(file).ConfigureAwait(false);
            throw;
        }
        finally
        {
            if (file.IsClosed)
            {
                // Closed while this was made, and perhaps opened only after
                await CloseFileAsync(file).ConfigureAwait(false);
            }
            EndTurn();
        }
    }

    public async Task CloseAsync(SmbStorageFile file)
    {
        await TakeTurnAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await CloseFileAsync(file).ConfigureAwait(false);
        }
        finally
        {
            EndTurn();
        }
    }

    private async Task CloseFileAsync(SmbStorageFile file)
    {
        if (_open.TryRemove(file, out var open))
        {
            await open.CloseAsync().ConfigureAwait(false);
        }
        if (_lease is { Connection.IsConnected: false })
        {
            Disconnect();
        }
    }

    private async Task TakeTurnAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Interlocked.Decrement(ref _asked);
            throw;
        }
    }

    // One without files goes back to the storage, which closes it once nothing needs it
    private void EndTurn()
    {
        if (_open.IsEmpty)
        {
            Disconnect();
        }
        Interlocked.Decrement(ref _asked);
        _turn.Release();
    }

    // The server closes the files of a connection that's gone
    private void Disconnect()
    {
        _open.Clear();
        if (_lease is { } lease)
        {
            _lease = null;
            Number++;
            lease.Dispose();
        }
    }
}
