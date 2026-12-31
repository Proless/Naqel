using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// The files of one transfer, for its engine (<see cref="IEngineHost.OpenFilesAsync"/>): a folder of its own to work in, and those
/// it saved, which Naqel keeps from then on: it deletes them with the transfer where the user wants that, and finds them where the
/// user moves them, also after a restart, and without the engine.
/// </summary>
/// <remarks>
/// An engine saves a file whole, from its folder (<see cref="SaveAsync(string, string, string, IProgress{TransferProgress}, CancellationToken)"/>), or,
/// where its content comes in any order (<see cref="StorageNeeds.RandomAccess"/>), straight where the transfer goes: where files
/// are written anywhere (<see cref="RandomAccess"/>), into an unfinished one with a name of its own
/// (<see cref="CreateAsync"/>), which gets the one asked for once it's whole (<see cref="CompleteAsync"/>), and otherwise
/// from its start to its end (<see cref="SaveAsync(ITransferSource, string, string, IProgress{TransferProgress}, CancellationToken)"/>).
/// </remarks>
public interface ITransferFiles
{
    /// <summary>
    /// The full path of a folder of this computer that's the transfer's own, for what an engine writes itself before it's whole.
    /// It isn't there until the engine asks for room in it (<see cref="ReserveAsync"/>), stays across restarts, and is deleted
    /// once the transfer is complete and doesn't share what it saved anymore (<see cref="TransferStatus.Seeding"/>), or removed.
    /// </summary>
    string WorkFolder { get; }

