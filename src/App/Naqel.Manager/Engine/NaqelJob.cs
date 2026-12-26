using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// One job of Naqel's own engine: resolves its reference, then moves its files one after another.
/// </summary>
internal sealed class NaqelJob : IEngineJob
{
    // Engine state keys: the job's files, the files done so far, and each unfinished file's checkpoint
    private const string FilesKey = "files";
    private const string DoneKey = "done";
    private const string CheckpointKey = "checkpoint:";

    // How long removing a job may take to delete what's left of its unfinished files, such as in a location that's offline
    private static readonly TimeSpan s_longestDiscard = TimeSpan.FromSeconds(5);

    private readonly NaqelEngine _engine;
    private readonly Lock _lock = new();
    private readonly ConcurrentDictionary<string, bool> _used = new(StringComparer.OrdinalIgnoreCase);
    private JobRequest _request;
    private CancellationTokenSource? _run;
    private Task? _running;
    private TransferOperation? _current;
    private volatile JobSnapshot _snapshot = JobSnapshot.Empty with { State = JobState.Paused };

    public NaqelJob(NaqelEngine engine, JobRequest request)
    {
        _engine = engine;
        _request = request;
    }

    public string Id => _request.JobId;

    public JobSnapshot Snapshot => _snapshot;

    /// <summary>The plugins the job's current or last run used.</summary>
    public IReadOnlyCollection<string> UsedPlugins => [.. _used.Keys];

    public void Start()
    {
        lock (_lock)
        {
            if (_running is { IsCompleted: false })
            {
                return;
            }
            var run = new CancellationTokenSource();
            _run = run;
            _running = Task.Run(() => RunAsync(run.Token), CancellationToken.None);
        }
    }

