using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Sftp;

/// <summary>
/// An open connection to an SFTP server, in what <see cref="SftpStorage"/> asks of it, with the server's paths as they
/// are on the server. Its errors are <see cref="TransferException"/>s of the matching kind; <see cref="SshNetConnection"/>
/// is the real one, and the tests have one in memory.
/// </summary>
internal interface ISftpConnection : IDisposable
{
    /// <summary>Whether it's still open; not once it's disposed.</summary>
    bool IsConnected { get; }

    /// <summary>The file or folder at <paramref name="path"/>, following links, or <c>null</c> when there's none.</summary>
    Task<SftpEntry?> GetAsync(string path, CancellationToken cancellationToken);

    /// <summary>What's in the folder <paramref name="path"/>, following links, without <c>.</c> and <c>..</c>.</summary>
    Task<IReadOnlyList<SftpEntry>> ListAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// What's in the folder <paramref name="path"/> itself, for deleting it: a link is never a folder, wherever it leads, and
    /// one that leads nowhere is there too.
    /// </summary>
    Task<IReadOnlyList<SftpOwnEntry>> ListOwnAsync(string path, CancellationToken cancellationToken);

    /// <summary>The file at <paramref name="path"/>, open for reading from <paramref name="offset"/>.</summary>
    Task<Stream> OpenReadAsync(string path, long offset, CancellationToken cancellationToken);

    /// <summary>
    /// The file at <paramref name="path"/>, open for writing at <paramref name="offset"/>: made anew, empty, when
    /// <paramref name="create"/>, which fails when there's one; otherwise as it is.
    /// </summary>
    Task<Stream> OpenWriteAsync(string path, bool create, long offset, CancellationToken cancellationToken);

    /// <summary>Sets when the file at <paramref name="path"/> last changed.</summary>
    Task SetModifiedAsync(string path, DateTimeOffset modified, CancellationToken cancellationToken);

    /// <summary>
    /// The room on the file system <paramref name="path"/> is on, in bytes, or <c>null</c> where the server can't say
    /// (OpenSSH's <c>statvfs</c>).
    /// </summary>
    Task<(long Available, long Total)?> GetSpaceAsync(string path, CancellationToken cancellationToken);

    /// <summary>Makes the folder <paramref name="path"/>, whose parent is there.</summary>
    Task CreateFolderAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the file at <paramref name="path"/>, following links, so only for one that's Naqel's own; any other is deleted
    /// as <see cref="ListOwnAsync"/> lists it.
    /// </summary>
    Task DeleteFileAsync(string path, CancellationToken cancellationToken);

    /// <summary>Deletes the empty folder at <paramref name="path"/>, which isn't a link.</summary>
    Task DeleteFolderAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Moves what's at <paramref name="from"/> itself to <paramref name="to"/>, a link rather than what it leads to, which fails
    /// when something is there on most servers.
    /// </summary>
    Task MoveAsync(string from, string to, CancellationToken cancellationToken);

    /// <summary>
    /// Renames <paramref name="from"/>, following links, so only for a file that's Naqel's own, to <paramref name="to"/>, which fails
    /// when something is there on most servers; with <paramref name="replace"/>, over a file that's there, at once, which throws <see cref="NotSupportedException"/> where the server can't (OpenSSH's
    /// <c>posix-rename</c>).
    /// </summary>
    Task RenameAsync(string from, string to, bool replace, CancellationToken cancellationToken);
}

/// <summary>
/// A file or folder on the server.
/// </summary>
/// <param name="Name">Its name</param>
/// <param name="IsFolder">Whether it's a folder</param>
/// <param name="Size">A file's length in bytes</param>
/// <param name="Modified">When it last changed</param>
internal sealed record SftpEntry(string Name, bool IsFolder, long Size, DateTimeOffset Modified);

/// <summary>
/// What a folder on the server holds itself: a file, a folder or a link, which is no folder wherever it leads.
/// </summary>
/// <param name="Name">Its name</param>
/// <param name="IsFolder">Whether it's a folder</param>
/// <param name="DeleteAsync">Deletes it, a folder only once it's empty, and never what a link leads to</param>
internal sealed record SftpOwnEntry(string Name, bool IsFolder, Func<CancellationToken, Task> DeleteAsync);