    /// <summary>
    /// Makes the transfer's folder, if it isn't there yet, and keeps room for what the engine will write into it: ask for it before
    /// writing there, as other transfers share the room, of which there may be little.
    /// </summary>
    /// <param name="length">How many bytes the engine will have there at most, what's there already included, besides those
    /// it asked for before and still has; 0 where it can't say</param>
    /// <param name="cancellationToken">Stops asking</param>
    /// <returns>Gives the room back when it's disposed of; what the transfer has in its folder counts all the same</returns>
    /// <exception cref="TransferException">There isn't room for it now, or the disk or share the folder is on isn't there: let
    /// the transfer fail with it, and Naqel has it wait and go on once that has changed. Or there's never that much
    /// (<see cref="TransferErrorKind.InsufficientStorage"/>), which isn't transient</exception>
    Task<IDisposable> ReserveAsync(long length, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the user wants the transfer's folder used also where the engine could do without, such as to have all of a file there
    /// before it's sent to a server that takes it only in one go. Ask for room for all of it first
    /// (<see cref="ReserveAsync"/>), and where there isn't (<see cref="TransferErrorKind.InsufficientStorage"/>), do without at
    /// once, rather than have the transfer wait for it.
    /// </summary>
    bool PrefersWorkFolder { get; }

    /// <summary>
    /// The name the transfer's destination gives its only file, as <c>clip.mp4</c> for <c>location://films/clip.mp4</c>, or
    /// <c>null</c> where the destination is a folder. A link that's uploaded to names one too, unless it ends with <c>/</c>:
    /// what's saved by that name is what the link stands for, and it takes nothing else.
    /// </summary>
    string? FileName { get; }

    /// <summary>
    /// Puts a whole file from the transfer's folder where the transfer goes, doing with one that's there as the transfer says
    /// (<see cref="TransferRequest.WriteMode"/>), and keeps it as saved. The file isn't in the transfer's folder after that. A folder
    /// location takes it at once where it's on the same disk. Anywhere else, a link that's uploaded to included, it's copied as
    /// Naqel transfers files, over several connections and within the transfer's limits, trying again where that helps; one that
    /// was interrupted, also by a restart, goes on where it stopped when it's saved again, where its storage can.
    /// </summary>
    /// <param name="file">The file's full path</param>
    /// <param name="path">Its path in the folder the transfer saves to, such as <c>My playlist/clip.mp4</c>, or, where the
    /// destination is a file's name, in the folder that's in</param>
    /// <param name="tag">What the engine wants to know of the file later (<see cref="SavedFile.Tag"/>), if anything</param>
    /// <param name="progress">Hears how far it is, where it's copied</param>
    /// <param name="cancellationToken">Stops saving; the file stays in the transfer's folder</param>
    /// <returns>The file as it's saved, with no path in a storage where it was uploaded to a link, or where one that was there
    /// already was left instead (<see cref="SavedFile.Skipped"/>)</returns>
    /// <exception cref="TransferException">It couldn't be saved; it's still in the transfer's folder, to be saved again. Where
    /// another transfer writes the file it's to replace, let the transfer fail with it, and Naqel has it wait for that</exception>
    Task<SavedFile> SaveAsync(string file, string path, string? tag, IProgress<TransferProgress>? progress, CancellationToken cancellationToken);

    /// <summary>
    /// Whether files can be read and written anywhere where the transfer goes (<see cref="CreateAsync"/>), rather than only from
    /// their start to their end, as on a WebDAV server or a link to upload to.
    /// </summary>
    bool RandomAccess { get; }

    /// <summary>
    /// Puts content where the transfer goes as it comes, from its start to its end, in a storage of any kind or to a link that's
    /// uploaded to, and keeps it as saved. There's nothing of it under its name until it's whole, but where a link takes it. It's
    /// read back and compared before that where <see cref="ReadsBack"/> says so, and what comes of an interrupted one is deleted.
    /// </summary>
    /// <param name="content">The content; one that can't be read again (<see cref="SourceInfo.IsRepeatable"/>) isn't sent again
    /// after an error, and one that's still being made says so (<see cref="SourceInfo.MayPause"/>)</param>
    /// <param name="path">The file's path, as with <see cref="SaveAsync(string, string, string, IProgress{TransferProgress}, CancellationToken)"/></param>
    /// <param name="tag">What the engine wants to know of the file later (<see cref="SavedFile.Tag"/>), if anything</param>
    /// <param name="progress">Hears how far it is</param>
    /// <param name="cancellationToken">Stops saving</param>
    /// <returns>The file as it's saved, with no path in a storage where it was uploaded to a link</returns>
    /// <exception cref="TransferException">It couldn't be saved</exception>
    Task<SavedFile> SaveAsync(ITransferSource content, string path, string? tag, IProgress<TransferProgress>? progress, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps a file the engine saved itself, such as with a transfer into the storage (<see cref="IEngineHost.TryLocate"/>).
    /// </summary>
    Task AddAsync(SavedFile file, CancellationToken cancellationToken);

    /// <summary>
    /// The files saved so far, in the order they were begun, where they are now, also by the transfer's runs before a restart.
    /// </summary>
    Task<IReadOnlyList<SavedFile>> GetSavedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Whether a file the engine writes itself is to be read back and compared before it's complete, where the engine knows
    /// what it should hold: always in a storage that isn't a folder of this computer, and there where the user wants it.
    /// </summary>
    bool ReadsBack { get; }

    /// <summary>
    /// Makes an empty file where the transfer goes to read and write anywhere in (<see cref="OpenAsync"/>), under a name of its own
    /// that no listing shows, and keeps it as unfinished: Naqel deletes it with the transfer, whatever becomes of what's whole.
    /// </summary>
    /// <param name="path">The path the file gets in the end, as with <see cref="SaveAsync(string, string, string, IProgress{TransferProgress}, CancellationToken)"/></param>
    /// <param name="tag">What the engine wants to know of the file later (<see cref="SavedFile.Tag"/>), if anything</param>
    /// <param name="cancellationToken">Stops making it</param>
    /// <exception cref="TransferException">It couldn't be made, or there's a file of that name and the transfer is to fail then, or
    /// files can't be written anywhere there (<see cref="RandomAccess"/>)</exception>
    Task<SavedFile> CreateAsync(string path, string? tag, CancellationToken cancellationToken);

    /// <summary>
    /// The files made and not complete yet, where they are now, also by the transfer's runs before a restart.
    /// </summary>
    Task<IReadOnlyList<SavedFile>> GetUnfinishedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Opens one of the transfer's files, or one that was found (<see cref="FindAsync"/>), to read, and an unfinished one to write
    /// too, anywhere in it. Close it before it's completed or deleted.
    /// </summary>
    /// <exception cref="TransferException">It isn't there anymore (<see cref="TransferErrorKind.NotFound"/>), couldn't be
    /// opened, or can only be read from its start, as from some servers (<see cref="TransferErrorKind.Unsupported"/>)</exception>
    Task<IStorageFile> OpenAsync(SavedFile file, bool write, CancellationToken cancellationToken);

    /// <summary>
    /// Opens an unfinished file that was flushed to read what its storage has of it, rather than what this computer still has
    /// in memory, as far as that can be asked for, to compare it with what it should hold (<see cref="ReadsBack"/>).
    /// </summary>
    /// <exception cref="TransferException">It isn't there anymore (<see cref="TransferErrorKind.NotFound"/>), or couldn't be
    /// opened</exception>
    Task<IStorageFile> OpenReadBackAsync(SavedFile file, CancellationToken cancellationToken);

    /// <summary>
    /// Gives an unfinished file, whole, flushed and closed, the name it was made for, doing with one that's there as the transfer
    /// says (<see cref="TransferRequest.WriteMode"/>), and keeps it as saved.
    /// </summary>
    /// <param name="file">The unfinished file</param>
    /// <param name="length">How many bytes it has to have; what's after them is cut off</param>
    /// <param name="cancellationToken">Stops it; the file is still unfinished then, or complete, and not there under its own name anymore</param>
    /// <returns>The file as it's saved</returns>
    /// <exception cref="TransferException">It's shorter (<see cref="TransferErrorKind.Integrity"/>), isn't there anymore
    /// (<see cref="TransferErrorKind.NotFound"/>), or couldn't get its name</exception>
    Task<SavedFile> CompleteAsync(SavedFile file, long length, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes an unfinished file, such as one that isn't needed anymore, and forgets it.
    /// </summary>
    Task DeleteAsync(SavedFile file, CancellationToken cancellationToken);

    /// <summary>
    /// Those of the files that would get <paramref name="paths"/> that are there already, whoever made them, with their
    /// lengths, so that an engine that can tell what they should hold needn't save them again. One that's right is kept with
    /// <see cref="AddAsync"/>.
    /// </summary>
    Task<IReadOnlyList<SavedFile>> FindAsync(IReadOnlyCollection<string> paths, CancellationToken cancellationToken);

    /// <summary>
    /// Forgets those of the transfer's files that aren't there anymore, such as ones the user deleted, and answers them.
    /// </summary>
    Task<IReadOnlyList<SavedFile>> ForgetMissingAsync(CancellationToken cancellationToken);
}

/// <summary>
/// A file a transfer saved.
/// </summary>
/// <param name="Path">Its path within the transfer, as its engine named it, such as <c>My playlist/clip.mp4</c>; empty for a transfer's
/// only file where the engine has no path for it</param>
/// <param name="StoragePath">Its path in the storage the transfer saves to, or in the location it was moved to since
/// (<see cref="LocationName"/>), or <c>null</c> for one that's in none, such as one that was uploaded to a link</param>
/// <param name="Location">Where it is, to show (<see cref="TransferFile.Location"/>), as far as that's known</param>
/// <param name="Length">Its length in bytes, or <c>null</c> when that isn't known</param>
public sealed record SavedFile(string Path, string? StoragePath, string? Location, long? Length)
{
    /// <summary>
    /// The name of the storage location it's in, where the user moved it to another than the transfer saves to, or <c>null</c>
    /// where it's still in that one. An engine keeps it with the file, so that <see cref="ITransferFiles.OpenAsync"/> finds it.
    /// </summary>
    public string? LocationName { get; init; }

    /// <summary>
    /// What the engine wants to know of the file later, in its own words, such as the video it's of.
    /// </summary>
    public string? Tag { get; init; }

    /// <summary>
    /// Whether it was there already and was left (<see cref="TransferWriteMode.Skip"/>), so it isn't the transfer's: it has no path in
    /// a storage, and its <see cref="Location"/> says where it is.
    /// </summary>
    public bool Skipped { get; init; }
}
