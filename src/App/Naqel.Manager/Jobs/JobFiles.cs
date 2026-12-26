using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// One job's files, as its engine has them: its work folder and what it saved, in the storage its destination is in.
/// </summary>
internal sealed class JobFiles : IJobFiles
{
    private readonly JobRequest _request;
    private readonly SavedFiles _saved;
    private readonly Func<CancellationToken, Task> _checkStorage;
    private readonly Func<bool> _checkSaved;
    private readonly IStorage? _storage;
    // The folder in the storage that what's saved goes into
    private readonly string _folder;

    private JobFiles(JobRequest request, string workFolder, SavedFiles saved, Func<CancellationToken, Task> checkStorage, Func<bool> checkSaved, IStorage? storage, string folder, string? fileName)
    {
        _request = request;
        _saved = saved;
        _checkStorage = checkStorage;
        _checkSaved = checkSaved;
        _storage = storage;
        _folder = folder;
        WorkFolder = workFolder;
        FileName = fileName;
    }

    public string WorkFolder { get; }

    public string? FileName { get; }

    /// <summary>A job's files.</summary>
    /// <param name="request">The job</param>
    /// <param name="workFolder">Its work folder</param>
    /// <param name="saved">What jobs saved</param>
    /// <param name="routes">Say which storage it saves to</param>
    /// <param name="checkStorage">Throws where what holds the job's location isn't there now</param>
    /// <param name="checkSaved">Says whether what's copied into the storage is read back and compared</param>
    /// <param name="cancellationToken">Stops looking what its destination is</param>
    public static async Task<JobFiles> OpenAsync(JobRequest request, string workFolder, SavedFiles saved, StorageRoutes routes, Func<CancellationToken, Task> checkStorage, Func<bool> checkSaved, CancellationToken cancellationToken)
    {
        if (!routes.TryLocate(request.Destination, out var storage, out var path))
        {
            return new JobFiles(request, workFolder, saved, checkStorage, checkSaved, storage: null, folder: "", fileName: null);
        }
        // As for a transfer: a name that doesn't end as a folder's does is the file's, unless there's a folder of that name
        var isFolder = path.Length == 0 || request.Destination.AbsolutePath.EndsWith('/')
            || await storage.GetAsync(path, cancellationToken).ConfigureAwait(false) is { IsFolder: true };
        return isFolder
            ? new JobFiles(request, workFolder, saved, checkStorage, checkSaved, storage, path, fileName: null)
            : new JobFiles(request, workFolder, saved, checkStorage, checkSaved, storage, SavedFiles.ParentOf(path), path[(path.LastIndexOf('/') + 1)..]);
    }

    public async Task<SavedFile> SaveAsync(string file, string path, string? tag, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (_storage == null)
        {
            throw new TransferException($"Nothing can be saved to {_request.Destination}", TransferErrorKind.Unsupported, side: TransferSide.Target);
        }
        await _checkStorage(cancellationToken).ConfigureAwait(false);
        var target = RelativePath.Combine(_folder, path);
        var length = new FileInfo(file).Length;
        SavedFile saved;
        if (_storage is FileStorage folder && await folder.TryMoveInAsync(file, target, _request.WriteMode, cancellationToken).ConfigureAwait(false) is { } item)
        {
            saved = new SavedFile(path, item.Path, folder.LocalPathOf(item.Path), length) { Tag = tag };
        }
        else
        {
            var result = await Transfer.From(FileSource.At(file)).To(_storage.OpenWrite(target, _request.WriteMode, null)).WithReadBack(_checkSaved())
                .RunAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            var written = result.TargetMetadata.GetValueOrDefault(StorageMetadata.Path) ?? target;
            saved = new SavedFile(path, written, result.Location ?? written, length) { Tag = tag };
        }
        // It's there now, whatever comes, so it's kept as saved
        await _saved.AddAsync(_request.JobId, saved, CancellationToken.None).ConfigureAwait(false);
        File.Delete(file);
        return saved;
    }

    public Task AddAsync(SavedFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        return _saved.AddAsync(_request.JobId, file, cancellationToken);
    }

    public Task<IReadOnlyList<SavedFile>> GetSavedAsync(CancellationToken cancellationToken) => _saved.OfAsync(_request.JobId, cancellationToken);
}
