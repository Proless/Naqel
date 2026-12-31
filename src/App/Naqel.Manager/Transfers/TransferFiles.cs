using System.Collections.Concurrent;
using System.Diagnostics;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// One transfer's files, as its engine has them: its work folder, what it's writing and what it saved, in the storage its
/// destination is in.
/// </summary>
internal sealed class TransferFiles : ITransferFiles
{
    // A few files in a folder are looked for one by one, more by listing it
    private const int FewInFolder = 3;
    private const int LookedForAtOnce = 6;
    // Where among the engine's state a file's delivery keeps how far it is, under a key no engine's starts with
    private const string DeliveryKey = "naqel.delivery:";

    private readonly TransferRequest _request;
    private readonly TransferFileParts _parts;
    private readonly SavedFileList _files;
    private readonly Func<CancellationToken, Task> _checkStorage;
    private readonly IStorage? _storage;
    // Where the destination is a link: what writes to it
    private readonly NaqelEngine? _writer;
    // The folder in the storage that what's saved goes into
    private readonly string _folder;

    private TransferFiles(TransferRequest request, TransferFileParts parts, Func<CancellationToken, Task> checkStorage, IStorage? storage, string folder, string? fileName, NaqelEngine? writer = null)
    {
        _request = request;
        _parts = parts;
        _files = parts.Saved.ListOf(request.TransferId);
        _checkStorage = checkStorage;
        _storage = storage;
        _writer = writer;
        _folder = folder;
        WorkFolder = parts.WorkFolders.Of(request.TransferId);
        FileName = fileName;
    }

    // What the storage does with a file that's there
    private WriteMode Mode => _request.WriteMode.ForStorage();

    public string WorkFolder { get; }

    public bool PrefersWorkFolder => _parts.PrefersWorkFolder();

    public string? FileName { get; }

    public bool RandomAccess => _storage is IStorageRandomAccess;

    public bool ReadsBack => _storage is not ILocalStorage || _parts.CheckSaved();

    /// <summary>A transfer's files.</summary>
    /// <param name="request">The transfer</param>
    /// <param name="parts">What the manager has for it</param>
    /// <param name="checkStorage">Throws where what holds the transfer's location isn't there now</param>
    /// <param name="cancellationToken">Stops looking what its destination is</param>
    public static async Task<TransferFiles> OpenAsync(TransferRequest request, TransferFileParts parts, Func<CancellationToken, Task> checkStorage, CancellationToken cancellationToken)
    {
        if (!parts.Routes.TryLocate(request.Destination, out var storage, out var path))
        {
            return new TransferFiles(request, parts, checkStorage, storage: null, folder: "", NameOf(request.Destination), parts.Routes.WriterTo(request.Destination));
        }
        // As for a transfer: a name that doesn't end as a folder's does is the file's, unless there's a folder of that name
        var isFolder = path.Length == 0 || request.Destination.AbsolutePath.EndsWith('/')
            || await storage.GetAsync(path, cancellationToken).ConfigureAwait(false) is { IsFolder: true };
        return isFolder
            ? new TransferFiles(request, parts, checkStorage, storage, path, fileName: null)
            : new TransferFiles(request, parts, checkStorage, storage, SavedFiles.ParentOf(path), path[(path.LastIndexOf('/') + 1)..]);
    }

    public Task<IDisposable> ReserveAsync(long length, CancellationToken cancellationToken) => _parts.WorkFolders.ReserveAsync(_request.TransferId, length, cancellationToken);

    /// <summary>Whether its work folder can be used now, or could be where it isn't made yet.</summary>
    public async Task<bool> HasWorkFolderAsync(CancellationToken cancellationToken) => await _parts.WorkFolders.MissingAsync(_request.TransferId, fresh: false, cancellationToken).ConfigureAwait(false) == null;

