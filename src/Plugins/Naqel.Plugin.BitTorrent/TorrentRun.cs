using System.Diagnostics;
using System.Runtime.ExceptionServices;
using MonoTorrent;
using MonoTorrent.Client;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// A torrent while it runs: it learns what it holds and where that goes, compares what's there already, has MonoTorrent
/// download the rest and gives each file its name once all of it is there and right, and shares it until it has shared enough.
/// </summary>
/// <remarks>
/// It goes in passes, each with a <see cref="TorrentStore"/> and a MonoTorrent manager of its own: one ends where something
/// that was written may be lost, isn't there anymore or isn't right, and the next finds out what's there, as MonoTorrent
/// can't be told so while it has the torrent.
/// </remarks>
internal sealed class TorrentRun : IDisposable
{
    // As a file of a server is read over connections that wait for each answer
    private const int PiecesComparedAtOnce = 4;
    private const int FilesFinishedAtOnce = 4;
    private const int MostAttempts = 3;
    private const int MostRecoveries = 3;

    private readonly BitTorrentEngine _engine;
    private readonly TorrentJob _job;
    private readonly TorrentRunOptions _options;
    private readonly Torrent _torrent;
    private readonly IJobFiles _files;
    private readonly TorrentLayout _layout;
    private readonly TorrentProgress _progress;
    private readonly PieceChecker _checker;
    private readonly BlockCache? _cache;
    private readonly SemaphoreSlim _changed = new(0, 1);
    private readonly Lock _lock = new();
    // The files that were there already and are taken for the torrent's, by their places
    private readonly HashSet<int> _found = [];
    // The pieces that weren't right where they were written, in this pass, and how often in all
    private readonly HashSet<int> _wrong = [];
    private readonly Dictionary<int, int> _attempts = [];
    private IReadOnlyList<Uri> _peers;
    // Whether all pieces that may be there were compared in this pass
    private bool _prepared;
    private int _recoveries;
    private int _doubts;
    private string? _kept;
    private bool _keptComplete;
    private long _keptUploaded = -1;

    private TorrentRun(BitTorrentEngine engine, TorrentJob job, IJobFiles files, IReadOnlyList<Uri> peers)
    {
        _engine = engine;
        _job = job;
        _options = engine.RunOptions;
        _torrent = job.Torrent!;
        _files = files;
        _layout = job.Named(files.FileName);
        _progress = job.Progress!;
        _checker = new PieceChecker(_torrent, _layout);
        _cache = engine.CacheFor(job.Request.Destination);
        _peers = peers;
    }

