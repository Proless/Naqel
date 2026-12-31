using System.Diagnostics;
using System.Text.Json;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;
using Naqel.Streams;

namespace Naqel.Manager;

/// <summary>
/// The originals of a transfer that moves files (<see cref="TransferRequest.Move"/>): renames them where that's enough, and otherwise
/// deletes each once its copy is there and compared, and the folders they were in once they're empty.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Whatever stops it at any moment, each file is whole in at least one place: a copy is noted before its original is
/// deleted, and only an original that's as it was when it was read is.</item>
/// <item>What it's about to rename is noted first, so a file that's gone after a restart is found where it went.</item>
/// <item>Two locations can lead to the same folder, also one over the network and one on this computer, so a file that's at
/// its destination already is looked at before it's replaced: it may be the original itself.</item>
/// </list>
/// </remarks>
internal sealed class TransferMove : IAsyncDisposable
{
    // Engine state keys: where the whole folder goes, where a file goes, and an original as it was when it was copied
    private const string RenamedAllKey = "move.renamed";
    private const string RenamedKey = "move.renamed:";
    private const string OriginalKey = "move.original:";
    private const int Tries = 4;

    private readonly string _transferId;
    private readonly IEngineState _state;
    private readonly IStorage _from;
    private readonly IStorageDelete _deletes;
    private readonly string _root;
    private readonly IStorage _to;
    private readonly string _within;
    private readonly FileMoves.Hold _hold;
    // Whether a folder of one is the same folder as one of the other, looked at once
    private readonly Dictionary<(string From, string To), bool> _same = [];

    private TransferMove(string transferId, IEngineState state, (IStorage Storage, IStorageDelete Deletes, string Path) from, (IStorage Storage, string Path) to, FileMoves.Hold hold)
    {
        (_transferId, _state, _hold) = (transferId, state, hold);
        (_from, _deletes, _root) = from;
        (_to, _within) = to;
    }

    /// <summary>
    /// Begins to move what a transfer is for: the transfers that share it stop until this is disposed of.
    /// </summary>
    /// <exception cref="TransferException">It isn't in a location it can be deleted from, or doesn't go to one, or a transfer that
    /// isn't completed uses it</exception>
    public static async Task<TransferMove> BeginAsync(EngineHost host, TransferRequest request, CancellationToken token)
    {
        if (!TryLocate(host, request.Reference, out var from, out var root) || from is not IStorageDelete deletes || root.Length == 0)
        {
            throw new TransferException($"Files can't be moved from {request.Reference}", TransferErrorKind.Unsupported, side: TransferSide.Source);
        }
        if (!TryLocate(host, request.Destination, out var to, out var within))
        {
            throw new TransferException($"Files can't be moved to {request.Destination}", TransferErrorKind.Unsupported, side: TransferSide.Target);
        }
        var planned = new ItemMove(request.Reference.Host, root, within) { ToLocation = request.Destination.Host == request.Reference.Host ? null : request.Destination.Host };
        try
        {
            return new TransferMove(request.TransferId, host.State, (from, deletes, root), (to, within), await host.Moves.HoldAsync(request.TransferId, planned, token).ConfigureAwait(false));
        }
        catch (FilesInUseException ex)
        {
            throw new TransferErrorException(MoveErrors.InUseFor(root[(root.LastIndexOf('/') + 1)..], ex.Transfers), TransferSide.Source, ex);
        }
    }

    private static bool TryLocate(EngineHost host, Uri reference, out IStorage storage, out string path)
    {
        var located = reference is { IsAbsoluteUri: true, Scheme: StorageLocations.Scheme } && host.TryLocate(reference, out var found, out var within) ? (found, within) : default;
        (storage, path) = (located.found!, located.within!);
        return located.found != null;
    }

    /// <summary>Whether the transfer moves a folder, or <c>null</c> where that's gone already.</summary>
    public bool? IsFolder { get; private set; }