    public async Task<SavedFile> SaveAsync(string file, string path, string? tag, IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        ArgumentException.ThrowIfNullOrEmpty(path);
        var source = FileSource.At(file);
        var info = await source.GetInfoAsync(cancellationToken).ConfigureAwait(false);
        var (target, within) = await TargetOfAsync(path, info, cancellationToken).ConfigureAwait(false);
        var skips = _request.WriteMode == TransferWriteMode.Skip;
        (target, var claim) = await _parts.Written.ClaimAsync(_request.TransferId, _request.Destination, target, info, skips, cancellationToken).ConfigureAwait(false);
        using var claimed = claim;
        if (skips && within != null && TargetFile.Of(target, _request.Destination, info) is { } there && await there.FindAsync(cancellationToken).ConfigureAwait(false) is { IsFolder: false } found)
        {
            var left = Skipped(path, found) with { Tag = tag };
            await KeepAsync(left, partial: null, cancellationToken).ConfigureAwait(false);
            File.Delete(file);
            return left;
        }
        SavedFile saved;
        string? partial = null;
        if (target is StorageTarget { Storage: FileStorage folder } inFolder && await folder.TryMoveInAsync(file, inFolder.Path, inFolder.Mode, cancellationToken).ConfigureAwait(false) is { } item)
        {
            saved = new SavedFile(path, item.Path, folder.LocalPathOf(item.Path), info.Length) { Tag = tag };
        }
        else
        {
            var result = await DeliverAsync(source, target, path, progress, cancellationToken).ConfigureAwait(false);
            saved = SavedAs(result, path, target is StorageTarget stored ? stored.Path : within, tag);
            partial = PartialOf(result);
        }
        await KeepAsync(saved, partial, cancellationToken).ConfigureAwait(false);
        File.Delete(file);
        return saved;
    }

