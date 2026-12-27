using System;
using System.Buffers;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Naqel.Storage;

namespace Naqel.Files;

/// <summary>
/// A file of this computer, open to be read and written anywhere in it, which others may have open too.
/// </summary>
internal sealed class LocalFile : IStorageFile
{
#if NET8_0_OR_GREATER
    private readonly Microsoft.Win32.SafeHandles.SafeFileHandle _file;

    public LocalFile(string path, bool write) =>
        _file = File.OpenHandle(path, FileMode.Open, AccessOf(write), FileShare.ReadWrite | FileShare.Delete, FileOptions.Asynchronous);

    private async Task<int> ReadSomeAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken) =>
        await RandomAccess.ReadAsync(_file, buffer, position, cancellationToken).ConfigureAwait(false);

    private async Task WriteAllAsync(long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
        await RandomAccess.WriteAsync(_file, content, position, cancellationToken).ConfigureAwait(false);

    private void Flush() => RandomAccess.FlushToDisk(_file);

    public ValueTask DisposeAsync()
    {
        _file.Dispose();
        return default;
    }
#else
    // Without RandomAccess, reads and writes take turns with the one position the file has; with a buffer size of 1, .NET
    // Framework keeps no more than the one byte of a write that has no other
    private readonly FileStream _file;
    private readonly SemaphoreSlim _turns = new(1, 1);

    public LocalFile(string path, bool write) =>
        _file = new FileStream(path, FileMode.Open, AccessOf(write), FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, useAsync: true);

    private Task<int> ReadSomeAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken) => AtAsync(position, async () =>
    {
        var rented = ArrayPool<byte>.Shared.Rent(buffer.Length);
        try
        {
            var read = await _file.ReadAsync(rented, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
            rented.AsMemory(0, read).CopyTo(buffer);
            return read;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }, cancellationToken);

    private Task WriteAllAsync(long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) => AtAsync(position, async () =>
    {
        var bytes = content.ToArray();
        await _file.WriteAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false);
        // With the system, where others who have the file open see it
        _file.Flush();
        return bytes.Length;
    }, cancellationToken);

    private async Task<T> AtAsync<T>(long position, Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _file.Seek(position, SeekOrigin.Begin);
            return await action().ConfigureAwait(false);
        }
        finally
        {
            _turns.Release();
        }
    }

    private void Flush() => _file.Flush(flushToDisk: true);

    public ValueTask DisposeAsync()
    {
        _file.Dispose();
        _turns.Dispose();
        return default;
    }
#endif

    private static FileAccess AccessOf(bool write) => write ? FileAccess.ReadWrite : FileAccess.Read;

    public async Task<int> ReadAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        try
        {
            var read = 0;
            while (read < buffer.Length && await ReadSomeAsync(position + read, buffer.Slice(read), cancellationToken).ConfigureAwait(false) is > 0 and var more)
            {
                read += more;
            }
            return read;
        }
        catch (IOException ex)
        {
            throw Failed(ex, TransferSide.Source);
        }
    }

    public async Task WriteAsync(long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        try
        {
            await WriteAllAsync(position, content, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            throw Failed(ex, TransferSide.Target);
        }
    }

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        try
        {
            // The system can't be stopped once it flushes, but whoever waits for it can
            await Task.Run(() =>
            {
                Flush();
                return true;
            }, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            throw Failed(ex, TransferSide.Target);
        }
    }

    // As the engine takes one it gets from a file: what isn't known not to go away may, such as a share's
    private static TransferException Failed(IOException ex, TransferSide side) =>
        FileErrors.Map(ex, side) ?? new TransferException(ex.Message, TransferErrorKind.Network, isTransient: true, side, innerException: ex);
}
