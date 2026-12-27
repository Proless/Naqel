using System;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Storage;

/// <summary>
/// A storage whose files can be read and written anywhere in them, in any order, such as for a torrent, whose pieces come as
/// its peers have them.
/// </summary>
/// <remarks>
/// What's written this way is there under the name it's opened by, whole or not. So a new file is made by the storage's
/// target (<see cref="IStorage.OpenWrite"/>), whose session gives it a name of its own, which its metadata say
/// (<see cref="StorageMetadata.PartialPath"/>), and the file's once it's whole.
/// </remarks>
public interface IStorageRandomAccess
{
    /// <summary>
    /// Opens the file at <paramref name="path"/>, also one that isn't listed as it's unfinished.
    /// </summary>
    /// <param name="path">The file</param>
    /// <param name="write">Whether it's written too</param>
    /// <param name="cancellationToken">Stops opening</param>
    /// <exception cref="TransferException">There's no such file (<see cref="TransferErrorKind.NotFound"/>), or it
    /// couldn't be opened</exception>
    Task<IStorageFile> OpenAsync(string path, bool write, CancellationToken cancellationToken);
}

/// <summary>
/// A file of a storage, open to be read and, if it was opened for that, written anywhere in it. Several reads and writes may
/// run at once.
/// </summary>
public interface IStorageFile : IAsyncDisposable
{
    /// <summary>
    /// Reads from <paramref name="position"/> on until <paramref name="buffer"/> is full or the file ends.
    /// </summary>
    /// <returns>How many bytes were read: fewer than asked for only where the file ends, 0 from there on</returns>
    /// <exception cref="TransferException">It couldn't be read</exception>
    Task<int> ReadAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="content"/> at <paramref name="position"/>, also after the file's end, which then has zeros up to
    /// there.
    /// </summary>
    /// <exception cref="TransferException">It couldn't be written</exception>
    Task WriteAsync(long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <summary>
    /// Has what was written so far on the storage's disk, as far as the storage can.
    /// </summary>
    /// <exception cref="TransferException">What was written since the last time may not be there</exception>
    Task FlushAsync(CancellationToken cancellationToken);
}
