using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// The files transfers saved, and those they're writing, whatever engine they're of, kept with each transfer, so that the manager
/// deletes them with it and finds them where the user moved them.
/// </summary>
/// <param name="store">Keeps them, among the engine's state for the transfer, which goes with it</param>
/// <param name="routes">Say which storage a transfer saves to</param>
internal sealed class SavedFiles(ITransferStore store, StorageRoutes routes)
{
    // The other transfers wait meanwhile, so not as long as a storage may take to find its server gone
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    // Held by whoever has a transfer's files open, so those of a transfer that runs aren't read again for each of them
    private readonly ConcurrentDictionary<string, WeakReference<SavedFileList>> _lists = new(StringComparer.Ordinal);

    /// <summary>A transfer's files, the same for all who ask while any of them has them.</summary>
    public SavedFileList ListOf(string transferId)
    {
        while (true)
        {
            var kept = _lists.GetOrAdd(transferId, _ => new WeakReference<SavedFileList>(new SavedFileList(store, transferId)));
            if (kept.TryGetTarget(out var list))
            {
                return list;
            }
            _lists.TryRemove(new KeyValuePair<string, WeakReference<SavedFileList>>(transferId, kept));
        }
    }

    /// <summary>All of a transfer's files, those it saved and those it's writing.</summary>
    public async Task<IReadOnlyList<SavedFile>> OfAsync(string transferId, CancellationToken cancellationToken) =>
        [.. (await ListOf(transferId).GetAsync(cancellationToken).ConfigureAwait(false)).Select(kept => kept.File)];

    /// <summary>Finds a transfer's files where the user moved them, from now on.</summary>
    /// <param name="transfer">The transfer, as it is before it follows</param>
    /// <param name="move">What was moved</param>
    /// <param name="cancellationToken">Stops looking what there is</param>
    /// <returns>Where the files that moved are, to show, by where they were</returns>
    public async Task<IReadOnlyDictionary<string, string>> FollowAsync(TransferInfo transfer, ItemMove move, CancellationToken cancellationToken)
    {
        var shown = new Dictionary<string, string>(StringComparer.Ordinal);
        // Where the transfer itself goes to another location then, those that aren't in what moved stay in this one
        var leaves = move.ToLocation != null && move.PathOf(transfer.Destination) is { } folder && move.Moves(folder);
        await ListOf(transfer.Id).ChangeAsync(kept =>
        {
            if (kept.File.StoragePath is not { } path || LocationOf(kept.File, transfer) is not { } location || location != move.Location)
            {
                return kept;
            }
            if (!move.Moves(path))
            {
                return leaves ? kept with { File = kept.File with { LocationName = location } } : kept;
            }
            var now = move.Of(path);
            var at = move.ToLocation == null ? move.Shown(kept.File.Location, path) : ShownAt(move.ToLocation, now);
            if (kept.File.Location != null && at != null)
            {
                shown[kept.File.Location] = at;
            }
            return kept with { File = kept.File with { StoragePath = now, Location = at, LocationName = move.ToLocation ?? kept.File.LocationName } };
        }, cancellationToken).ConfigureAwait(false);
        return shown;
    }

    /// <summary>The name of the location a transfer's file is in, or <c>null</c> for one that's in none.</summary>
    public static string? LocationOf(SavedFile file, TransferInfo transfer) =>
        file.LocationName ?? (transfer.Destination is { IsAbsoluteUri: true, Scheme: StorageLocations.Scheme } destination ? destination.Host : null);

    /// <summary>A path in a location as it's shown to the user: on a disk of this computer by its full path.</summary>
    public string ShownAt(string location, string path)
    {
        var reference = StorageLocations.UriOf(location, path, folder: false);
        return routes.TryLocate(StorageLocations.UriOf(location), out var storage, out _) && storage is ILocalStorage folder ? folder.LocalPathOf(path) : reference.AbsoluteUri;
    }

