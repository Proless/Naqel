using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// One transfer of Naqel's own engine: resolves its source, then moves its files one after another.
/// </summary>
internal sealed class NaqelTransfer : IEngineTransfer
{
    // Engine state keys: the transfer's files, the folders it made with nothing in them, and each unfinished file's checkpoint, also
    // that of one that's collected in the work folder first
    private const string FilesKey = "files";
    private const string FoldersKey = "folders";
    private const string CheckpointKey = "checkpoint:";
    private const string CollectingKey = "collecting:";

    // How long removing a transfer may take to delete what's left of its unfinished files, such as in a location that's offline
    private static readonly TimeSpan LongestDiscard = TimeSpan.FromSeconds(5);

    private readonly NaqelEngine _engine;
    private readonly Lock _lock = new();
    private readonly ConcurrentDictionary<string, bool> _used = new(StringComparer.OrdinalIgnoreCase);
    private TransferRequest _request;
    private CancellationTokenSource? _run;
    private static readonly TimeSpan KeepLinksEvery = TimeSpan.FromSeconds(10);
    private Task? _running;
    private TransferOperation? _current;
    private volatile TransferSnapshot _snapshot = TransferSnapshot.Empty with { State = TransferStatus.Paused };
    // What the run reads its files from, in their order, and the links of those it read before: only these outlast a run, as a
    // source may be a plugin's, which couldn't be unloaded
    private volatile IReadOnlyList<ResolvedSource?>? _items;
    private volatile IReadOnlyList<TransferFileLinks>? _links;
    private long _linksKept;

    public NaqelTransfer(NaqelEngine engine, TransferRequest request)
    {
        _engine = engine;
        _request = request;
    }

    public string Id => _request.TransferId;

    public TransferSnapshot Snapshot => _snapshot;

    /// <summary>The plugins the transfer's current or last run used.</summary>
    public IReadOnlyCollection<string> UsedPlugins => [.. _used.Keys];

    /// <inheritdoc />
    public async Task<IReadOnlyList<TransferFileLinks>> GetLinksAsync(CancellationToken cancellationToken)
    {
        await LoadLinksAsync(cancellationToken).ConfigureAwait(false);
        return LinksNow();
    }

    // Those kept by an earlier run, also before a restart
    private async Task LoadLinksAsync(CancellationToken token)
    {
        if (_links == null)
        {
            var kept = _engine.Host is EngineHost host ? await host.Links.OfAsync(Id, token).ConfigureAwait(false) : [];
            Interlocked.CompareExchange(ref _links, kept, null);
        }
    }

    private async Task KeepLinksAsync()
    {
        _linksKept = Stopwatch.GetTimestamp();
        if (_engine.Host is EngineHost host)
        {
            await host.Links.KeepAsync(Id, _ => Task.FromResult(LinksNow()), CancellationToken.None).ConfigureAwait(false);
        }
    }

    private IReadOnlyList<TransferFileLinks> LinksNow()
    {
        var before = _links ?? [];
        // Where a location's file is on its server is the location's to know: no one without its password gets it there
        if (_items is not { } items || _request.Source.Scheme == StorageLocations.Scheme)
        {
            return before;
        }
        // A file that's done isn't read again, so its source knows less than was known when it was
        var earlier = before.ToLookup(file => file.Path, StringComparer.Ordinal);
        var links = new List<TransferFileLinks>();
        foreach (var (file, item) in _snapshot.Files.Zip(items))
        {
            var now = item?.Source is ILinkedSource source ? source.Links : [];
            if (earlier[file.Path].FirstOrDefault() is { } kept && kept.Links.Count > now.Count)
            {
                links.Add(kept);
            }
            else if (now.Count > 0)
            {
                links.Add(new TransferFileLinks(file.Path, file.Name, [.. now]));
            }
        }
        return links;
    }

    public void Start()
    {
        lock (_lock)
        {
            // One that said that it ended may take a moment more, and what's asked of the transfer meanwhile counts
            if (_running is { IsCompleted: false } && _snapshot.State is not (TransferStatus.Failed or TransferStatus.Completed))
            {
                return;
            }
            var (before, run) = (_running, new CancellationTokenSource());
            _run = run;
            _snapshot = _snapshot with { State = TransferStatus.Preparing, Error = null };
            _running = Task.Run(() => RunAfterAsync(before, run.Token), CancellationToken.None);
        }
    }