    public async Task<SavedFile> SaveAsync(ITransferSource content, string path, string? tag, IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrEmpty(path);
        var (target, within) = await TargetOfAsync(path, await content.GetInfoAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        var result = await Transfer.From(content).To(Noted(target, path)).WithReadBack(ReadsBack).RunAsync(progress, cancellationToken: cancellationToken).ConfigureAwait(false);
        var saved = SavedAs(result, path, within, tag);
        await KeepAsync(saved, PartialOf(result), cancellationToken).ConfigureAwait(false);
        return saved;
    }

    // What writes a file where the transfer goes, and its path in the storage there, if it's one
    private async Task<(ITransferTarget Target, string? Within)> TargetOfAsync(string path, SourceInfo info, CancellationToken cancellationToken)
    {
        if (_writer != null)
        {
            return (await _writer.TargetForAsync(_request, path == FileName ? "" : path, info, cancellationToken).ConfigureAwait(false), null);
        }
        var storage = await StorageAsync(cancellationToken).ConfigureAwait(false);
        var within = RelativePath.Combine(_folder, path);
        return (new StorageTarget(storage, within, Mode, storage.OpenWrite(within, Mode, info)), within);
    }

    // Moves a file as Naqel's own engine does, within the transfer's limits, and goes on where it stopped before
    private async Task<TransferResult> DeliverAsync(ITransferSource source, ITransferTarget target, string path, IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        var operation = (_parts.Routes.Engine?.Client.From(source) ?? Transfer.From(source)).To(Noted(target, path))
            .WithCheckpointStore(new EngineStateCheckpointStore(_parts.State, _request.TransferId, DeliveryKey + path))
            .WithReadBack(_parts.Routes.Engine?.ReadBack ?? _parts.CheckSaved())
            .Build();
        using var limited = _parts.Deliveries.Add(_request.TransferId, operation);
        return await operation.RunAsync(progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Has a transfer's target note the partial file each of its sessions writes, so it's found where the transfer couldn't
    /// delete it, as when Naqel stopped at once, or the server went on with an upload for a while. Those of earlier transfers
    /// of the file are deleted when it's written from its start, and once more when it's saved (<see cref="KeepAsync"/>), or with the
    /// transfer.
    /// </summary>
    /// <param name="target">What writes the file into the transfer's storage</param>
    /// <param name="path">The file's path in the transfer</param>
    public ITransferTarget Noted(ITransferTarget target, string path) => _storage == null ? target : new NotedTarget(this, target, path);

    /// <summary>Keeps a file as saved, and deletes what earlier transfers of it left.</summary>
    /// <param name="file">The file</param>
    /// <param name="partial">The partial file it was written into, if it was noted</param>
    /// <param name="cancellationToken">Leaves the rest for when the transfer is removed</param>
    public async Task KeepAsync(SavedFile file, string? partial, CancellationToken cancellationToken)
    {
        // It's there now, whatever comes, so it's kept as saved
        await _files.AddAsync(new TransferFileEntry(file), partial, CancellationToken.None).ConfigureAwait(false);
        try
        {
            await DeleteLeftoversAsync(file.Path, isSaved: true, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The file is saved all the same
        }
    }

    /// <summary>A file that was there already and is left, as one of the transfer's that's in no storage, so nothing deletes it.</summary>
    /// <param name="path">The file's path in the transfer</param>
    /// <param name="there">The file that's there</param>
    public SavedFile Skipped(string path, StorageItem there) =>
        new(path, null, Path.IsPathFullyQualified(there.Path) || _storage == null ? there.Path
            : _storage is ILocalStorage folder ? folder.LocalPathOf(there.Path) : ShownAt(there.Path), there.Size)
        { Skipped = true };

    /// <summary>Keeps files that were moved without being copied as saved.</summary>
    public Task KeepMovedAsync(IEnumerable<SavedFile> files) => _files.AddManyAsync(files.Select(file => new TransferFileEntry(file)), CancellationToken.None);

    /// <summary>Forgets that a file was saved, so it's saved again.</summary>
    public Task ForgetAsync(string path) => _files.ChangeAsync(kept => !kept.IsUnfinished && kept.File.Path == path ? null : kept, CancellationToken.None);

    /// <summary>A file in the transfer's storage as it's shown to the user.</summary>
    public string ShownAt(string storagePath) => _request.Destination.Scheme == StorageLocations.Scheme ? _parts.Saved.ShownAt(_request.Destination.Host, storagePath) : storagePath;

    /// <summary>The partial file a transfer wrote into, where its target says that.</summary>
    public static string? PartialOf(TransferResult result) => result.TargetMetadata.GetValueOrDefault(StorageMetadata.PartialPath);

    // Deletes the partial files noted for a file. A server may finish an upload only after its file was deleted, so they're
    // noted until the file is saved
    private async Task DeleteLeftoversAsync(string path, bool isSaved, CancellationToken cancellationToken)
    {
        if (_storage is not IStorageDelete deleter)
        {
            return;
        }
        foreach (var left in (await _files.GetAsync(cancellationToken).ConfigureAwait(false)).Where(kept => kept.IsPartial && kept.File.Path == path))
        {
            var partial = PathOf(left.File);
            try
            {
                await SavedFiles.DeleteUnfinishedAsync(deleter, partial, cancellationToken).ConfigureAwait(false);
                if (isSaved)
                {
                    await _files.ReplaceUnfinishedAsync(partial, null, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (TransferException ex)
            {
                // Nothing a file fails for
                Trace.TraceWarning($"The partial file {partial} of the transfer {_request.TransferId} couldn't be deleted: {ex.Message}");
            }
        }
    }

    public Task AddAsync(SavedFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        return _files.AddAsync(new TransferFileEntry(file), insteadOf: null, cancellationToken);
    }

    public async Task<IReadOnlyList<SavedFile>> GetSavedAsync(CancellationToken cancellationToken) => await GetAsync(unfinished: false, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<SavedFile>> GetUnfinishedAsync(CancellationToken cancellationToken) => await GetAsync(unfinished: true, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<SavedFile>> FindAsync(IReadOnlyCollection<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (_writer != null)
        {
            // Nothing says what a link has
            return [];
        }
        var storage = await StorageAsync(cancellationToken).ConfigureAwait(false);
        var found = new ConcurrentDictionary<string, StorageItem>(StringComparer.Ordinal);
        var folders = paths.GroupBy(path => SavedFiles.ParentOf(RelativePath.Combine(_folder, path)), StringComparer.Ordinal);
        await Parallel.ForEachAsync(folders, new ParallelOptions { MaxDegreeOfParallelism = LookedForAtOnce, CancellationToken = cancellationToken }, async (folder, token) =>
        {
            var wanted = folder.ToList();
            var there = wanted.Count > FewInFolder ? await ListAsync(storage, folder.Key, token).ConfigureAwait(false) : null;
            foreach (var path in wanted)
            {
                // As it's called, or as it was saved where its storage doesn't take that name
                foreach (var name in new[] { path, SafePathOf(path) }.OfType<string>().Distinct(StringComparer.Ordinal))
                {
                    var item = there != null ? there.GetValueOrDefault(NameOf(name))
                        : await storage.GetAsync(RelativePath.Combine(_folder, name), token).ConfigureAwait(false);
                    if (item is { IsFolder: false })
                    {
                        found[path] = item;
                        break;
                    }
                }
            }
        }).ConfigureAwait(false);
        return [.. paths.Where(found.ContainsKey).Select(path => new SavedFile(path, found[path].Path, ShownAt(storage, found[path].Path), found[path].Size))];
    }

    public async Task<SavedFile> CreateAsync(string path, string? tag, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var storage = await StorageAsync(cancellationToken).ConfigureAwait(false);
        _ = RandomAccessOf(storage);
        await using var session = await CreateAsync(storage, RelativePath.Combine(_folder, path), cancellationToken).ConfigureAwait(false);
        var partial = session.Metadata.GetValueOrDefault(StorageMetadata.PartialPath) ?? throw NotAnywhere(storage);
        var file = new SavedFile(path, partial, null, null) { Tag = tag };
        await _files.AddAsync(new TransferFileEntry(file, IsUnfinished: true), insteadOf: null, CancellationToken.None).ConfigureAwait(false);
        return file;
    }

    private async Task<ITargetSession> CreateAsync(IStorage storage, string within, CancellationToken cancellationToken)
    {
        var made = (storage, within, Mode);
        var target = _files.FailedToCreate.TryRemove(made, out var failed) ? failed : storage.OpenWrite(within, Mode, null);
        try
        {
            return await target.OpenAsync(new TargetOpenRequest(new SourceInfo()), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _files.FailedToCreate[made] = target;
            throw;
        }
    }

    public async Task<IStorageFile> OpenAsync(SavedFile file, bool write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var storage = await StorageOfAsync(file, cancellationToken).ConfigureAwait(false);
        return !write && storage is not IStorageRandomAccess
            ? await RangeFile.OpenAsync(storage, PathOf(file), cancellationToken).ConfigureAwait(false)
            : await RandomAccessOf(storage).OpenAsync(PathOf(file), write, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IStorageFile> OpenReadBackAsync(SavedFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var storage = await StorageAsync(cancellationToken).ConfigureAwait(false);
        // A folder's system may still have in memory what isn't on its disk
        return storage is ILocalStorage && await OpenSessionAsync(storage, file.Path, PathOf(file), length: null, cancellationToken).ConfigureAwait(false) is IVerifiableSession session
            ? new ReadBackFile(session)
            : await OpenAsync(file, write: false, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SavedFile> CompleteAsync(SavedFile file, long length, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var storage = await StorageAsync(cancellationToken).ConfigureAwait(false);
        var unfinished = PathOf(file);
        await using var session = await OpenSessionAsync(storage, file.Path, unfinished, length, cancellationToken).ConfigureAwait(false);
        await session.CompleteAsync(cancellationToken).ConfigureAwait(false);
        var written = session.Metadata.GetValueOrDefault(StorageMetadata.Path) ?? RelativePath.Combine(_folder, file.Path);
        var saved = file with { StoragePath = written, Location = session.Location ?? written, Length = length };
        await _files.ReplaceUnfinishedAsync(unfinished, new TransferFileEntry(saved), CancellationToken.None).ConfigureAwait(false);
        return saved;
    }

    public async Task DeleteAsync(SavedFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var storage = await StorageOfAsync(file, cancellationToken).ConfigureAwait(false);
        var path = PathOf(file);
        await SavedFiles.DeleteUnfinishedAsync(storage as IStorageDelete ?? throw CantDelete(storage), path, cancellationToken).ConfigureAwait(false);
        await _files.ReplaceUnfinishedAsync(path, null, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SavedFile>> ForgetMissingAsync(CancellationToken cancellationToken)
    {
        if (_writer != null)
        {
            return [];
        }
        _ = await StorageAsync(cancellationToken).ConfigureAwait(false);
        var missing = new ConcurrentDictionary<TransferFileEntry, bool>();
        await Parallel.ForEachAsync((await _files.GetAsync(cancellationToken).ConfigureAwait(false)).Where(kept => kept.File.StoragePath != null && !kept.IsPartial),
            new ParallelOptions { MaxDegreeOfParallelism = LookedForAtOnce, CancellationToken = cancellationToken }, async (kept, token) =>
            {
                if (!await IsThereAsync(await StorageOfAsync(kept.File, token).ConfigureAwait(false), kept, token).ConfigureAwait(false))
                {
                    missing[kept] = true;
                }
            }).ConfigureAwait(false);
        // Not where it only went away while they were looked for
        await _checkStorage(cancellationToken).ConfigureAwait(false);
        await _files.ChangeAsync(kept => missing.ContainsKey(kept) ? null : kept, CancellationToken.None).ConfigureAwait(false);
        return [.. missing.Keys.Select(kept => kept.File)];
    }

    private static async Task<bool> IsThereAsync(IStorage storage, TransferFileEntry kept, CancellationToken cancellationToken)
    {
        if (!kept.IsUnfinished)
        {
            return await storage.GetAsync(kept.File.StoragePath!, cancellationToken).ConfigureAwait(false) is { IsFolder: false };
        }
        // Nothing shows an unfinished one, but it can be opened, unless the location had another storage when it was made
        if (storage is not IStorageRandomAccess files)
        {
            return false;
        }
        try
        {
            await using var file = await files.OpenAsync(kept.File.StoragePath!, write: false, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.NotFound)
        {
            return false;
        }
    }

    private async Task<IReadOnlyList<SavedFile>> GetAsync(bool unfinished, CancellationToken cancellationToken) =>
        [.. (await _files.GetAsync(cancellationToken).ConfigureAwait(false)).Where(kept => kept.IsUnfinished == unfinished && !kept.IsPartial).Select(kept => kept.File)];

    // What a transfer wrote, at the path in the storage it says, or was asked for; at none for one that was uploaded to a link
    private static SavedFile SavedAs(TransferResult result, string path, string? within, string? tag)
    {
        var written = within == null ? null : result.TargetMetadata.GetValueOrDefault(StorageMetadata.Path) ?? within;
        return new SavedFile(path, written, result.Location ?? written, result.Transferred) { Tag = tag };
    }

    // The storage the transfer saves to, once what holds it is there
    private async Task<IStorage> StorageAsync(CancellationToken cancellationToken)
    {
        if (_storage == null)
        {
            throw new TransferException($"Nothing can be saved to {_request.Destination}", TransferErrorKind.Unsupported, side: TransferSide.Target);
        }
        await _checkStorage(cancellationToken).ConfigureAwait(false);
        return _storage;
    }

    // The storage one of its files is in, which may be another the user moved it to
    private async Task<IStorage> StorageOfAsync(SavedFile file, CancellationToken cancellationToken)
    {
        if (file.LocationName is not { } name)
        {
            return await StorageAsync(cancellationToken).ConfigureAwait(false);
        }
        var location = StorageLocations.UriOf(name);
        if (!_parts.Routes.TryLocate(location, out var storage, out _))
        {
            throw new TransferException($"There's no storage location '{name}'", TransferErrorKind.NotFound, side: TransferSide.Target);
        }
        await _parts.CheckStorage(location, cancellationToken).ConfigureAwait(false);
        return storage;
    }

    // A file's own unfinished one, which gets the file's name once it's whole
    private Task<ITargetSession> OpenSessionAsync(IStorage storage, string path, string unfinished, long? length, CancellationToken cancellationToken) =>
        SavedFiles.OpenSessionAsync(storage, RelativePath.Combine(_folder, path), Mode, unfinished, length, cancellationToken);

    private static async Task<Dictionary<string, StorageItem>> ListAsync(IStorage storage, string folder, CancellationToken cancellationToken)
    {
        var items = new Dictionary<string, StorageItem>(storage.Capabilities.IgnoresCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        try
        {
            await foreach (var item in storage.ListAsync(folder, recursive: false, cancellationToken).ConfigureAwait(false))
            {
                items[NameOf(item.Path)] = item;
            }
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.NotFound)
        {
            // Then none of them is there either
        }
        return items;
    }

    /// <summary>A path as a storage has it that doesn't take every name, or <c>null</c> where nothing is left of one.</summary>
    internal static string? SafePathOf(string path)
    {
        var segments = RelativePath.Split(path).Select(PathPattern.SafeName).ToList();
        return segments.Contains(null) ? null : string.Join('/', segments);
    }

    private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    // The file a link stands for, unless that's a folder
    private static string? NameOf(Uri link)
    {
        if (!link.IsAbsoluteUri || NameOf(link.AbsolutePath) is not { Length: > 0 } name)
        {
            return null;
        }
        var plain = Uri.UnescapeDataString(name);
        return RelativePath.IsValid(plain) && !plain.Contains('/', StringComparison.Ordinal) ? plain : name;
    }

    private static string PathOf(SavedFile file) => file.StoragePath ?? throw new ArgumentException($"The file '{file.Path}' isn't in a storage", nameof(file));

    private static string ShownAt(IStorage storage, string path) => storage is ILocalStorage folder ? folder.LocalPathOf(path) : path;

    private static IStorageRandomAccess RandomAccessOf(IStorage storage) => storage as IStorageRandomAccess ?? throw NotAnywhere(storage);

    private static TransferException NotAnywhere(IStorage storage) =>
        new($"Files can't be written in any order to a {storage.GetType().Name}", TransferErrorKind.Unsupported, side: TransferSide.Target);

    private static TransferException CantDelete(IStorage storage) =>
        new($"Files can't be deleted from a {storage.GetType().Name}", TransferErrorKind.Unsupported, side: TransferSide.Target);

    // Writes as another target does, and notes the partial file of each session before anything is written into it
    private sealed class NotedTarget(TransferFiles files, ITransferTarget target, string path) : ICopyingTarget
    {
        public bool CanCopy(ITransferSource source) => target is ICopyingTarget copying && copying.CanCopy(source);

        public TargetCapabilities Capabilities => target.Capabilities;

        public async Task<ITargetSession> OpenAsync(TargetOpenRequest request, CancellationToken cancellationToken)
        {
            if (request.ResumeToken == null)
            {
                await files.DeleteLeftoversAsync(path, isSaved: false, cancellationToken).ConfigureAwait(false);
            }
            var session = await target.OpenAsync(request, cancellationToken).ConfigureAwait(false);
            if (session.Metadata.GetValueOrDefault(StorageMetadata.PartialPath) is { } partial)
            {
                var file = new SavedFile(path, partial, null, null);
                await files._files.AddAsync(new TransferFileEntry(file, IsUnfinished: true, IsPartial: true), insteadOf: partial, CancellationToken.None).ConfigureAwait(false);
            }
            return session;
        }
    }

    // A file of a storage that's only read by its ranges, each with a request of its own, as it was when it was opened
    private sealed class RangeFile(ITransferSource source, SourceInfo info) : IStorageFile
    {
        // As long as a transfer waits for a server
        private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

        public static Task<RangeFile> OpenAsync(IStorage storage, string path, CancellationToken cancellationToken) => InTimeAsync(async (_, token) =>
        {
            var item = await storage.GetAsync(path, token).ConfigureAwait(false) is { IsFolder: false } file ? file
                : throw new TransferException($"There's no file '{path}'", TransferErrorKind.NotFound, side: TransferSide.Source);
            var source = storage.OpenRead(item);
            var info = await source.GetInfoAsync(token).ConfigureAwait(false);
            return info.SupportsRanges ? new RangeFile(source, info)
                : throw new TransferException($"'{path}' can only be read from its start", TransferErrorKind.Unsupported, side: TransferSide.Source);
        }, cancellationToken);

        public async Task<int> ReadAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            var length = (int)Math.Clamp((info.Length ?? long.MaxValue) - position, 0, buffer.Length);
            return length == 0 ? 0 : await InTimeAsync(async (moved, token) =>
            {
                using var read = await source.OpenReadAsync(new ReadRequest(new ByteRange(position, length), info.Version), token).ConfigureAwait(false);
                var done = 0;
                for (int count; done < length && (count = await read.Content.ReadAsync(buffer[done..length], token).ConfigureAwait(false)) > 0; done += count)
                {
                    moved();
                }
                return done;
            }, cancellationToken).ConfigureAwait(false);
        }

        public Task WriteAsync(long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => default;

        // Asks a server for something, which fails once nothing has moved for too long
        private static async Task<T> InTimeAsync<T>(Func<Action, CancellationToken, Task<T>> ask, CancellationToken cancellationToken)
        {
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            void Moved() => waiting.CancelAfter(LongestWait);
            Moved();
            try
            {
                return await ask(Moved, waiting.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TransferException($"No data moved for {LongestWait.TotalSeconds:0} seconds", TransferErrorKind.Timeout, isTransient: true, TransferSide.Source, innerException: ex);
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                throw new TransferException(ex.Message, TransferErrorKind.Network, isTransient: true, TransferSide.Source, innerException: ex);
            }
        }
    }

    // What a session wrote, read as its target has it
    private sealed class ReadBackFile(IVerifiableSession session) : IStorageFile
    {
        public async Task<int> ReadAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            var content = await session.OpenReadAsync(new ByteRange(position, buffer.Length), cancellationToken).ConfigureAwait(false);
            await using (content.ConfigureAwait(false))
            {
                return await content.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
            }
        }

        public Task WriteAsync(long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => session is IAsyncDisposable disposable ? disposable.DisposeAsync() : default;
    }
}

/// <summary>What the manager has for the files of its transfers.</summary>
/// <param name="WorkFolders">The transfers' work folders</param>
/// <param name="Saved">What transfers saved</param>
/// <param name="Routes">Say which storage a transfer saves to</param>
/// <param name="Written">The files transfers write now</param>
/// <param name="Deliveries">Keep to the transfers' limits</param>
/// <param name="State">Keeps how far a file is that's being copied</param>
/// <param name="CheckSaved">Says whether what's copied is read back and compared</param>
/// <param name="PrefersWorkFolder">Says whether transfers work in their folders also where they could do without</param>
/// <param name="CheckStorage">Throws where what holds the location a link leads to isn't there now</param>
internal sealed record TransferFileParts(WorkFolders WorkFolders, SavedFiles Saved, StorageRoutes Routes, WrittenFiles Written, Deliveries Deliveries, IEngineState State, Func<bool> CheckSaved, Func<bool> PrefersWorkFolder, Func<Uri, CancellationToken, Task> CheckStorage);
