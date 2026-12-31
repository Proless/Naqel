using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Smb;

/// <summary>
/// An open connection to a share on an SMB server, in what <see cref="SmbStorage"/> asks of it, with paths from the
/// share's top, separated by <c>/</c>, empty for the top itself. One lease has it at a time. Its errors are
/// <see cref="TransferException"/>s of the matching kind; <see cref="SmbLibraryConnection"/> is the real one, and the
/// tests have one in memory.
/// </summary>
internal interface ISmbConnection : IDisposable
{
    /// <summary>Whether it can still be used; not after a request that got no answer.</summary>
    bool IsConnected { get; }

    /// <summary>The file or folder at <paramref name="path"/>, whatever its case, or <c>null</c> when there's none.</summary>
    Task<SmbEntry?> GetAsync(string path, CancellationToken cancellationToken);

    /// <summary>What's in the folder <paramref name="path"/>, without <c>.</c> and <c>..</c>.</summary>
    Task<IReadOnlyList<SmbEntry>> ListAsync(string path, CancellationToken cancellationToken);

    /// <summary>The file at <paramref name="path"/>, open as <paramref name="mode"/> says, while others may have it open too.</summary>
    Task<ISmbFile> OpenAsync(string path, SmbOpenMode mode, CancellationToken cancellationToken);

    /// <summary>The file at <paramref name="path"/> in <paramref name="share"/>, this one or another of the server's, open to be read.</summary>
    Task<ISmbFile> OpenInShareAsync(string share, string path, CancellationToken cancellationToken);

    /// <summary>The room for this user on the disk the folder <paramref name="path"/> is on, in bytes, or <c>null</c> where the server can't say.</summary>
    Task<(long Available, long Total)?> GetSpaceAsync(string path, CancellationToken cancellationToken);

    /// <summary>Makes the folder <paramref name="path"/>, whose parent is there; one that's there already stays.</summary>
    Task CreateFolderAsync(string path, CancellationToken cancellationToken);

    /// <summary>Deletes the file, the empty folder, or the link to one, that <paramref name="entry"/> at <paramref name="path"/> is.</summary>
    Task DeleteAsync(string path, SmbEntry entry, CancellationToken cancellationToken);

    /// <summary>
    /// Renames <paramref name="from"/> to <paramref name="to"/>, at once: over a file that's there with
    /// <paramref name="replace"/>, and otherwise failing as <see cref="TransferErrorKind.AlreadyExists"/>.
    /// </summary>
    Task RenameAsync(string from, string to, bool replace, CancellationToken cancellationToken);
}

/// <summary>
/// A file open on the server.
/// </summary>
internal interface ISmbFile
{
    /// <summary>At most <paramref name="count"/> bytes from <paramref name="offset"/> on; none at the file's end.</summary>
    Task<byte[]> ReadAsync(long offset, int count, CancellationToken cancellationToken);

    /// <summary>Writes all of <paramref name="content"/> at <paramref name="offset"/>; the server has it once this returns.</summary>
    Task WriteAsync(long offset, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <summary>
    /// Has the server copy at most <paramref name="count"/> bytes at <paramref name="offset"/> of <paramref name="from"/>, open
    /// on the same connection, to the same place in this one.
    /// </summary>
    /// <returns>How many it copied; none when it can't</returns>
    Task<int> CopyAsync(ISmbFile from, long offset, int count, CancellationToken cancellationToken);

    /// <summary>
    /// Has the server put what was written to the file on its disk, also what other connections wrote.
    /// </summary>
    /// <returns><c>false</c> when the server refused: it can't, or it couldn't</returns>
    Task<bool> FlushAsync(CancellationToken cancellationToken);

    /// <summary>How many bytes the file has.</summary>
    Task<long> GetLengthAsync(CancellationToken cancellationToken);

    /// <summary>Makes the file <paramref name="length"/> bytes long.</summary>
    Task SetLengthAsync(long length, CancellationToken cancellationToken);

    /// <summary>Sets when the file last changed, which no write after it changes until it's closed.</summary>
    Task SetModifiedAsync(DateTimeOffset modified, CancellationToken cancellationToken);

    /// <summary>Closes it, also on a connection that broke, where the server does; never fails.</summary>
    Task CloseAsync();
}

/// <summary>
/// What a file is opened for.
/// </summary>
internal enum SmbOpenMode
{
    /// <summary>To read one that's there.</summary>
    Read,

    /// <summary>To write into one that's there.</summary>
    Write,

    /// <summary>To read one that's there and write into it.</summary>
    ReadWrite,

    /// <summary>To write one made anew, empty; it fails as <see cref="TransferErrorKind.AlreadyExists"/> when there's one.</summary>
    Create
}

/// <summary>
/// A file or folder on the server.
/// </summary>
/// <param name="Name">Its name, in the case it has</param>
/// <param name="IsFolder">Whether it's a folder</param>
/// <param name="Size">A file's length in bytes</param>
/// <param name="Modified">When it last changed</param>
/// <param name="IsLink">Whether it only leads elsewhere, as a junction on Windows does</param>
internal sealed record SmbEntry(string Name, bool IsFolder, long Size, DateTimeOffset Modified, bool IsLink = false);