    /// <summary>Where a file of the transfer is in the location it's moved from.</summary>
    private string PathOf(string file) => file.Length == 0 ? _root : RelativePath.Combine(_root, file);

    /// <summary>A file of the transfer where it's moved from, or <c>null</c> once it isn't there anymore.</summary>
    public async Task<StorageItem?> OriginalAsync(string file, CancellationToken token) =>
        await _from.GetAsync(PathOf(file), token).ConfigureAwait(false) is { IsFolder: false } item ? item : null;

    /// <summary>
    /// Renames the whole folder the transfer moves, where nothing is at its destination yet and it's on the same disk or server, or
    /// finds that an earlier run did.
    /// </summary>
    /// <param name="begun">Whether an earlier run may have moved some of it</param>
    /// <param name="token">Stops before it's renamed</param>
    /// <returns>Where the folder is now, or <c>null</c> where its files are to be moved one by one</returns>
    public async Task<string?> TryRenameAllAsync(bool begun, CancellationToken token)
    {
        var original = await _from.GetAsync(_root, token).ConfigureAwait(false);
        IsFolder = original?.IsFolder;
        if (original == null)
        {
            return await _state.GetAsync(_transferId, RenamedAllKey, token).ConfigureAwait(false) is { } noted && await _to.GetAsync(noted, token).ConfigureAwait(false) is { IsFolder: true } there
                ? there.Path : null;
        }
        if (begun || !original.IsFolder || _within.Length == 0 || await _to.GetAsync(_within, token).ConfigureAwait(false) != null)
        {
            return null;
        }
        try
        {
            return await RenameAsync(original, _to, _within, RenamedAllKey, token).ConfigureAwait(false);
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists)
        {
            // It came just now
            return null;
        }
    }

    /// <summary>Has the transfers that saved into the folder find it at <paramref name="path"/>, where all of it is now.</summary>
    public Task FollowAllAsync(string path) => _hold.FollowAllAsync(path);

    /// <summary>
    /// Where an earlier run renamed a file to whose original is gone, or <c>null</c> where it didn't.
    /// </summary>
    public async Task<StorageItem?> RenamedAsync(string file, CancellationToken token)
    {
        if (await _state.GetAsync(_transferId, RenamedKey + file, token).ConfigureAwait(false) is not { } noted || await _to.GetAsync(noted, token).ConfigureAwait(false) is not { IsFolder: false } there)
        {
            return null;
        }
        await _hold.FollowAsync(PathOf(file), there.Path).ConfigureAwait(false);
        return there;
    }