    private async Task RunAfterAsync(Task? before, CancellationToken token)
    {
        if (before != null)
        {
            await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        await RunAsync(token).ConfigureAwait(false);
    }

    public async Task PauseAsync(CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        Report(Stopped(_snapshot) with { State = TransferStatus.Paused });
    }

    public Task ResumeAsync(CancellationToken cancellationToken)
    {
        Start();
        return Task.CompletedTask;
    }

    public async Task RemoveAsync(bool deleteData, CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        if (deleteData)
        {
            await DiscardUnfinishedAsync(deleteData, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // Nothing else would find what's left of an unfinished file, but nobody asked for its files to be deleted either,
            // so where that can't be reached now, the transfer goes all the same
            using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limited.CancelAfter(LongestDiscard);
            try
            {
                await DiscardUnfinishedAsync(deleteData, limited.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                Trace.TraceWarning($"What's left of the transfer {Id} couldn't be deleted: {ex.Message}");
            }
        }
        _engine.Forget(this);
    }

    // What was written of the files that aren't saved yet: each one's target, the one it went to before, discards it through
    // its own abort. The folders made for them, empty then, go too, but not the one the transfer saves to.
    private async Task DiscardUnfinishedAsync(bool deleteData, CancellationToken token)
    {
        var located = _engine.Host.TryLocate(_request.Destination, out var storage, out var within);
        var emptied = new HashSet<string>(deleteData && located ? (await LoadAsync<string>(FoldersKey, token).ConfigureAwait(false)).Select(folder => RelativePath.Combine(within!, folder)) : [], StringComparer.Ordinal);
        foreach (var file in await LoadUnfinishedAsync(token).ConfigureAwait(false))
        {
            if (located)
            {
                emptied.Add(SavedFiles.ParentOf(PathIn(within!, file)));
            }
            var checkpoints = new EngineStateCheckpointStore(State, Id, CheckpointKey + file.Path);
            if (await checkpoints.LoadAsync(token).ConfigureAwait(false) is not { ResumeToken: { } resumeToken } checkpoint)
            {
                continue;
            }
            var info = new SourceInfo { Name = file.Name, Length = file.Length };
            var target = await Resolve.TargetAsync(_request.Destination, file.SavedAs ?? file.Path, info, NaqelEngine.Guarded(_engine.TargetsFor(_request.Resolver)), Context, token).ConfigureAwait(false);
            try
            {
                var session = await target.OpenAsync(new TargetOpenRequest(new SourceInfo { Name = file.Name, Length = checkpoint.Length }, resumeToken), token).ConfigureAwait(false);
                await using (session.ConfigureAwait(false))
                {
                    await session.AbortAsync(token).ConfigureAwait(false);
                }
            }
            catch (TransferException ex) when (ex.Kind == TransferErrorKind.NotFound)
            {
                // Nothing left to discard
            }
        }

        foreach (var folder in storage is IStorageFolders ? emptied : [])
        {
            try
            {
                await ((IStorageFolders)storage!).DeleteEmptyFoldersAsync(folder, within!, token).ConfigureAwait(false);
            }
            catch (TransferException ex)
            {
                // What was in it is gone, which is what was asked for
                Trace.TraceWarning($"The empty folder {folder} of the transfer {Id} couldn't be deleted: {ex.Message}");
            }
        }
    }

    /// <summary>Where its files that aren't saved yet go in the location it saves to.</summary>
    public async Task<IReadOnlyList<string>> UnfinishedFilesAsync(CancellationToken token) =>
        _engine.Host.TryLocate(_request.Destination, out _, out var folder)
            ? [.. (await LoadUnfinishedAsync(token).ConfigureAwait(false)).Select(file => PathIn(folder, file))]
            : [];

    private async Task<IReadOnlyList<KnownFile>> LoadUnfinishedAsync(CancellationToken token)
    {
        var files = await _engine.Host.OpenFilesAsync(_request, token).ConfigureAwait(false);
        var saved = (await files.GetSavedAsync(token).ConfigureAwait(false)).Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        return [.. (await LoadFilesAsync(token).ConfigureAwait(false)).Where(file => !saved.Contains(file.Path))];
    }

    // Where a file goes in the destination, as the target resolvers have it: into a folder, or as the destination names it
    private string PathIn(string folder, KnownFile file)
    {
        var within = file.SavedAs ?? file.Path;
        return within.Length > 0 ? RelativePath.Combine(folder, within)
            : folder.Length == 0 || _request.Destination.AbsolutePath.EndsWith('/') ? RelativePath.Combine(folder, file.Name)
            : folder;
    }

    private Task<List<KnownFile>> LoadFilesAsync(CancellationToken token) => LoadAsync<KnownFile>(FilesKey, token);

    private async Task<List<T>> LoadAsync<T>(string key, CancellationToken token)
    {
        var text = await State.GetAsync(Id, key, token).ConfigureAwait(false);
        try
        {
            return text == null ? [] : JsonSerializer.Deserialize<List<T>>(text) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public Task SetLimitsAsync(TransferLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        TransferOperation? current;
        lock (_lock)
        {
            _request = _request with { Limits = limits };
            current = _current;
        }
        if (current != null)
        {
            Apply(current, limits);
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Stops the run, if there is one, and waits for it; the current transfer saves its checkpoint as it stops.
    /// </summary>
    public async Task StopAsync()
    {
        CancellationTokenSource? run;
        Task? running;
        lock (_lock)
        {
            run = _run;
            running = _running;
            _run = null;
            _running = null;
        }
        if (run == null || running == null)
        {
            return;
        }
        await run.CancelAsync().ConfigureAwait(false);
        await running.ConfigureAwait(false);
        run.Dispose();
    }

    private IEngineState State => _engine.Host.State;

    private ResolveContext Context => _engine.ContextOf(_request);

    private async Task RunAsync(CancellationToken token)
    {
        TransferMove? moving = null;
        try
        {
            _used.Clear();
            await LoadLinksAsync(token).ConfigureAwait(false);
            Report(_snapshot with { State = TransferStatus.Preparing, Error = null });
            var transferFiles = await _engine.Host.OpenFilesAsync(_request, token).ConfigureAwait(false);
            var done = (await transferFiles.GetSavedAsync(token).ConfigureAwait(false)).DistinctBy(file => file.Path).ToDictionary(file => file.Path, StringComparer.Ordinal);

            // The whole source first, so the transfer knows all its files and their size before moving any
            var items = new List<ResolvedSource?>();
            var folders = new List<string>();
            var earlier = await LoadFilesAsync(token).ConfigureAwait(false);
            if (_request.Move)
            {
                moving = await TransferMove.BeginAsync(_engine.Host as EngineHost ?? throw new NotSupportedException("Only the manager's transfers move files"), _request, token).ConfigureAwait(false);
            }
            var sources = Tracked(_engine.SourcesFor(_request.Resolver));
            var targets = Tracked(_engine.TargetsFor(_request.Resolver));
            // Only those chosen, which the resolver can see too, for a service that has to be told which files to get
            var chosen = LinkFiles.ChosenOf(_request.Settings);
            var context = chosen == null ? Context : Context.WithFilter(item => chosen.Contains(LinkFiles.IdOf(item)));
            var collected = moving == null && transferFiles is TransferFiles own && await own.HasWorkFolderAsync(token).ConfigureAwait(false)
                ? new CollectedFiles(own, path => new EngineStateCheckpointStore(State, Id, CollectingKey + path)) : null;
            try
            {
                await foreach (var resolved in ResolveAsync(sources, context, earlier.Count > 0, token).ConfigureAwait(false))
                {
                    if (resolved is not ResolvedSource item)
                    {
                        folders.Add(resolved.Path);
                        continue;
                    }
                    Use(item.Source);
                    // A single file needs its name before its target is known, such as to go into a folder of a storage; a
                    // resolver that didn't describe it, to save a request, leaves that to this one request
                    items.Add(item.Path.Length == 0 && item.Info?.Name is not { Length: > 0 }
                        ? new ResolvedSource(item.Source, item.Path, await item.Source.GetInfoAsync(token).ConfigureAwait(false))
                        : item);
                }
            }
            catch (TransferException) when (earlier is [{ Path.Length: 0 }] && collected?.Has("") == true)
            {
                // Its only file is here already, so nothing has to be where it's from anymore
                var about = new SourceInfo { Name = earlier[0].Name, Length = earlier[0].Length };
                items = [new ResolvedSource(collected.SourceOf("", about), "", about)];
            }
            if (items.Count == 0 && chosen != null)
            {
                throw new TransferException("None of the files chosen is there any more", TransferErrorKind.NotFound, side: TransferSide.Source);
            }
            // Those that took their names from their sources in an earlier run have them still
            var named = earlier.Where(file => file.SavedAs != null).DistinctBy(file => file.Path).ToDictionary(file => file.Path, StringComparer.Ordinal);
            // Kept so the transfer's data can be found again without resolving its source, such as to delete it
            var known = items.OfType<ResolvedSource>().Select(item => named.GetValueOrDefault(item.Path) ?? new KnownFile(item.Path, NameOf(item), item.Info?.Length)).ToList();
            if (moving != null)
            {
                // Those an earlier run moved aren't where they were anymore, but are the transfer's all the same
                var listed = known.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
                known.AddRange(earlier.Where(file => !listed.Contains(file.Path)));
                items.AddRange(Enumerable.Repeat<ResolvedSource?>(null, known.Count - items.Count));
            }
            var files = known.Select(file => done.TryGetValue(file.Path, out var finished)
                ? new TransferFile(file.SavedAs ?? file.Path, file.Name, finished.Length, finished.Length ?? 0, Done: true, finished.Location) { Skipped = finished.Skipped }
                : new TransferFile(file.SavedAs ?? file.Path, file.Name, file.Length, 0, Done: false)).ToList();
            await State.SetAsync(Id, FilesKey, JsonSerializer.Serialize(known), token).ConfigureAwait(false);
            // Where the user's rules say for these files, if they say; the same for the transfer from then on
            var content = new TransferContent { Files = [.. known.Select(file => new ContentFile(file.Name, file.Length))] };
            var destination = await _engine.Host.PlaceAsync(_request, content, token).ConfigureAwait(false);
            var moved = destination != _request.Destination;
            lock (_lock)
            {
                _request = _request with { Destination = destination };
            }
            if (moved)
            {
                transferFiles = await _engine.Host.OpenFilesAsync(_request, token).ConfigureAwait(false);
            }
            Report(Summarize(files, TransferStatus.Transferring, rate: 0));
            _items = items;
            if (moving != null && await moving.TryRenameAllAsync(begun: done.Count > 0 || chosen != null, token).ConfigureAwait(false) is { } renamed)
            {
                await KeepRenamedAsync(moving, (TransferFiles)transferFiles, renamed).ConfigureAwait(false);
                return;
            }

            var missing = new List<(string Name, TransferException Error)>();
            for (var i = 0; i < items.Count; i++)
            {
                if (files[i].Done && moving == null)
                {
                    continue;
                }
                try
                {
                    await (moving == null ? TransferAsync(items[i]!, i) : MoveAsync(moving, items[i], i)).ConfigureAwait(false);
                }
                catch (TransferException ex) when (items.Count > 1 && ex is { Side: TransferSide.Source, IsTransient: false, RetryDelay: null, Kind: TransferErrorKind.NotFound or TransferErrorKind.Unsupported })
                {
                    // One that's gone at its source doesn't keep the others from transferring
                    missing.Add((files[i].Name, ex));
                    files[i] = files[i] with { Parts = [] };
                }
                catch (TransferException ex) when (moving != null && items.Count > 1 && KeepsOnlyItself(ex))
                {
                    missing.Add((files[i].Name, ex));
                    files[i] = files[i] with { Parts = [], Done = false };
                }
            }
            if (items.Count == 0 && folders.Count == 0 && _request.Source.AbsolutePath.EndsWith('/'))
            {
                // The folder itself, with nothing in it
                folders.Add("");
            }
            if (chosen == null)
            {
                await MakeEmptyFoldersAsync(folders, known, token).ConfigureAwait(false);
            }
            if (moving?.IsFolder == true)
            {
                await moving.DeleteFoldersAsync(folders.Concat(known.Select(file => SavedFiles.ParentOf(file.Path))), token).ConfigureAwait(false);
            }
            if (missing is [var (name, error), ..])
            {
                throw new TransferException(missing.Count == 1 ? $"{name}: {error.Message}" : $"{missing.Count} files couldn't be transferred, such as {name}: {error.Message}",
                    error.Kind, side: error.Side, innerException: error);
            }

            Report(Summarize(files, TransferStatus.Completed, rate: 0) with { ContentComplete = true });

            // All of the folder went at once, so all of its files are where it is now
            async Task KeepRenamedAsync(TransferMove move, TransferFiles saved, string folder)
            {
                await saved.KeepMovedAsync(known.Where(file => !done.ContainsKey(file.Path)).Select(file => MovedTo(saved, file.Path, RelativePath.Combine(folder, file.Path), file.Length))).ConfigureAwait(false);
                await move.FollowAllAsync(folder).ConfigureAwait(false);
                for (var i = 0; i < files.Count; i++)
                {
                    files[i] = files[i] with { Transferred = files[i].Length ?? 0, Done = true, Location = saved.ShownAt(RelativePath.Combine(folder, known[i].Path)) };
                }
                Report(Summarize(files, TransferStatus.Completed, rate: 0) with { ContentComplete = true });
            }

            async Task MoveAsync(TransferMove move, ResolvedSource? item, int index)
            {
                var path = known[index].Path;
                var saved = (TransferFiles)transferFiles;
                if (done.TryGetValue(path, out var copy))
                {
                    if (copy.Skipped)
                    {
                        // What was there stayed, and so does the original
                        return;
                    }
                    if (await move.DeleteOriginalAsync(path, copy, token).ConfigureAwait(false))
                    {
                        return;
                    }
                    // Another version of it, or its copy was deleted meanwhile
                    await CopyAgainAsync().ConfigureAwait(false);
                }
                if (await move.OriginalAsync(path, token).ConfigureAwait(false) is not { } original)
                {
                    var there = await move.RenamedAsync(path, token).ConfigureAwait(false)
                        ?? throw new TransferException("The file isn't there anymore", TransferErrorKind.NotFound, side: TransferSide.Source);
                    await KeepMovedAsync(there).ConfigureAwait(false);
                    return;
                }
                if (item == null)
                {
                    throw new TransferException("The file can't be read anymore", TransferErrorKind.NotFound, side: TransferSide.Source);
                }

                var about = item.Info ?? new SourceInfo { Name = known[index].Name, Length = known[index].Length };
                var target = await Resolve.TargetAsync(_request.Destination, path, about, targets, context, token).ConfigureAwait(false);
                if (target is StorageTarget)
                {
                    var (claimed, claim) = await _engine.Files.ClaimAsync(Id, _request.Destination, target, about, _request.WriteMode.Skips(), token).ConfigureAwait(false);
                    using (claim)
                    {
                        if (await SkipAsync(item, index, claimed, about).ConfigureAwait(false) != null)
                        {
                            return;
                        }
                        try
                        {
                            if (claimed is StorageTarget stored && await move.TryRenameAsync(path, original, stored, token).ConfigureAwait(false) is { } renamed)
                            {
                                await KeepMovedAsync(renamed).ConfigureAwait(false);
                                return;
                            }
                        }
                        catch (TransferException ex) when (CameMeanwhile(ex))
                        {
                            if (await SkipAsync(item, index, claimed, about).ConfigureAwait(false) == null)
                            {
                                throw;
                            }
                            return;
                        }
                    }
                }
                for (var tried = 1; ; tried++)
                {
                    await move.NoteAsync(path, await item.Source.GetInfoAsync(token).ConfigureAwait(false), token).ConfigureAwait(false);
                    copy = await TransferAsync(item, index).ConfigureAwait(false);
                    if (copy.Skipped)
                    {
                        return;
                    }
                    if (await move.DeleteOriginalAsync(path, copy, token).ConfigureAwait(false))
                    {
                        return;
                    }
                    await CopyAgainAsync().ConfigureAwait(false);
                    if (tried == 2)
                    {
                        throw new TransferErrorException(MoveErrors.ChangedFor(files[index].Name), TransferSide.Source);
                    }
                }

                async Task CopyAgainAsync()
                {
                    await saved.ForgetAsync(path).ConfigureAwait(false);
                    files[index] = files[index] with { Transferred = 0, Done = false, Location = null };
                }

                async Task KeepMovedAsync(StorageItem there)
                {
                    var file = MovedTo(saved, path, there.Path, there.Size ?? known[index].Length);
                    await saved.KeepAsync(file, partial: null, token).ConfigureAwait(false);
                    files[index] = files[index] with { Transferred = file.Length ?? 0, Length = file.Length, Done = true, Location = file.Location, Parts = [] };
                    Report(Summarize(files, TransferStatus.Transferring, rate: 0));
                }
            }

            async Task<SavedFile> TransferAsync(ResolvedSource item, int index)
            {
                if (item.NameIsPlaceholder && item.Path.Length > 0 && known[index].SavedAs == null)
                {
                    // Its resolver couldn't name it, only place it: its source does, now that it's its turn
                    var info = await item.Source.GetInfoAsync(token).ConfigureAwait(false);
                    if (info.Name is { Length: > 0 } itsName && RelativePath.IsValid(itsName) && !itsName.Contains('/', StringComparison.Ordinal))
                    {
                        var path = item.Path[..(item.Path.LastIndexOf('/') + 1)] + itsName;
                        known[index] = known[index] with { Name = itsName, Length = info.Length, SavedAs = path };
                        files[index] = files[index] with { Path = path, Name = itsName, Length = info.Length };
                        await State.SetAsync(Id, FilesKey, JsonSerializer.Serialize(known), token).ConfigureAwait(false);
                    }
                }
                var about = item.Info ?? new SourceInfo { Name = known[index].Name, Length = known[index].Length };
                var target = await Resolve.TargetAsync(_request.Destination, known[index].SavedAs ?? item.Path, about, targets, context, token).ConfigureAwait(false);
                Use(target);
                if (target is StorageTarget { Storage: var storage })
                {
                    Use(storage);
                }
                (target, var claim) = await _engine.Files.ClaimAsync(Id, _request.Destination, target, about, _request.WriteMode.Skips(), token).ConfigureAwait(false);
                using var claimed = claim;
                if (await SkipAsync(item, index, target, about).ConfigureAwait(false) is { } left)
                {
                    return left;
                }
                // What's left of it is found, also where Naqel was stopped before the first checkpoint
                var ownFiles = transferFiles as TransferFiles;
                var source = item.Source;
                var isHere = collected != null && await CollectAsync(collected, item, index, target).ConfigureAwait(false);
                if (isHere)
                {
                    source = collected!.SourceOf(item.Path, about);
                }
                TransferResult result;
                try
                {
                    result = await RunAsync(_engine.Client.From(source).To(ownFiles?.Noted(target, item.Path) ?? target)
                        .WithCheckpointStore(new EngineStateCheckpointStore(State, Id, CheckpointKey + item.Path))
                        .WithReadBack(moving != null || _engine.ReadBack), index, isHere).ConfigureAwait(false);
                }
                catch (TransferException ex) when (CameMeanwhile(ex))
                {
                    if (await SkipAsync(item, index, target, about).ConfigureAwait(false) is not { } there)
                    {
                        throw;
                    }
                    return there;
                }

                if (moving != null && !result.ReadBack)
                {
                    throw new TransferException("The copy couldn't be compared with the original, which wasn't deleted", TransferErrorKind.Integrity, side: TransferSide.Target);
                }
                files[index] = files[index] with { Transferred = result.Transferred, Length = result.Transferred, Done = true, Location = result.Location, Parts = [] };
                var saved = new SavedFile(item.Path, StoragePathOf(target, result), result.Location, result.Transferred);
                await (ownFiles?.KeepAsync(saved, TransferFiles.PartialOf(result), token) ?? transferFiles.AddAsync(saved, CancellationToken.None)).ConfigureAwait(false);
                if (isHere)
                {
                    collected!.Delete(item.Path);
                }
                // One that's done isn't asked for its link again, but keeping all of them for each of many files takes long
                if (Stopwatch.GetElapsedTime(_linksKept) > KeepLinksEvery)
                {
                    await KeepLinksAsync().ConfigureAwait(false);
                }
                Report(Summarize(files, TransferStatus.Transferring, rate: 0));
                return saved;
            }

            // Whether a file that was to be skipped was only there once this one was written
            bool CameMeanwhile(TransferException error) => _request.WriteMode == TransferWriteMode.Skip && error.Kind == TransferErrorKind.AlreadyExists;

            // Leaves a file that's at the destination already, where that's to be, and what's at the source too; null where there's none to leave
            async Task<SavedFile?> SkipAsync(ResolvedSource item, int index, ITransferTarget target, SourceInfo about)
            {
                if (!_request.WriteMode.Skips() || transferFiles is not TransferFiles own || TargetFile.Of(target, _request.Destination, about) is not { } file
                    || await file.FindAsync(token).ConfigureAwait(false) is not { IsFolder: false } there)
                {
                    return null;
                }
                if (_request.WriteMode == TransferWriteMode.SkipUnchanged)
                {
                    var info = about is { Length: not null, LastModified: not null } ? about : await item.Source.GetInfoAsync(token).ConfigureAwait(false);
                    if (!WriteModes.IsUnchanged(there, info, file.KeepsModified))
                    {
                        return null;
                    }
                }
                var left = own.Skipped(item.Path, there);
                await own.KeepAsync(left, partial: null, token).ConfigureAwait(false);
                collected?.Delete(item.Path);
                files[index] = files[index] with { Transferred = there.Size ?? 0, Length = there.Size, Done = true, Skipped = true, Location = left.Location, Parts = [] };
                Report(Summarize(files, TransferStatus.Transferring, rate: 0));
                return left;
            }

            // Has all of a file in the work folder first, where that's to be, and answers whether it's there
            async Task<bool> CollectAsync(CollectedFiles collection, ResolvedSource item, int index, ITransferTarget target)
            {
                if (!collection.Has(item.Path))
                {
                    var length = files[index].Length;
                    if (!collection.Wants(item.Source, target) || length is not > 0
                        || !await collection.TryCollectAsync(item.Path, length.Value, (file, checkpoints) => RunAsync(_engine.Client.From(item.Source).To(file)
                            // It's compared with what came, as it may stay for long until it's sent
                            .WithCheckpointStore(checkpoints).WithReadBack(true), index, isHere: false), token).ConfigureAwait(false))
                    {
                        return false;
                    }
                }
                files[index] = files[index] with { Transferred = files[index].Length ?? 0, Parts = [] };
                return true;
            }

            async Task<TransferResult> RunAsync(TransferBuilder transfer, int index, bool isHere)
            {
                var operation = transfer.Build();
                lock (_lock)
                {
                    _current = operation;
                    Apply(operation, _request.Limits);
                }
                try
                {
                    return await operation.RunAsync(new InlineProgress(progress =>
                    {
                        var checking = progress.State == TransferState.Verifying;
                        files[index] = files[index] with { Transferred = isHere ? files[index].Transferred : progress.Transferred, Length = progress.Total ?? files[index].Length, Parts = checking || isHere ? [] : PartsOf(progress) };
                        var saved = files.Where(file => file.Done).Sum(file => file.Transferred);
                        Report(checking ? Summarize(files, TransferStatus.Checking, rate: 0) with { Checked = saved + progress.Verified }
                            // While others are to come yet, it's still transferring
                            : isHere && files.Where((_, other) => other != index).All(file => file.Done) ? Summarize(files, TransferStatus.Saving, progress.CurrentRate) with { Saved = saved + progress.Transferred }
                            : Summarize(files, TransferStatus.Transferring, progress.CurrentRate));
                    }), token).ConfigureAwait(false);
                }
                finally
                {
                    lock (_lock)
                    {
                        _current = null;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Paused, removed or stopping; the transfer kept its checkpoint
        }
        catch (Exception ex)
        {
            Report(Stopped(_snapshot) with { State = TransferStatus.Failed, Error = TransferError.From(ex) });
        }
        finally
        {
            if (_items != null)
            {
                await KeepLinksAsync().ConfigureAwait(false);
                _links = LinksNow();
                _items = null;
            }
            if (moving != null)
            {
                await moving.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    // What the transfer's link leads to. For one that moves files, nothing may be there anymore after an earlier run
    private async IAsyncEnumerable<Resolved> ResolveAsync(IReadOnlyList<ISourceResolver> sources, ResolveContext context, bool begun, [EnumeratorCancellation] CancellationToken token)
    {
        var items = Resolve.ItemsAsync(_request.Source, sources, context, cancellationToken: token).GetAsyncEnumerator(token);
        await using (items.ConfigureAwait(false))
        {
            while (true)
            {
                try
                {
                    if (!await items.MoveNextAsync().ConfigureAwait(false))
                    {
                        yield break;
                    }
                }
                catch (TransferException ex) when (_request.Move && begun && ex.Kind == TransferErrorKind.NotFound)
                {
                    yield break;
                }
                yield return items.Current;
            }
        }
    }

    // Whether a file that couldn't be moved says nothing about the others: it stays with its folders, and they go on
    private static bool KeepsOnlyItself(TransferException error) => error is
    {
        IsTransient: false, RetryDelay: null, Kind: TransferErrorKind.NotFound or TransferErrorKind.Unsupported or
        TransferErrorKind.AccessDenied or TransferErrorKind.AlreadyExists or TransferErrorKind.Integrity or TransferErrorKind.SourceChanged
    };

    private static SavedFile MovedTo(TransferFiles files, string path, string storagePath, long? length) => new(path, storagePath, files.ShownAt(storagePath), length);

    // The folders with nothing in them, as the others come with their files, where the transfer goes to a storage that has any
    private async Task MakeEmptyFoldersAsync(List<string> folders, List<KnownFile> files, CancellationToken token)
    {
        if (folders.Count == 0 || !_engine.Host.TryLocate(_request.Destination, out var storage, out var within) || storage is not IStorageFolders maker)
        {
            return;
        }
        var filled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in folders.Concat(files.Select(file => file.Path)))
        {
            for (var folder = SavedFiles.ParentOf(path); folder.Length > 0 && filled.Add(folder); folder = SavedFiles.ParentOf(folder))
            {
            }
        }
        var made = await LoadAsync<string>(FoldersKey, token).ConfigureAwait(false);
        foreach (var folder in folders.Where(folder => !filled.Contains(folder)))
        {
            var path = folder.Length == 0 ? within : RelativePath.Combine(within, folder);
            if (path.Length == 0 || await storage.GetAsync(path, token).ConfigureAwait(false) is { IsFolder: true })
            {
                continue;
            }
            // Noted first, so it's deleted with the transfer's files whatever happens
            var again = made.Contains(folder);
            if (!again)
            {
                made.Add(folder);
                await State.SetAsync(Id, FoldersKey, JsonSerializer.Serialize(made), token).ConfigureAwait(false);
            }
            try
            {
                await maker.CreateFolderAsync(path, token).ConfigureAwait(false);
            }
            catch (TransferException ex) when (again && ex.Kind == TransferErrorKind.AlreadyExists)
            {
                // From an earlier run, under a name every system takes
            }
        }
    }

    // Where a file it wrote is in its storage: as that says, or, where it doesn't, as asked for, unless it was to keep both
    // files, when that may be someone else's; in a folder of the computer by its full path
    private string? StoragePathOf(ITransferTarget target, TransferResult result) =>
        result.TargetMetadata.GetValueOrDefault(StorageMetadata.Path) is { } written ? written
        : target is StorageTarget { Mode: not WriteMode.KeepBoth } kept ? kept.Path
        : target is FileTarget && result.Location is { } location && _engine.Host.TryLocate(_request.Destination, out var storage, out _) && storage is ILocalStorage folder
            ? Path.GetRelativePath(folder.LocalPathOf(""), location).Replace(Path.DirectorySeparatorChar, '/')
        : null;

    // A transfer that stopped moves nothing, over no part
    private static TransferSnapshot Stopped(TransferSnapshot snapshot) =>
        snapshot with { Rate = 0, Files = [.. snapshot.Files.Select(file => file.Parts.Count == 0 ? file : file with { Parts = [] })] };

    private static TransferPart[] PartsOf(TransferProgress progress) =>
        [.. progress.Parts.Select(part => new TransferPart(part.Range.Start, part.Range.Length, part.Transferred, part.State))];

    private void Report(TransferSnapshot snapshot)
    {
        _snapshot = snapshot;
        _engine.Host.Report(Id, snapshot);
    }

    private void Apply(TransferOperation operation, TransferLimits limits)
    {
        operation.SetMaxBytesPerSecond(limits.MaxBytesPerSecond);
        operation.SetMaxConnections(limits.MaxConnections ?? _engine.TransferOptions.MaxConnections);
    }

    private static TransferSnapshot Summarize(List<TransferFile> files, TransferStatus state, double rate) => new()
    {
        State = state,
        Files = [.. files],
        Transferred = files.Sum(file => file.Transferred),
        Total = files.All(file => file.Length != null) ? files.Sum(file => file.Length!.Value) : null,
        Rate = rate
    };

    // Notes the plugin whose code made something the transfer holds
    private void Use(object? value)
    {
        if (PluginHost.OwnerOf(value) is { } owner)
        {
            _used[owner] = true;
        }
    }

    // A plugin's resolvers note that the transfer used the plugin when they resolve for it; Naqel's own aren't wrapped
    private IReadOnlyList<ISourceResolver> Tracked(IReadOnlyList<ISourceResolver> resolvers) =>
        [.. resolvers.Select(resolver => PluginHost.OwnerOf(resolver) is { } owner ? new TrackedSourceResolver(resolver, () => _used[owner] = true) : resolver)];

    private IReadOnlyList<ITargetResolver> Tracked(IReadOnlyList<ITargetResolver> resolvers) =>
        [.. resolvers.Select(resolver => PluginHost.OwnerOf(resolver) is { } owner ? new TrackedTargetResolver(resolver, () => _used[owner] = true) : resolver)];

    private sealed class TrackedSourceResolver(ISourceResolver inner, Action used) : ISourceResolver
    {
        public bool CanResolve(Uri reference) => inner.Takes(reference);

        public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            used();
            await foreach (var resolved in inner.ResolveAsync(reference, context, cancellationToken).ConfigureAwait(false))
            {
                yield return resolved;
            }
        }
    }

    private sealed class TrackedTargetResolver(ITargetResolver inner, Action used) : ITargetResolver
    {
        public bool CanResolve(Uri destination) => inner.Takes(destination);

        public ValueTask<ITransferTarget> ResolveAsync(Uri destination, string relativePath, SourceInfo? info, ResolveContext context, CancellationToken cancellationToken)
        {
            used();
            return inner.ResolveAsync(destination, relativePath, info, context, cancellationToken);
        }
    }

    private string NameOf(ResolvedSource item)
    {
        if (item.Info?.Name is { Length: > 0 } name)
        {
            return name;
        }
        if (item.Path.Length > 0)
        {
            return item.Path[(item.Path.LastIndexOf('/') + 1)..];
        }
        var segments = _request.Source.Segments;
        return segments.Length > 0 ? Uri.UnescapeDataString(segments[^1].TrimEnd('/')) : _request.Source.ToString();
    }

    /// <summary>
    /// A file of the transfer, as its source resolved: where it belongs, its name and its length, and where it went instead
    /// when only its source knew its name.
    /// </summary>
    private sealed record KnownFile(string Path, string Name, long? Length, string? SavedAs = null);

    /// <summary>
    /// Hands progress on at once, on the transfer's own thread, unlike <see cref="Progress{T}"/>.
    /// </summary>
    private sealed class InlineProgress(Action<TransferProgress> handler) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => handler(value);
    }
}
