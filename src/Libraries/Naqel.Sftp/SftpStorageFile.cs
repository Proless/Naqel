using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Storage;

namespace Naqel.Sftp;

/// <summary>
/// A file of an <see cref="SftpStorage"/>, open to be read and written anywhere in it: each of its requests has a handle to
/// itself, as one has a position, and all go over the storage's one connection.
/// </summary>
/// <remarks>
/// A server can't be asked to put a file on its disk, but where its connection broke after a write, <see cref="FlushAsync"/>
/// says that the write may be lost.
/// </remarks>
internal sealed class SftpStorageFile(SftpStorage storage, string path, bool write) : IStorageFile
{
    // The requests that run at once, and so the handles it has at most of either kind
    private const int Most = 6;

    private readonly SemaphoreSlim _turns = new(Most, Most);
    private readonly Stack<Handle> _readers = new();
    private readonly Stack<Handle> _writers = new();
    // The connections that took what isn't known to be there since
    private readonly HashSet<ISftpConnection> _unflushed = [];
    private int _writes;
    private bool _closed;

    /// <summary>Opens it, so that one that isn't there says so now.</summary>
    public Task OpenAsync(CancellationToken cancellationToken) => WithAsync(write ? _writers : _readers, _ => Task.FromResult(true), cancellationToken);

    public Task<int> ReadAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken) => WithAsync(_readers, async handle =>
    {
        var writes = Volatile.Read(ref _writes);
        if (handle.Position != position || handle.Writes != writes)
        {
            // SSH.NET reads ahead, which is good only for reads one after another with no write between: gone from there,
            // it drops what it has
            handle.Content.Seek(long.MaxValue, SeekOrigin.Begin);
            handle.Content.Seek(position, SeekOrigin.Begin);
            handle.Writes = writes;
        }
        var read = 0;
        while (read < buffer.Length && await handle.Content.ReadAsync(buffer.Slice(read), cancellationToken).ConfigureAwait(false) is > 0 and var more)
        {
            read += more;
        }
        handle.Position = position + read;
        return read;
    }, cancellationToken);

    public Task WriteAsync(long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) => WithAsync(_writers, async handle =>
    {
        handle.Content.Seek(position, SeekOrigin.Begin);
        await handle.Content.WriteAsync(content, cancellationToken).ConfigureAwait(false);
        await handle.Content.FlushAsync(cancellationToken).ConfigureAwait(false);
        lock (_unflushed)
        {
            _unflushed.Add(handle.Connection);
        }
        Interlocked.Increment(ref _writes);
        return true;
    }, cancellationToken);

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        List<ISftpConnection> unflushed;
        lock (_unflushed)
        {
            unflushed = [.. _unflushed];
            _unflushed.Clear();
        }
        try
        {
            foreach (var connection in unflushed)
            {
                // Only an answer over the connection that took it says that the server is still there with it
                await connection.GetAsync(storage.FullPath(path), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (TransferException ex)
        {
            throw new TransferException($"The server may not have saved everything written to '{path}': {ex.Message}", ex.Kind, isTransient: true, side: TransferSide.Target, innerException: ex);
        }
        catch
        {
            lock (_unflushed)
            {
                _unflushed.UnionWith(unflushed);
            }
            throw;
        }
    }

    public ValueTask DisposeAsync()
    {
        List<Handle> handles;
        lock (_unflushed)
        {
            _closed = true;
            handles = [.. _readers, .. _writers];
            _readers.Clear();
            _writers.Clear();
        }
        handles.ForEach(Close);
        return default;
    }

    // Has a request made with a handle that's free, or a new one, which is closed where the request fails
    private async Task<T> WithAsync<T>(Stack<Handle> free, Func<Handle, Task<T>> request, CancellationToken cancellationToken)
    {
        await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);
        Handle? handle = null;
        try
        {
            handle = Take(free) ?? await OpenAsync(free == _writers, cancellationToken).ConfigureAwait(false);
            var result = await request(handle).ConfigureAwait(false);
            lock (_unflushed)
            {
                if (!_closed)
                {
                    free.Push(handle);
                    handle = null;
                }
            }
            return result;
        }
        finally
        {
            if (handle != null)
            {
                Close(handle);
            }
            _turns.Release();
        }
    }

    private Handle? Take(Stack<Handle> free)
    {
        while (true)
        {
            Handle handle;
            lock (_unflushed)
            {
                ObjectDisposedException.ThrowIf(_closed, this);
                if (free.Count == 0)
                {
                    return null;
                }
                handle = free.Pop();
            }
            if (handle.Connection.IsConnected)
            {
                return handle;
            }
            Close(handle);
        }
    }

    private async Task<Handle> OpenAsync(bool writer, CancellationToken cancellationToken)
    {
        var lease = await storage.LeaseAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var writes = Volatile.Read(ref _writes);
            return new Handle(lease, writer
                ? await lease.Connection.OpenWriteAsync(storage.FullPath(path), create: false, 0, cancellationToken).ConfigureAwait(false)
                : await lease.Connection.OpenReadAsync(storage.FullPath(path), 0, cancellationToken).ConfigureAwait(false))
            { Writes = writes };
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    // What it did stands whether or not it could be closed; the server closes a broken connection's
    private static void Close(Handle handle)
    {
        try
        {
            handle.Content.Dispose();
        }
        catch (TransferException)
        {
        }
        finally
        {
            handle.Lease.Dispose();
        }
    }

    /// <summary>
    /// The file opened once, for one request at a time.
    /// </summary>
    private sealed class Handle(SftpStorage.Lease lease, Stream content)
    {
        public SftpStorage.Lease Lease { get; } = lease;

        public ISftpConnection Connection => Lease.Connection;

        public Stream Content { get; } = content;

        /// <summary>Where the last read ended.</summary>
        public long Position { get; set; }

        /// <summary>How many writes the file had when what it read ahead was read, at least.</summary>
        public int Writes { get; set; }
    }
}
