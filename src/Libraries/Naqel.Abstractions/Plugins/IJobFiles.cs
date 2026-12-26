using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// The files of one job, for its engine (<see cref="IEngineHost.OpenFilesAsync"/>): a folder of its own to work in, and those
/// it saved, which Naqel keeps from then on: it deletes them with the job where the user wants that, and finds them where the
/// user moves them, also after a restart, and without the engine.
/// </summary>
public interface IJobFiles
{
    /// <summary>
    /// The full path of a folder of this computer that's the job's own, for what an engine writes itself before it's whole.
    /// It isn't there until the engine makes it, stays across restarts, and is deleted once the job is complete or removed.
    /// </summary>
    string WorkFolder { get; }

    /// <summary>
    /// The name the job's destination gives its only file, as <c>clip.mp4</c> for <c>location://films/clip.mp4</c>, or
    /// <c>null</c> where the destination is a folder.
    /// </summary>
    string? FileName { get; }

    /// <summary>
    /// Puts a whole file from the job's folder where the job goes, doing with one that's there as the job says
    /// (<see cref="JobRequest.WriteMode"/>), and keeps it as saved. The file isn't in the job's folder after that. A folder
    /// location takes it at once where it's on the same disk; to any other storage it's copied.
    /// </summary>
    /// <param name="file">The file's full path</param>
    /// <param name="path">Its path in the folder the job saves to, such as <c>My playlist/clip.mp4</c>, or, where the
    /// destination is a file's name, in the folder that's in</param>
    /// <param name="tag">What the engine wants to know of the file later (<see cref="SavedFile.Tag"/>), if anything</param>
    /// <param name="cancellationToken">Stops saving; the file stays in the job's folder</param>
    /// <exception cref="TransferException">It couldn't be saved</exception>
    Task<SavedFile> SaveAsync(string file, string path, string? tag, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps a file the engine saved itself, such as with a transfer into the storage (<see cref="IEngineHost.TryLocate"/>).
    /// </summary>
    Task AddAsync(SavedFile file, CancellationToken cancellationToken);

    /// <summary>
    /// The files saved so far, in that order, where they are now, also by the job's runs before a restart.
    /// </summary>
    Task<IReadOnlyList<SavedFile>> GetSavedAsync(CancellationToken cancellationToken);
}

/// <summary>
/// A file a job saved.
/// </summary>
/// <param name="Path">Its path within the job, as its engine named it, such as <c>My playlist/clip.mp4</c>; empty for a job's
/// only file where the engine has no path for it</param>
/// <param name="StoragePath">Its path in the storage the job saves to, or <c>null</c> for one that's in none, such as one that
/// was uploaded to a link</param>
/// <param name="Location">Where it is, to show (<see cref="JobFile.Location"/>), as far as that's known</param>
/// <param name="Length">Its length in bytes, or <c>null</c> when that isn't known</param>
public sealed record SavedFile(string Path, string? StoragePath, string? Location, long? Length)
{
    /// <summary>
    /// What the engine wants to know of the file later, in its own words, such as the video it's of.
    /// </summary>
    public string? Tag { get; init; }
}