    /// <summary>
    /// Moves a file by renaming it, where it's on the same disk or server as its destination, as the transfer's write mode says.
    /// </summary>
    /// <returns>The file where it is now, or <c>null</c> where it has to be copied</returns>
    /// <exception cref="TransferException">Something is there, and the transfer is to fail then, or it couldn't be moved</exception>
    public async Task<StorageItem?> TryRenameAsync(string file, StorageItem original, StorageTarget target, CancellationToken token)
    {
        for (var number = 0; ; number++)
        {
            var path = number == 0 ? target.Path : StorageFileNames.WithNumber(target.Path, number);
            if (await target.Storage.GetAsync(path, token).ConfigureAwait(false) is { } there)
            {
                if (await IsSameAsync(original, target.Storage, there, token).ConfigureAwait(false))
                {
                    // Where it's to go already, by another way there
                    return there;
                }
                switch (target.Mode)
                {
                    case WriteMode.KeepBoth:
                        continue;
                    case WriteMode.Fail:
                        throw new TransferException($"There's something at '{path}' already", TransferErrorKind.AlreadyExists, side: TransferSide.Target);
                }
                // Only a disk of this computer replaces a file in one step; elsewhere the copy does, once it's whole
                if (_from is not FileStorage here || target.Storage is not FileStorage folder)
                {
                    return null;
                }
                await _state.SetAsync(_transferId, RenamedKey + file, path, token).ConfigureAwait(false);
                return await MovedAsync(file, await folder.TryMoveInAsync(here.LocalPathOf(original.Path), path, WriteMode.Overwrite, token).ConfigureAwait(false)).ConfigureAwait(false);
            }
            try
            {
                return await RenameAsync(original, target.Storage, path, RenamedKey + file, token).ConfigureAwait(false) is { } at
                    ? await MovedAsync(file, original with { Path = at }).ConfigureAwait(false) : null;
            }
            catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists && target.Mode == WriteMode.KeepBoth)
            {
                // It came just now
            }
            catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists && target.Mode == WriteMode.Overwrite)
            {
                return null;
            }
        }
    }

    private async Task<StorageItem?> MovedAsync(string file, StorageItem? moved)
    {
        if (moved != null)
        {
            await _hold.FollowAsync(PathOf(file), moved.Path).ConfigureAwait(false);
        }
        return moved;
    }

    // Renames something, noted first, also when the answer to an earlier try was lost; null where it has to be copied
    private async Task<string?> RenameAsync(StorageItem original, IStorage to, string path, string key, CancellationToken token)
    {
        if (to is not IStorageMove mover)
        {
            return null;
        }
        await _state.SetAsync(_transferId, key, path, token).ConfigureAwait(false);
        string? renamed = null;
        try
        {
            renamed = await RenameNotedAsync(original, mover, to, path, token).ConfigureAwait(false);
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists)
        {
            await _state.SetAsync(_transferId, key, null, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        if (renamed == null)
        {
            // Whatever is there later didn't come from here
            await _state.SetAsync(_transferId, key, null, CancellationToken.None).ConfigureAwait(false);
        }
        return renamed;
    }

    private Task<string?> RenameNotedAsync(StorageItem original, IStorageMove mover, IStorage to, string path, CancellationToken token) =>
        InsistAsync(async tried =>
        {
            if (tried && await _from.GetAsync(original.Path, token).ConfigureAwait(false) == null && await to.GetAsync(path, token).ConfigureAwait(false) is { } there)
            {
                return there.Path;
            }
            try
            {
                return (await mover.TryMoveFromAsync(_from, original, path, token).ConfigureAwait(false))?.Path;
            }
            catch (TransferException ex) when (ex is { IsTransient: false, Kind: TransferErrorKind.Unsupported or TransferErrorKind.Protocol })
            {
                // The server can't, for a reason of its own
                if (await _from.GetAsync(original.Path, token).ConfigureAwait(false) == null)
                {
                    throw;
                }
                return null;
            }
        }, token);

    /// <summary>Notes an original as it is before it's copied.</summary>
    public Task NoteAsync(string file, SourceInfo original, CancellationToken token) =>
        _state.SetAsync(_transferId, OriginalKey + file, JsonSerializer.Serialize(Original.Of(original)), token);

    /// <summary>
    /// Deletes the original of a file whose copy was compared and noted, once the transfers that saved it know of the copy.
    /// </summary>
    /// <returns><c>false</c> where the original was changed since it was copied, or the copy isn't there anymore: then the
    /// original stays, to be copied again</returns>
    public async Task<bool> DeleteOriginalAsync(string file, SavedFile copy, CancellationToken token)
    {
        if (await OriginalAsync(file, token).ConfigureAwait(false) is not { } original)
        {
            // An earlier run deleted it
            await _hold.FollowAsync(PathOf(file), copy.StoragePath!).ConfigureAwait(false);
            return true;
        }
        if (copy.StoragePath is not { } path || await _to.GetAsync(path, token).ConfigureAwait(false) is not { IsFolder: false } there || there.Size is { } size && size != copy.Length)
        {
            return false;
        }
        var noted = await _state.GetAsync(_transferId, OriginalKey + file, token).ConfigureAwait(false) is { } kept ? JsonSerializer.Deserialize<Original>(kept) : null;
        if (noted != Original.Of(await _from.OpenRead(original).GetInfoAsync(token).ConfigureAwait(false)))
        {
            return false;
        }
        await _hold.FollowAsync(PathOf(file), path).ConfigureAwait(false);
        await InsistAsync(async _ =>
        {
            await _deletes.DeleteAsync(original, token).ConfigureAwait(false);
            return true;
        }, token).ConfigureAwait(false);
        await _state.SetAsync(_transferId, OriginalKey + file, null, CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Deletes the folders the files were in, where nothing is in them anymore; a transfer for a single file leaves its folder. Where all
    /// of the folder the transfer moves is gone, the transfers that saved into it do so where it is now.
    /// </summary>
    /// <param name="paths">The transfer's files and empty folders, by their paths in it</param>
    /// <param name="token">Stops deleting</param>
    public async Task DeleteFoldersAsync(IEnumerable<string> paths, CancellationToken token)
    {
        if (_from is not IStorageFolders storage)
        {
            return;
        }
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            for (var folder = path; folder.Length > 0 && folders.Add(folder); folder = SavedFiles.ParentOf(folder))
            {
            }
        }
        try
        {
            foreach (var folder in folders.OrderByDescending(folder => folder.Count(letter => letter == '/')))
            {
                await storage.DeleteEmptyFolderAsync(PathOf(folder), token).ConfigureAwait(false);
            }
            if (await storage.DeleteEmptyFolderAsync(_root, token).ConfigureAwait(false))
            {
                await _hold.FollowAllAsync(_within).ConfigureAwait(false);
            }
        }
        catch (TransferException ex)
        {
            // All that was in them is moved
            Trace.TraceWarning($"An empty folder the transfer {_transferId} moved everything out of couldn't be deleted: {ex.Message}");
        }
    }

    /// <summary>Lets the transfers that stopped for the move go on.</summary>
    public ValueTask DisposeAsync() => _hold.DisposeAsync();

    /// <summary>
    /// Whether what's at a file's destination is the file itself, reached another way, such as through a location in a folder of
    /// this one: only then has it the same name and length, and what's put into the folder of one is in that of the other.
    /// </summary>
    public async Task<bool> IsSameAsync(StorageItem original, IStorage storage, StorageItem there, CancellationToken token)
    {
        if (there.IsFolder || there.Size != original.Size || !string.Equals(there.Name, original.Name, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var folders = (From: SavedFiles.ParentOf(original.Path), To: SavedFiles.ParentOf(there.Path));
        if (_same.TryGetValue(folders, out var known))
        {
            return known;
        }
        if (_from == storage && folders.From == folders.To)
        {
            return _same[folders] = true;
        }
        var name = $"naqel-{Guid.NewGuid():N}.tmp";
        var probe = folders.From.Length == 0 ? name : folders.From + "/" + name;
        using var content = new MemoryStream([1]);
        await Transfer.From(StreamSource.From(content, name)).To(_from.OpenWrite(probe, WriteMode.Fail, null)).WithMaxConnections(1).RunAsync(cancellationToken: token).ConfigureAwait(false);
        try
        {
            return _same[folders] = await storage.GetAsync(folders.To.Length == 0 ? name : folders.To + "/" + name, token).ConfigureAwait(false) != null;
        }
        finally
        {
            await _deletes.DeleteAsync(new StorageItem(probe, name, IsFolder: false), CancellationToken.None).ConfigureAwait(false);
        }
    }

    // Tries again what a server failed at for the moment, telling whether it was tried before
    private static async Task<T> InsistAsync<T>(Func<bool, Task<T>> action, CancellationToken token)
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                return await action(tries > 1).ConfigureAwait(false);
            }
            catch (TransferException ex) when (ex.IsTransient && tries < Tries)
            {
                await Task.Delay(TimeSpan.FromSeconds(tries), token).ConfigureAwait(false);
            }
        }
    }

    // What says whether a file is still the one that was read
    private sealed record Original(string? Version, long? Length, DateTimeOffset? Modified)
    {
        public static Original Of(SourceInfo info) => new(info.Version, info.Length, info.LastModified);
    }
}