    public async Task PauseAsync(CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        Report(Stopped(_snapshot) with { State = JobState.Paused });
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
            await DeleteDataAsync(finished: true, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // Nothing else would find what's left of an unfinished file, but nobody asked for its files to be deleted either,
            // so where that can't be reached now, the job goes all the same
            using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limited.CancelAfter(s_longestDiscard);
            try
            {
                await DeleteDataAsync(finished: false, limited.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                Trace.TraceWarning($"What's left of the job {Id} couldn't be deleted: {ex.Message}");
            }
        }
        _engine.Files.Forget(Id);
        _engine.Forget(this);
    }

    // Each file goes to the target it went to before: an unfinished one's target discards what it kept through its own
    // abort, and a finished one is deleted from its folder, or where its storage can delete it, if they're to be. The folders
    // made for them, empty then, go too, but not the one the job saves to.
    private async Task DeleteDataAsync(bool finished, CancellationToken token)
    {
        var done = await LoadDoneAsync(token).ConfigureAwait(false);
        var (folders, within) = Folders();
        var emptied = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in await LoadFilesAsync(token).ConfigureAwait(false))
        {
            var saved = done.GetValueOrDefault(file.Path);
            if (saved != null && !finished)
            {
                continue;
            }
            emptied.Add(ParentOf(saved?.StoragePath ?? PathIn(within, file)));
            var info = new SourceInfo { Name = file.Name, Length = file.Length };
            var target = await Resolve.TargetAsync(_request.Destination, file.SavedAs ?? file.Path, info, _engine.TargetsFor(_request.Resolver), Context, token).ConfigureAwait(false);
            if (saved != null)
            {
                // Where the storage says it wrote the file; one that doesn't say wrote the path asked for, unless it kept
                // both, when that path names someone else's file
                if (target is StorageTarget { Storage: IStorageDelete deleter } kept &&
                    (saved.StoragePath ?? (kept.Mode == WriteMode.KeepBoth ? null : kept.Path)) is { } path &&
                    await kept.Storage.GetAsync(path, token).ConfigureAwait(false) is { IsFolder: false } item)
                {
                    await deleter.DeleteAsync(item, token).ConfigureAwait(false);
                }
                else if (target is FileTarget && saved.Location is { } location)
                {
                    await DeleteFileAsync(location, token).ConfigureAwait(false);
                }
                continue;
            }

            var checkpoints = new EngineStateCheckpointStore(State, Id, CheckpointKey + file.Path);
            if (await checkpoints.LoadAsync(token).ConfigureAwait(false) is { ResumeToken: { } resumeToken } checkpoint)
            {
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
        }

        foreach (var folder in emptied)
        {
            try
            {
                await (folders?.DeleteEmptyFoldersAsync(folder, within, token) ?? Task.CompletedTask).ConfigureAwait(false);
            }
            catch (TransferException ex)
            {
                // The files are gone, which is what was asked for
                Trace.TraceWarning($"The empty folder {folder} of the job {Id} couldn't be deleted: {ex.Message}");
            }
        }
    }

    // A file it wrote into a folder of the computer, where it is by its full path; one that's gone already is deleted too
    private static async Task DeleteFileAsync(string location, CancellationToken token)
    {
        var folder = new FileStorage(Path.GetDirectoryName(location)!);
        if (await folder.GetAsync(Path.GetFileName(location), token).ConfigureAwait(false) is { IsFolder: false } file)
        {
            await folder.DeleteAsync(file, token).ConfigureAwait(false);
        }
    }

    // The storage its files' folders are in, where it has any of their own, and the folder there the job saves to
    private (IStorageFolders? Storage, string Within) Folders()
    {
        if (_engine.Host.TryLocate(_request.Destination, out var storage, out var folder))
        {
            return (storage as IStorageFolders, folder);
        }
        return (_request.Destination.IsFile && _engine.Host.LocalPath(_request.Destination) is { } local ? new FileStorage(local) : null, "");
    }

    private static string ParentOf(string path) => path.LastIndexOf('/') is >= 0 and var slash ? path[..slash] : "";

    /// <summary>Where its files are in the location it saves to: where the storage said it wrote them, or where they go.</summary>
    public async Task<IReadOnlyList<string>> FilesAsync(CancellationToken token)
    {
        if (!_engine.Host.TryLocate(_request.Destination, out _, out var folder))
        {
            return [];
        }
        var done = await LoadDoneAsync(token).ConfigureAwait(false);
        return [.. (await LoadFilesAsync(token).ConfigureAwait(false)).Select(file => done.GetValueOrDefault(file.Path)?.StoragePath ?? PathIn(folder, file))];
    }

    /// <summary>Finds its files where the user moved them, from now on.</summary>
    public async Task MovedAsync(ItemMove move, CancellationToken token)
    {
        var done = await LoadDoneAsync(token).ConfigureAwait(false);
        foreach (var (path, file) in done.ToList())
        {
            if (file.StoragePath is { } saved && move.Moves(saved))
            {
                done[path] = file with { StoragePath = move.Of(saved), Location = move.Shown(file.Location, saved) };
            }
        }
        await State.SetAsync(Id, DoneKey, JsonSerializer.Serialize(done), token).ConfigureAwait(false);
        lock (_lock)
        {
            _request = _request with { Destination = move.Of(_request.Destination) };
        }
    }

    // Where a file goes in the destination, as the target resolvers have it: into a folder, or as the destination names it
    private string PathIn(string folder, KnownFile file)
    {
        var within = file.SavedAs ?? file.Path;
        return within.Length > 0 ? RelativePath.Combine(folder, within)
            : folder.Length == 0 || _request.Destination.AbsolutePath.EndsWith('/') ? RelativePath.Combine(folder, file.Name)
            : folder;
    }

    private async Task<List<KnownFile>> LoadFilesAsync(CancellationToken token)
    {
        var text = await State.GetAsync(Id, FilesKey, token).ConfigureAwait(false);
        try
        {
            return text == null ? [] : JsonSerializer.Deserialize<List<KnownFile>>(text) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public Task SetLimitsAsync(JobLimits limits, CancellationToken cancellationToken)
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

    // Resolvers can ask the user about this job through it, and write with the job's mode
    private ResolveContext Context => ResolveContext.Default
        .With(new JobContext(Id, _engine.Host.PromptFor(Id)))
        .With(_engine.Reader)
        .With(new StorageResolveOptions { Mode = _request.WriteMode })
        .With(new FileResolveOptions { Conflict = ConflictOf(_request.WriteMode) });

    private static FileConflict ConflictOf(WriteMode mode) => mode switch
    {
        WriteMode.Fail => FileConflict.Fail,
        WriteMode.KeepBoth => FileConflict.KeepBoth,
        _ => FileConflict.Overwrite
    };

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            _used.Clear();
            Report(_snapshot with { State = JobState.Preparing, Error = null });
            var done = await LoadDoneAsync(token).ConfigureAwait(false);

            // The whole reference first, so the job knows all its files and their size before moving any
            var items = new List<ResolvedSource>();
            var sources = Tracked(_engine.SourcesFor(_request.Resolver));
            var targets = Tracked(_engine.TargetsFor(_request.Resolver));
            // Only those chosen, which the resolver can see too, for a service that has to be told which files to get
            var chosen = LinkFiles.ChosenOf(_request.Settings);
            var context = chosen == null ? Context : Context.WithFilter(item => chosen.Contains(LinkFiles.IdOf(item)));
            await foreach (var item in Resolve.SourcesAsync(_request.Reference, sources, context, cancellationToken: token).ConfigureAwait(false))
            {
                Use(item.Source);
                // A single file needs its name before its target is known, such as to go into a folder of a storage; a
                // resolver that didn't describe it, to save a request, leaves that to this one request
                items.Add(item.Path.Length == 0 && item.Info?.Name is not { Length: > 0 }
                    ? new ResolvedSource(item.Source, item.Path, await item.Source.GetInfoAsync(token).ConfigureAwait(false))
                    : item);
            }
            if (items.Count == 0 && chosen != null)
            {
                throw new TransferException("None of the files chosen is there any more", TransferErrorKind.NotFound, side: TransferSide.Source);
            }
            // Those that took their names from their sources in an earlier run have them still
            var named = (await LoadFilesAsync(token).ConfigureAwait(false)).Where(file => file.SavedAs != null).DistinctBy(file => file.Path).ToDictionary(file => file.Path, StringComparer.Ordinal);
            // Kept so the job's data can be found again without resolving its reference, such as to delete it
            var known = items.Select(item => named.GetValueOrDefault(item.Path) ?? new KnownFile(item.Path, NameOf(item), item.Info?.Length)).ToList();
            var files = known.Select(file => done.TryGetValue(file.Path, out var finished)
                ? new JobFile(file.SavedAs ?? file.Path, file.Name, finished.Length, finished.Length ?? 0, Done: true, finished.Location)
                : new JobFile(file.SavedAs ?? file.Path, file.Name, file.Length, 0, Done: false)).ToList();
            await State.SetAsync(Id, FilesKey, JsonSerializer.Serialize(known), token).ConfigureAwait(false);
            // Where the user's rules say for these files, if they say; the same for the job from then on
            var content = new JobContent { Files = [.. known.Select(file => new ContentFile(file.Name, file.Length))] };
            var destination = await _engine.Host.PlaceAsync(_request, content, token).ConfigureAwait(false);
            lock (_lock)
            {
                _request = _request with { Destination = destination };
            }
            Report(Summarize(files, JobState.Transferring, rate: 0));

            var missing = new List<(string Name, TransferException Error)>();
            for (var i = 0; i < items.Count; i++)
            {
                if (files[i].Done)
                {
                    continue;
                }
                try
                {
                    await MoveAsync(items[i], i).ConfigureAwait(false);
                }
                catch (TransferException ex) when (items.Count > 1 && ex is { Side: TransferSide.Source, IsTransient: false, RetryDelay: null, Kind: TransferErrorKind.NotFound or TransferErrorKind.Unsupported })
                {
                    // One that's gone at its source doesn't keep the others from moving
                    missing.Add((files[i].Name, ex));
                    files[i] = files[i] with { Parts = [] };
                }
            }
            if (missing is [var (name, error), ..])
            {
                throw new TransferException(missing.Count == 1 ? $"{name}: {error.Message}" : $"{missing.Count} files couldn't be transferred, such as {name}: {error.Message}",
                    error.Kind, side: TransferSide.Source, innerException: error);
            }

            Report(Summarize(files, JobState.Completed, rate: 0) with { ContentComplete = true });

            async Task MoveAsync(ResolvedSource item, int index)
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
                (target, var claim) = await _engine.Files.ClaimAsync(Id, _request.Destination, target, about, token).ConfigureAwait(false);
                using var claimed = claim;
                var operation = _engine.Client.From(item.Source).To(target)
                    .WithCheckpointStore(new EngineStateCheckpointStore(State, Id, CheckpointKey + item.Path))
                    .Build();
                lock (_lock)
                {
                    _current = operation;
                    Apply(operation, _request.Limits);
                }

                TransferResult result;
                try
                {
                    result = await operation.RunAsync(new InlineProgress(progress =>
                    {
                        files[index] = files[index] with { Transferred = progress.Transferred, Length = progress.Total ?? files[index].Length, Parts = PartsOf(progress) };
                        Report(Summarize(files, JobState.Transferring, progress.CurrentRate));
                    }), token).ConfigureAwait(false);
                }
                finally
                {
                    lock (_lock)
                    {
                        _current = null;
                    }
                }

                files[index] = files[index] with { Transferred = result.Transferred, Length = result.Transferred, Done = true, Location = result.Location, Parts = [] };
                done[item.Path] = new FinishedFile(result.Transferred, result.Location, result.TargetMetadata.GetValueOrDefault(StorageMetadata.Path));
                await State.SetAsync(Id, DoneKey, JsonSerializer.Serialize(done), token).ConfigureAwait(false);
                Report(Summarize(files, JobState.Transferring, rate: 0));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Paused, removed or stopping; the transfer kept its checkpoint
        }
        catch (Exception ex)
        {
            Report(Stopped(_snapshot) with { State = JobState.Failed, Error = ex is FileInUseException inUse ? inUse.Error : JobError.From(ex) });
        }
    }

    private async Task<Dictionary<string, FinishedFile>> LoadDoneAsync(CancellationToken token)
    {
        var text = await State.GetAsync(Id, DoneKey, token).ConfigureAwait(false);
        if (text != null)
        {
            try
            {
                return JsonSerializer.Deserialize<Dictionary<string, FinishedFile>>(text) ?? [];
            }
            catch (JsonException)
            {
                // A record that can't be read means moving the files again
            }
        }
        return [];
    }

    // A job that stopped moves nothing, over no part
    private static JobSnapshot Stopped(JobSnapshot snapshot) =>
        snapshot with { Rate = 0, Files = [.. snapshot.Files.Select(file => file.Parts.Count == 0 ? file : file with { Parts = [] })] };

    private static JobPart[] PartsOf(TransferProgress progress) =>
        [.. progress.Parts.Select(part => new JobPart(part.Range.Start, part.Range.Length, part.Transferred, part.State))];

    private void Report(JobSnapshot snapshot)
    {
        _snapshot = snapshot;
        _engine.Host.Report(Id, snapshot);
    }

    private void Apply(TransferOperation operation, JobLimits limits)
    {
        operation.SetMaxBytesPerSecond(limits.MaxBytesPerSecond);
        operation.SetMaxConnections(limits.MaxConnections ?? _engine.TransferOptions.MaxConnections);
    }

    private static JobSnapshot Summarize(List<JobFile> files, JobState state, double rate) => new()
    {
        State = state,
        Files = [.. files],
        Transferred = files.Sum(file => file.Transferred),
        Total = files.All(file => file.Length != null) ? files.Sum(file => file.Length!.Value) : null,
        Rate = rate
    };

    // Notes the plugin whose code made something the job holds
    private void Use(object? value)
    {
        if (PluginHost.OwnerOf(value) is { } owner)
        {
            _used[owner] = true;
        }
    }

    // A plugin's resolvers note that the job used the plugin when they resolve for it; Naqel's own aren't wrapped
    private IReadOnlyList<ISourceResolver> Tracked(IReadOnlyList<ISourceResolver> resolvers) =>
        [.. resolvers.Select(resolver => PluginHost.OwnerOf(resolver) is { } owner ? new TrackedSourceResolver(resolver, () => _used[owner] = true) : resolver)];

    private IReadOnlyList<ITargetResolver> Tracked(IReadOnlyList<ITargetResolver> resolvers) =>
        [.. resolvers.Select(resolver => PluginHost.OwnerOf(resolver) is { } owner ? new TrackedTargetResolver(resolver, () => _used[owner] = true) : resolver)];

    private sealed class TrackedSourceResolver(ISourceResolver inner, Action used) : ISourceResolver
    {
        public bool CanResolve(Uri reference) => inner.CanResolve(reference);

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
        public bool CanResolve(Uri destination) => inner.CanResolve(destination);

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
        var segments = _request.Reference.Segments;
        return segments.Length > 0 ? Uri.UnescapeDataString(segments[^1].TrimEnd('/')) : _request.Reference.ToString();
    }

    /// <summary>
    /// A file of the job that's done: its length, where it ended up, and its path in a storage, as the storage says.
    /// </summary>
    private sealed record FinishedFile(long? Length, string? Location, string? StoragePath = null);

    /// <summary>
    /// A file of the job, as its reference resolved: where it belongs, its name and its length, and where it went instead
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
