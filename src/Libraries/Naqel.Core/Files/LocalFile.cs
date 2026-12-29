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