    /// <summary>
    /// Deletes a transfer's files, where their storage can, and the folders made for them that are empty then, but not the
    /// one the transfer saves to. One that's gone already is deleted too.
    /// </summary>
    /// <exception cref="TransferException">One couldn't be deleted; it and those after it stay</exception>
    public async Task DeleteAsync(TransferInfo transfer, CancellationToken cancellationToken) =>
        await DeleteAsync(transfer, await ListOf(transfer.Id).GetAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Deletes the files a transfer was writing, which are of no use without it. Where that can't be done, such as with a server
    /// that's gone, they stay, and don't keep the transfer from being removed.
    /// </summary>
    public async Task DeleteUnfinishedAsync(TransferInfo transfer, CancellationToken cancellationToken)
    {
        var kept = await ListOf(transfer.Id).GetAsync(cancellationToken).ConfigureAwait(false);
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(Patience);
        try
        {
            await DeleteAsync(transfer, [.. kept.Where(file => file.IsUnfinished)], patience.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TransferException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            Trace.TraceWarning($"The unfinished files of the transfer {transfer.Id} couldn't be deleted: {ex.Message}");
        }
    }

    /// <summary>Forgets a transfer's files, once the transfer, or what its engine kept for it, is gone.</summary>
    public void Forget(string transferId) => _lists.TryRemove(transferId, out _);

    /// <summary>
    /// Opens what the storage writes a file with, to go on with its unfinished one.
    /// </summary>
    /// <param name="storage">Where the file goes</param>
    /// <param name="path">The path it gets once it's whole</param>
    /// <param name="mode">What to do with one that's there</param>
    /// <param name="unfinished">The path of the unfinished one</param>
    /// <param name="length">How long it's to be, when known</param>
    /// <param name="cancellationToken">Stops opening</param>
    public static Task<ITargetSession> OpenSessionAsync(IStorage storage, string path, WriteMode mode, string unfinished, long? length, CancellationToken cancellationToken)
    {
        // A folder of this computer knows it by its full path
        var token = storage is ILocalStorage folder ? folder.LocalPathOf(unfinished) : unfinished;
        return storage.OpenWrite(path, mode, null).OpenAsync(new TargetOpenRequest(new SourceInfo { Length = length }, token), cancellationToken);
    }

    /// <summary>Deletes an unfinished file, which nothing else shows. One that's gone already is deleted too.</summary>
    public static Task DeleteUnfinishedAsync(IStorageDelete storage, string unfinished, CancellationToken cancellationToken) =>
        storage.DeleteAsync(new StorageItem(unfinished, unfinished[(unfinished.LastIndexOf('/') + 1)..], IsFolder: false), cancellationToken);

    private async Task DeleteAsync(TransferInfo transfer, IReadOnlyList<TransferFileEntry> kept, CancellationToken cancellationToken)
    {
        // Those the user moved to other locations, without the folders they were put in, which aren't the transfer's
        foreach (var file in kept.Where(file => file.File.LocationName != null))
        {
            if (file.File.StoragePath is { } path && routes.TryLocate(StorageLocations.UriOf(file.File.LocationName!), out var other, out _) && other is IStorageDelete deletes
                && (file.IsUnfinished || await other.GetAsync(path, cancellationToken).ConfigureAwait(false) is { IsFolder: false }))
            {
                await DeleteUnfinishedAsync(deletes, path, cancellationToken).ConfigureAwait(false);
            }
        }
        kept = [.. kept.Where(file => file.File.LocationName == null)];
        if (kept.Count == 0 || !routes.TryLocate(transfer.Destination, out var storage, out var folder) || storage is not IStorageDelete deleter)
        {
            return;
        }
        var files = new List<string>();
        foreach (var (file, unfinished, _) in kept)
        {
            if (file.StoragePath is not { } path)
            {
                continue;
            }
            files.Add(path);
            if (unfinished)
            {
                await DeleteUnfinishedAsync(deleter, path, cancellationToken).ConfigureAwait(false);
            }
            else if (await storage.GetAsync(path, cancellationToken).ConfigureAwait(false) is { IsFolder: false } item)
            {
                await deleter.DeleteAsync(item, cancellationToken).ConfigureAwait(false);
            }
        }
        if (storage is not IStorageFolders folders)
        {
            return;
        }
        // Where the destination was a file's name, the folder that's in
        var within = transfer.Destination.AbsolutePath.EndsWith('/') || files.Exists(path => path.StartsWith(folder + "/", StringComparison.Ordinal)) ? folder : ParentOf(folder);
        foreach (var emptied in files.Select(ParentOf).Distinct(StringComparer.Ordinal))
        {
            try
            {
                await folders.DeleteEmptyFoldersAsync(emptied, within, cancellationToken).ConfigureAwait(false);
            }
            catch (TransferException ex)
            {
                // The files are gone, which is what was asked for
                Trace.TraceWarning($"The empty folder {emptied} of the transfer {transfer.Id} couldn't be deleted: {ex.Message}");
            }
        }
    }

    /// <summary>The folder a path is in; empty for the storage's own.</summary>
    public static string ParentOf(string path) => path.LastIndexOf('/') is >= 0 and var slash ? path[..slash] : "";
}

/// <summary>A file of a transfer, as the manager keeps it.</summary>
/// <param name="File">Where it is</param>
/// <param name="IsUnfinished">Whether the transfer is still writing it, under a name of its own</param>
/// <param name="IsPartial">Whether that's a transfer's partial file, which only the transfer goes on with, if anything does</param>
internal sealed record TransferFileEntry(SavedFile File, bool IsUnfinished = false, bool IsPartial = false);

/// <summary>
/// One transfer's files, in the order they were added, read once and kept as each changes.
/// </summary>
/// <remarks>
/// They're kept in blocks, as a torrent can have thousands, and each of them is kept twice: as it's made and once it's whole.
/// </remarks>
#pragma warning disable CA1001 // As the transfers' lock, it holds nothing the collector doesn't free
internal sealed class SavedFileList(ITransferStore store, string transferId)
#pragma warning restore CA1001
{
    // Among the engine's keys, which none of them starts with this
    private const string Key = "naqel.saved";
    private const int InBlock = 100;

    private readonly SemaphoreSlim _turns = new(1, 1);
    // One that isn't the transfer's anymore leaves its place, so the others keep theirs
    private List<TransferFileEntry?>? _files;

    /// <summary>
    /// What failed to make an unfinished file, by its storage, its path there and what's done with one that's there: the server
    /// may have made it all the same, which only this knows by its name, and deletes as it's asked again.
    /// </summary>
    public ConcurrentDictionary<(IStorage Storage, string Path, WriteMode Mode), ITransferTarget> FailedToCreate { get; } = new();

    /// <summary>The files, in the order they were added.</summary>
    public Task<IReadOnlyList<TransferFileEntry>> GetAsync(CancellationToken cancellationToken) =>
        InTurnAsync<IReadOnlyList<TransferFileEntry>>(files => Task.FromResult<IReadOnlyList<TransferFileEntry>>([.. files.OfType<TransferFileEntry>()]), cancellationToken);

    /// <summary>
    /// Adds a file, in the place of the unfinished one at <paramref name="insteadOf"/> where there's one.
    /// </summary>
    public Task AddAsync(TransferFileEntry file, string? insteadOf, CancellationToken cancellationToken) => InTurnAsync(async files =>
    {
        var place = insteadOf == null ? -1 : FindUnfinished(files, insteadOf);
        if (place < 0)
        {
            place = files.Count;
            files.Add(null);
        }
        files[place] = file;
        await KeepAsync(files, place, cancellationToken).ConfigureAwait(false);
        return true;
    }, cancellationToken);

    /// <summary>Adds several files at once.</summary>
    public Task AddManyAsync(IEnumerable<TransferFileEntry> added, CancellationToken cancellationToken) => InTurnAsync(async files =>
    {
        var first = files.Count;
        files.AddRange(added);
        for (var place = first; place < files.Count; place = (place / InBlock + 1) * InBlock)
        {
            await KeepAsync(files, place, cancellationToken).ConfigureAwait(false);
        }
        return true;
    }, cancellationToken);

    /// <summary>
    /// Puts <paramref name="file"/> in the place of the unfinished one at <paramref name="storagePath"/>, or takes that away.
    /// </summary>
    public Task ReplaceUnfinishedAsync(string storagePath, TransferFileEntry? file, CancellationToken cancellationToken) => InTurnAsync(async files =>
    {
        var place = FindUnfinished(files, storagePath);
        if (place >= 0)
        {
            files[place] = file;
            await KeepAsync(files, place, cancellationToken).ConfigureAwait(false);
        }
        return true;
    }, cancellationToken);

    /// <summary>Changes the files, or takes one away where <paramref name="change"/> answers <c>null</c>.</summary>
    public Task ChangeAsync(Func<TransferFileEntry, TransferFileEntry?> change, CancellationToken cancellationToken) => InTurnAsync(async files =>
    {
        var changed = new SortedSet<int>();
        for (var place = 0; place < files.Count; place++)
        {
            if (files[place] is { } file && change(file) is var now && now != file)
            {
                files[place] = now;
                changed.Add(place / InBlock);
            }
        }
        foreach (var block in changed)
        {
            await KeepAsync(files, block * InBlock, cancellationToken).ConfigureAwait(false);
        }
        return true;
    }, cancellationToken);

    private static int FindUnfinished(List<TransferFileEntry?> files, string storagePath) =>
        files.FindIndex(kept => kept is { IsUnfinished: true } && kept.File.StoragePath == storagePath);

    private async Task<T> InTurnAsync<T>(Func<List<TransferFileEntry?>, Task<T>> action, CancellationToken cancellationToken)
    {
        await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _files ??= await LoadAsync(cancellationToken).ConfigureAwait(false);
            return await action(_files).ConfigureAwait(false);
        }
        catch
        {
            // As it's kept, whatever became of the change
            _files = null;
            throw;
        }
        finally
        {
            _turns.Release();
        }
    }

    private async Task<List<TransferFileEntry?>> LoadAsync(CancellationToken cancellationToken)
    {
        var files = new List<TransferFileEntry?>();
        while (files.Count % InBlock == 0 && await store.GetEngineStateAsync(transferId, KeyOf(files.Count / InBlock), cancellationToken).ConfigureAwait(false) is { } kept)
        {
            files.AddRange(JsonSerializer.Deserialize<List<TransferFileEntry?>>(kept) ?? []);
        }
        return files;
    }

    private Task KeepAsync(List<TransferFileEntry?> files, int place, CancellationToken cancellationToken)
    {
        var block = place / InBlock;
        return store.SetEngineStateAsync(transferId, KeyOf(block), JsonSerializer.Serialize(files.Skip(block * InBlock).Take(InBlock)), cancellationToken);
    }

    private static string KeyOf(int block) => block == 0 ? Key : $"{Key}.{block}";
}