    /// <summary>Runs a job's torrent until it has shared enough.</summary>
    /// <exception cref="OperationCanceledException">It was stopped; its files are closed</exception>
    public static async Task RunAsync(BitTorrentEngine engine, TorrentJob job, CancellationToken cancellationToken)
    {
        var peers = job.Torrent == null ? await LearnAsync(engine, job, cancellationToken).ConfigureAwait(false) : [];
        if (job is { Placed: false, Progress.Complete: false })
        {
            // Where the user's rules say what it holds goes, if they say, which for a magnet link is known only now
            var chosen = TorrentFiles.ChosenOrAll(job.Request.Settings, job.Torrent!.Files.Count);
            job.GoesTo(await engine.Host.PlaceAsync(job.Request, TorrentFiles.ContentOf(job.Torrent, chosen), cancellationToken).ConfigureAwait(false));
        }
        var files = await WhenThereAsync(engine, job, () => engine.Host.OpenFilesAsync(job.Request, cancellationToken), cancellationToken).ConfigureAwait(false);
        using var run = new TorrentRun(engine, job, files, peers);
        await run.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose() => _changed.Dispose();

    // What a magnet link stands for, from a peer, and the peers it's known from
    private static async Task<IReadOnlyList<Uri>> LearnAsync(BitTorrentEngine engine, TorrentJob job, CancellationToken cancellationToken)
    {
        IReadOnlyList<Uri> peers = [];
        if (await engine.FetchedAsync(job.Id, cancellationToken).ConfigureAwait(false) is not { } content)
        {
            var manager = await engine.AddAsync(job, cancellationToken).ConfigureAwait(false);
            try
            {
                if (!manager.HasMetadata)
                {
                    var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    manager.TorrentStateChanged += (_, changed) =>
                    {
                        if (changed.NewState == TorrentState.Error)
                        {
                            failed.TrySetResult();
                        }
                    };
                    await manager.StartAsync().ConfigureAwait(false);
                    await (await Task.WhenAny(manager.WaitForMetadataAsync(cancellationToken), failed.Task).ConfigureAwait(false)).ConfigureAwait(false);
                    ThrowIfFailed(manager);
                }
                peers = await PeersOfAsync(manager).ConfigureAwait(false);
                content = await File.ReadAllBytesAsync(manager.MetadataPath, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await engine.StopAsync(manager).ConfigureAwait(false);
                await engine.RemoveAsync(job, manager).ConfigureAwait(false);
            }
        }
        var torrent = Torrent.Load(content);
        await engine.KeepAsync(job.Id, content, cancellationToken).ConfigureAwait(false);
        job.Learned(torrent, progress: null);
        return peers;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!await PassAsync(cancellationToken).ConfigureAwait(false))
        {
            if (_progress.Complete)
            {
                await Task.Delay(_options.FirstWait, cancellationToken).ConfigureAwait(false);
                await WhenThereAsync(_engine, _job, () => TryFilesAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // Asks a storage for something, again and again while it's gone where the torrent has all it downloads: it's shared on
    // whenever the storage is back
    private static async Task<T> WhenThereAsync<T>(BitTorrentEngine engine, TorrentJob job, Func<Task<T>> ask, CancellationToken cancellationToken)
    {
        try
        {
            for (var wait = engine.RunOptions.FirstWait; ; wait = wait * 2 < engine.RunOptions.LongestWait ? wait * 2 : engine.RunOptions.LongestWait)
            {
                try
                {
                    return await ask().ConfigureAwait(false);
                }
                catch (TransferException ex) when (ex.IsTransient && job.Progress!.Complete)
                {
                    job.StorageUnavailable = true;
                }
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            job.StorageUnavailable = false;
        }
    }

    // Opens one of the files it shares
    private async Task<bool> TryFilesAsync(CancellationToken cancellationToken)
    {
        if ((await _files.GetSavedAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(file => file.StoragePath != null) is { } file)
        {
            await (await _files.OpenAsync(file, write: false, cancellationToken).ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);
        }
        return true;
    }

    // One pass, which answers whether the torrent is done
    private async Task<bool> PassAsync(CancellationToken cancellationToken)
    {
        var store = new TorrentStore(_layout, _files, _options.Store, _cache);
        await using (store.ConfigureAwait(false))
        {
            try
            {
                if (_progress.Complete)
                {
                    await TakeFilesAsync(store, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await PrepareAsync(store, cancellationToken).ConfigureAwait(false);
                }
                if (!IsDone)
                {
                    await WatchAsync(store, await StartAsync(store).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (store.Failure is { } failure && ex is not OperationCanceledException)
            {
                if (!CanGoOn(failure))
                {
                    ExceptionDispatchInfo.Throw(failure);
                }
                return false;
            }
            finally
            {
                await EndAsync(store).ConfigureAwait(false);
            }
            if (_attempts.FirstOrDefault(piece => piece.Value >= MostAttempts) is { Value: > 0 } wrong)
            {
                var files = string.Join(", ", PlacesOf(wrong.Key).Select(place => $"'{(place == TorrentLayout.Parts ? _layout.PartsPath : _layout.Paths[place])}'"));
                throw new TransferException($"What was written to {files} isn't what's there, also after {MostAttempts} times", TransferErrorKind.Integrity, isTransient: false, side: TransferSide.Target);
            }
            // A server that never says that it has what was written is asked again later
            if (store.Doubt is { } doubt && ++_doubts > MostRecoveries)
            {
                ExceptionDispatchInfo.Throw(doubt);
            }
            if (IsDone)
            {
                await DeletePartsAsync(store, cancellationToken).ConfigureAwait(false);
            }
        }
        return IsDone;
    }

    private bool IsDone => _progress.Complete && _job.SharedEnough;

    // Whether the next pass can do something about what ended this one
    private bool CanGoOn(Exception failure)
    {
        if (_progress.Complete)
        {
            return failure is TransferException { IsTransient: true };
        }
        if (failure is FoundFileDiffersException differs)
        {
            _progress.SetFound(differs.Place, torrents: false);
            return true;
        }
        // A file that isn't there anymore, or is shorter than it was
        if (failure is TransferException { Kind: TransferErrorKind.NotFound or TransferErrorKind.Integrity } && _recoveries < MostRecoveries)
        {
            _recoveries++;
            if (failure is TransferException { Kind: TransferErrorKind.Integrity })
            {
                _progress.Doubt();
            }
            return true;
        }
        return false;
    }

    // What's there of an unfinished torrent: what was written before and is still there, and what else is there already
    private async Task PrepareAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        _prepared = false;
        _job.Enter(JobState.Preparing);
        await store.InsistAsync(_files.ForgetMissingAsync, cancellationToken).ConfigureAwait(false);
        await TakeFilesAsync(store, cancellationToken).ConfigureAwait(false);
        await FindFilesAsync(store, cancellationToken).ConfigureAwait(false);
        for (var piece = 0; piece < _torrent.PieceCount; piece++)
        {
            var places = PlacesOf(piece).ToList();
            if (_progress.Has(piece) && places.Exists(place => store.FileAt(place) == null))
            {
                _progress.Set(piece, there: false);
            }
            // Naqel ended after a file got its name and before that it has its pieces was kept
            else if (_layout.Needed[piece] && !_progress.Has(piece) && places.TrueForAll(place => store.FileAt(place) is { Whole: true }))
            {
                _progress.Set(piece, there: true, sure: false);
            }
        }
        await CompareAsync(store, cancellationToken).ConfigureAwait(false);
        await TakeFoundAsync(store, cancellationToken).ConfigureAwait(false);
        _prepared = true;
    }

    // The files the job made before
    private async Task TakeFilesAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        foreach (var file in await _files.GetUnfinishedAsync(cancellationToken).ConfigureAwait(false))
        {
            if (TorrentStore.PlaceOf(file) is { } place && place >= TorrentLayout.Parts && place < _torrent.Files.Count)
            {
                store.Take(place, file, whole: false);
            }
        }
        var saved = (await _files.GetSavedAsync(cancellationToken).ConfigureAwait(false))
            .Select(file => (Place: TorrentStore.PlaceOf(file), File: file))
            .Where(saved => saved.Place >= 0 && saved.Place < _torrent.Files.Count)
            .Select(saved => (saved.Place!.Value, saved.File)).ToList();
        foreach (var (place, file) in saved)
        {
            store.Take(place, file, whole: true);
        }
        _job.SetSaved(saved);
    }

    // Files that were there before the job and may be the torrent's, as they have the same names and lengths
    private async Task FindFilesAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        _found.Clear();
        var places = _layout.Wanted.Where(place => store.FileAt(place) == null && _progress.IsTorrents(place) != false).ToDictionary(place => _layout.Paths[place], StringComparer.Ordinal);
        if (places.Count == 0)
        {
            return;
        }
        foreach (var file in await store.InsistAsync(token => _files.FindAsync(places.Keys, token), cancellationToken).ConfigureAwait(false))
        {
            var place = places[file.Path];
            if (file.Length != _layout.LengthOf(place))
            {
                continue;
            }
            store.TakeFound(place, file);
            _found.Add(place);
            if (_progress.IsTorrents(place) == null)
            {
                foreach (var piece in _layout.PiecesOf(place))
                {
                    _progress.Set(piece, there: true, sure: false);
                }
            }
        }
    }

    // Compares the pieces that may be there with the torrent's hashes, as the storage has them
    private async Task CompareAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        var unsure = Enumerable.Range(0, _torrent.PieceCount).Where(piece => _progress.Unsure[piece]).ToList();
        if (unsure.Count == 0)
        {
            return;
        }
        _job.SetChecked(_layout.Total - unsure.Sum(BytesOf));
        _job.Enter(JobState.Checking);
        await Parallel.ForEachAsync(unsure, Together(cancellationToken), async (piece, token) =>
        {
            var right = await _checker.IsRightAsync(piece, store.ReadStoredAsync, token).ConfigureAwait(false) == true;
            lock (_lock)
            {
                _progress.Set(piece, right, sure: false);
            }
            _job.AddChecked(BytesOf(piece));
        }).ConfigureAwait(false);
        store.DoubtUnfinished();
        foreach (var piece in unsure.Where(piece => !_progress.Has(piece)))
        {
            // It's not the job's to change a file it saved, so the user has to delete it, and until then this finds it again
            var places = PlacesOf(piece).ToList();
            if (places.TrueForAll(place => store.FileAt(place) is { Whole: true }))
            {
                throw new TransferException($"The file '{_layout.Paths[places[0]]}' was changed after it was saved", TransferErrorKind.Integrity, isTransient: false, side: TransferSide.Target);
            }
        }
    }

    // Whether the files that were there are the torrent's, now they're compared: one is where all pieces it alone has are
    // right, and otherwise what's right of it is copied into one of the job's own, as it isn't the job's to change
    private async Task TakeFoundAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        foreach (var place in _found.Where(place => _progress.IsTorrents(place) == null).ToList())
        {
            var alone = _layout.PiecesOf(place).Where(piece => PlacesOf(piece).All(other => other == place)).ToList();
            if (alone.TrueForAll(_progress.Has))
            {
                // One without any is compared as its pieces come
                if (alone.Count > 0)
                {
                    _progress.SetFound(place, torrents: true);
                }
                continue;
            }
            var file = store.FileAt(place)!.Value.File;
            await store.LeaveFoundAsync(place, cancellationToken).ConfigureAwait(false);
            _found.Remove(place);
            _progress.SetFound(place, torrents: false);
            var from = await store.InsistAsync(token => _files.OpenAsync(file, write: false, token), cancellationToken).ConfigureAwait(false);
            await using (from.ConfigureAwait(false))
            {
                foreach (var piece in _layout.PiecesOf(place).Where(_progress.Has))
                {
                    await CopyAsync(store, from, place, piece, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task CopyAsync(TorrentStore store, IStorageFile from, int place, int piece, CancellationToken cancellationToken)
    {
        var (_, start, length) = _layout.SegmentsOf(piece).First(segment => segment.Place == place);
        var buffer = new byte[Math.Min(length, _options.Store.LargestWrite)];
        for (var done = 0; done < length;)
        {
            var content = buffer.AsMemory(0, Math.Min(buffer.Length, length - done));
            var position = start + done;
            if (await store.InsistAsync(token => from.ReadAsync(position, content, token), cancellationToken).ConfigureAwait(false) != content.Length)
            {
                _progress.Set(piece, there: false);
                return;
            }
            await store.WriteAsync(place, position, content).ConfigureAwait(false);
            done += content.Length;
        }
    }

    // Has MonoTorrent go on from the pieces that are there
    private async Task<TorrentManager> StartAsync(TorrentStore store)
    {
        var manager = await _engine.AddAsync(_job, CancellationToken.None).ConfigureAwait(false);
        foreach (var place in Enumerable.Range(0, manager.Files.Count).Except(_layout.Wanted))
        {
            await manager.SetFilePriorityAsync(manager.Files[place], Priority.DoNotDownload).ConfigureAwait(false);
        }
        _engine.Writer.Use(manager, store);
        await manager.LoadFastResumeAsync(new FastResume(manager.InfoHashes, _progress.All!, new BitField(_torrent.PieceCount)!)).ConfigureAwait(false);
        if (!_torrent.IsPrivate && _peers.Count > 0)
        {
            await manager.AddPeersAsync(_peers.Select(peer => new PeerInfo(peer))).ConfigureAwait(false);
        }
        manager.TorrentStateChanged += (_, _) => Changed();
        manager.PieceHashed += (_, hashed) =>
        {
            // Only one that may be a file's last is waited for
            if (hashed.HashPassed && PlacesOf(hashed.PieceIndex).Any(place => place >= 0 && manager.Files[place].BitField.AllTrue))
            {
                Changed();
            }
        };
        await manager.StartAsync().ConfigureAwait(false);
        return manager;
    }

    // Finishes the files as their pieces come, and shares them, until it's done or what's there has to be looked at again
    private async Task WatchAsync(TorrentStore store, TorrentManager manager, CancellationToken cancellationToken)
    {
        _ = store.Failed.ContinueWith(_ => Changed(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        var left = _layout.Wanted.Where(place => store.FileAt(place) is not { Whole: true }).ToHashSet();
        _job.SetChecked(_layout.Wanted.Where(place => !left.Contains(place)).Sum(_layout.LengthOf));
        var finishing = new Dictionary<int, Task<bool>>();
        long? enough = null;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            for (long kept = Stopwatch.GetTimestamp(), flushed = kept; ; await _changed.WaitAsync(_options.Interval, cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (store.Failure is { } failure)
                {
                    ExceptionDispatchInfo.Throw(failure);
                }
                ThrowIfFailed(manager);
                foreach (var (place, finished) in finishing.Where(file => file.Value.IsCompleted).ToList())
                {
                    finishing.Remove(place);
                    if (!await finished.ConfigureAwait(false))
                    {
                        return;
                    }
                    left.Remove(place);
                    _job.AddSaved(place, store.FileAt(place)!.Value.File);
                }
                if (left.Count == 0 && !_progress.Complete)
                {
                    if (!await CompleteAsync(store, manager, cancellationToken).ConfigureAwait(false) || IsDone)
                    {
                        return;
                    }
                }
                else if (IsDone)
                {
                    enough ??= Stopwatch.GetTimestamp();
                    if (Stopwatch.GetElapsedTime(enough.Value) >= _options.LastWait || !await IsDownloadedAsync(manager).ConfigureAwait(false))
                    {
                        return;
                    }
                }
                foreach (var place in left.Where(place => !finishing.ContainsKey(place) && manager.Files[place].BitField.AllTrue).Take(FilesFinishedAtOnce - finishing.Count).ToList())
                {
                    finishing[place] = Task.Run(() => FinishAsync(store, place, stopping.Token), CancellationToken.None);
                }
                if (!_progress.Complete)
                {
                    _job.Enter(manager.State switch
                    {
                        TorrentState.Downloading => JobState.Transferring,
                        // All of it is there, and is compared, file by file
                        TorrentState.Seeding => _files.ReadsBack ? JobState.Checking : JobState.Transferring,
                        _ => JobState.Preparing
                    });
                    if (store.IsDirty && Stopwatch.GetElapsedTime(flushed) >= _options.FlushInterval)
                    {
                        // What was there before is on the disk after
                        var pieces = new BitField(manager.Bitfield);
                        if (!await store.FlushAsync(place: null, cancellationToken).ConfigureAwait(false))
                        {
                            return;
                        }
                        _progress.Take(pieces!, flushed: true);
                        _doubts = 0;
                        flushed = Stopwatch.GetTimestamp();
                    }
                }
                if (Stopwatch.GetElapsedTime(kept) >= (_progress.Complete ? _options.FlushInterval : _options.KeepInterval))
                {
                    if (!_progress.Complete)
                    {
                        _progress.Take(new BitField(manager.Bitfield)!, flushed: false);
                    }
                    await KeepAsync(cancellationToken).ConfigureAwait(false);
                    kept = Stopwatch.GetTimestamp();
                }
                await store.CloseIdleAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await stopping.CancelAsync().ConfigureAwait(false);
            await ((Task)Task.WhenAll(finishing.Values)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    // Whether a peer has yet to get all of it: what was sent to it last may be on its way, and nobody else may have that
    private static async Task<bool> IsDownloadedAsync(TorrentManager manager) =>
        (await manager.GetPeersAsync().ConfigureAwait(false)).Exists(peer => peer.IsConnected && !peer.BitField.AllTrue);

    // All files are saved, and only shared from now on
    private async Task<bool> CompleteAsync(TorrentStore store, TorrentManager manager, CancellationToken cancellationToken)
    {
        // What's shared of files that weren't chosen
        if (!await store.FlushAsync(place: null, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }
        _progress.Take(new BitField(manager.Bitfield)!, flushed: true);
        _progress.Complete = true;
        await KeepAsync(cancellationToken).ConfigureAwait(false);
        _job.Report();
        return true;
    }

    // Gives a file its name once the storage has all of it, compared where it's to be; false where it hasn't
    private async Task<bool> FinishAsync(TorrentStore store, int place, CancellationToken cancellationToken)
    {
        try
        {
            if (!await store.FlushAsync(place, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
            // One that was there already was compared
            if (_files.ReadsBack && _layout.LengthOf(place) > 0 && !_found.Contains(place))
            {
                if (!await IsRightAsync(store, place, cancellationToken).ConfigureAwait(false))
                {
                    return false;
                }
            }
            else
            {
                _job.AddChecked(_layout.LengthOf(place));
            }
            return await store.CompleteAsync(place, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Changed();
        }
    }

    private async Task<bool> IsRightAsync(TorrentStore store, int place, CancellationToken cancellationToken)
    {
        var file = store.FileAt(place)!.Value.File;
        var back = await store.InsistAsync(token => _files.OpenReadBackAsync(file, token), cancellationToken).ConfigureAwait(false);
        var right = true;
        await using (back.ConfigureAwait(false))
        {
            await Parallel.ForEachAsync(_layout.PiecesOf(place), Together(cancellationToken), async (piece, token) =>
            {
                // One the torrent has no hash of can't be compared
                if (await _checker.IsRightAsync(piece, ReadAsync, token).ConfigureAwait(false) == false)
                {
                    lock (_lock)
                    {
                        _wrong.Add(piece);
                        right = false;
                    }
                }
                _job.AddChecked(_layout.SegmentsOf(piece).Where(segment => segment.Place == place).Sum(segment => segment.Length));
            }).ConfigureAwait(false);
        }
        return right;

        async Task<bool> ReadAsync(int other, long offset, Memory<byte> buffer, CancellationToken token) =>
            other == place
                ? await store.InsistAsync(again => back.ReadAsync(offset, buffer, again), token).ConfigureAwait(false) == buffer.Length
                : await store.ReadStoredAsync(other, offset, buffer, token).ConfigureAwait(false);
    }

    // Ends a pass: MonoTorrent stops, the files are closed, and what's there of them is kept
    private async Task EndAsync(TorrentStore store)
    {
        BitField? pieces = null;
        if (_job.Manager is { } manager)
        {
            _peers = await PeersOfAsync(manager).ConfigureAwait(false);
            _ = _job.Uploaded;
            await _engine.StopAsync(manager).ConfigureAwait(false);
            pieces = new BitField(manager.Bitfield);
        }
        var flushed = await store.CloseAsync().ConfigureAwait(false);
        if (!_progress.Complete)
        {
            pieces ??= _progress.All;
            foreach (var piece in store.Lost.Concat(_wrong))
            {
                pieces[piece] = false;
            }
            foreach (var piece in _wrong)
            {
                _attempts[piece] = _attempts.GetValueOrDefault(piece) + 1;
            }
            _wrong.Clear();
            _progress.Take(pieces!, flushed && _prepared);
        }
        await _engine.RemoveAsync(_job, _job.Manager).ConfigureAwait(false);
        await KeepAsync(CancellationToken.None).ConfigureAwait(false);
    }

    // What it has and uploaded, for after a restart
    private async Task KeepAsync(CancellationToken cancellationToken)
    {
        // Once complete, nothing of it changes
        if (!_keptComplete && _progress.Serialize() is var pieces && pieces != _kept)
        {
            await _engine.Host.State.SetAsync(_job.Request.JobId, TorrentProgress.Key, pieces, cancellationToken).ConfigureAwait(false);
            (_kept, _keptComplete) = (pieces, _progress.Complete);
        }
        if (_job.Uploaded is var uploaded && uploaded != _keptUploaded)
        {
            await _engine.Host.State.SetAsync(_job.Request.JobId, TorrentJob.UploadedKey, uploaded.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
            _keptUploaded = uploaded;
        }
    }

    // What nobody needs once it isn't shared anymore; where it can't be deleted now, it is with the job
    private static async Task DeletePartsAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        try
        {
            await store.DeletePartsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (TransferException)
        {
        }
    }

    private static void ThrowIfFailed(TorrentManager manager)
    {
        if (manager.Error is { } error)
        {
            throw new TransferException(error.Exception.Message, TransferErrorKind.Unknown, isTransient: false, innerException: error.Exception);
        }
    }

    private void Changed()
    {
        try
        {
            _changed.Release();
        }
        catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException)
        {
            // It's to be looked at already, or never again: MonoTorrent tells of a torrent that stopped a little later
        }
    }

    // The files that have something of a piece, as they're kept (TorrentLayout.Parts too)
    private IEnumerable<int> PlacesOf(int piece) =>
        _layout.SegmentsOf(piece).Where(segment => segment.Place != null).Select(segment => _layout.Locate(segment.Place!.Value, segment.Start)?.Place).OfType<int>().Distinct();

    // How much of a piece is of files that are downloaded
    private long BytesOf(int piece) => _layout.SegmentsOf(piece).Where(segment => segment.Place is { } place && _layout.Locate(place, segment.Start) is { Place: >= 0 }).Sum(segment => (long)segment.Length);

    private static ParallelOptions Together(CancellationToken cancellationToken) => new() { MaxDegreeOfParallelism = PiecesComparedAtOnce, CancellationToken = cancellationToken };

    private static async Task<IReadOnlyList<Uri>> PeersOfAsync(TorrentManager manager) => [.. (await manager.GetPeersAsync().ConfigureAwait(false)).Select(peer => peer.Uri).Distinct()];
}
