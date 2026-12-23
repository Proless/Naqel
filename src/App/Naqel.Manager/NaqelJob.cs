using System.Collections.Concurrent;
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
            await DeleteDataAsync(cancellationToken).ConfigureAwait(false);
        }
        _engine.Forget(this);
    }

    // Each file goes to the target it went to before: an unfinished one's target discards what it kept through its own
    // abort, and a finished one is deleted where its storage can delete it
    private async Task DeleteDataAsync(CancellationToken token)
    {
        var done = await LoadDoneAsync(token).ConfigureAwait(false);
        foreach (var file in await LoadFilesAsync(token).ConfigureAwait(false))
        {
            var info = new SourceInfo { Name = file.Name, Length = file.Length };
            var target = await Resolve.TargetAsync(_request.Destination, file.Path, info, _engine.TargetResolvers, Context, token).ConfigureAwait(false);
            if (done.TryGetValue(file.Path, out var finished))
            {
                // Where the storage says it wrote the file; one that doesn't say wrote the path asked for, unless it kept
                // both, when that path names someone else's file
                if (target is StorageTarget { Storage: IStorageDelete deleter } kept &&
                    (finished.StoragePath ?? (kept.Mode == WriteMode.KeepBoth ? null : kept.Path)) is { } path &&
                    await kept.Storage.GetAsync(path, token).ConfigureAwait(false) is { IsFolder: false } item)
                {
                    await deleter.DeleteAsync(item, token).ConfigureAwait(false);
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
        .With(new JobContext(Id, _engine.Host.InteractionFor(Id)))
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
            var context = Context;
            var sources = Tracked(_engine.SourceResolvers);
            var targets = Tracked(_engine.TargetResolvers);
            var chosen = LinkFiles.ChosenOf(_request.Settings);
            await foreach (var item in Resolve.SourcesAsync(_request.Reference, sources, context, cancellationToken: token).ConfigureAwait(false))
            {
                if (chosen?.Contains(LinkFiles.IdOf(item)) == false)
                {
                    continue;
                }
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
            var files = items.Select(item => done.TryGetValue(item.Path, out var finished)
                ? new JobFile(item.Path, NameOf(item), finished.Length, finished.Length ?? 0, Done: true, finished.Location)
                : new JobFile(item.Path, NameOf(item), item.Info?.Length, 0, Done: false)).ToList();
            // Kept so the job's data can be found again without resolving its reference, such as to delete it
            var known = files.Select(file => new KnownFile(file.Path, file.Name, file.Length)).ToList();
            await State.SetAsync(Id, FilesKey, JsonSerializer.Serialize(known), token).ConfigureAwait(false);
            Report(Summarize(files, JobState.Transferring, rate: 0));

            for (var i = 0; i < items.Count; i++)
            {
                if (files[i].Done)
                {
                    continue;
                }
                var item = items[i];
                var index = i;
                var target = await Resolve.TargetAsync(_request.Destination, item.Path, item.Info, targets, context, token).ConfigureAwait(false);
                Use(target);
                if (target is StorageTarget { Storage: var storage })
                {
                    Use(storage);
                }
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

            Report(Summarize(files, JobState.Completed, rate: 0) with { ContentComplete = true });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Paused, removed or stopping; the transfer kept its checkpoint
        }
        catch (Exception ex)
        {
            Report(Stopped(_snapshot) with { State = JobState.Failed, Error = JobError.From(ex) });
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
    /// A file of the job, as its reference resolved: where it belongs, its name and its length.
    /// </summary>
    private sealed record KnownFile(string Path, string Name, long? Length);

    /// <summary>
    /// Hands progress on at once, on the transfer's own thread, unlike <see cref="Progress{T}"/>.
    /// </summary>
    private sealed class InlineProgress(Action<TransferProgress> handler) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => handler(value);
    }
}
