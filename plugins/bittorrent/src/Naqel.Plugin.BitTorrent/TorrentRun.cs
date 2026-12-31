using System.Diagnostics;
using System.Runtime.ExceptionServices;
using MonoTorrent;
using MonoTorrent.Client;
using MonoTorrent.PiecePicking;
using Naqel.Plugins;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// A torrent while it runs: it learns what it holds and where that goes, has MonoTorrent download what isn't there yet, and
/// shares it until it has shared enough. How its files are written depends on where they go: anywhere in them, as the pieces
/// come (<see cref="DirectRun"/>), or each from its start to its end (<see cref="InOrderRun"/>), out of the transfer's work folder.
/// </summary>
/// <remarks>
/// It goes in passes, each with a <see cref="TorrentStore"/> and a MonoTorrent manager of its own: one ends where something
/// has to be done about what's there, such as when some of it may be lost, and the next finds out what is, as MonoTorrent can't
/// be told so while it has the torrent.
/// </remarks>
internal abstract class TorrentRun : IDisposable
{
    /// <summary>How often a piece or a file is tried that isn't as it's to be.</summary>
    protected const int MostAttempts = 3;

    // As a file of a server is read over connections that wait for each answer
    private const int PiecesComparedAtOnce = 4;
    private const int MostRecoveries = 3;

    private readonly BlockCache? _cache;
    private readonly SemaphoreSlim _changed = new(0, 1);
    private IReadOnlyList<Uri> _peers;
    private int _recoveries;
    private string? _kept;
    private bool _keptComplete;
    private long _keptUploaded = -1;

    /// <summary>A run of a transfer whose torrent is known.</summary>
    /// <param name="engine">The engine</param>
    /// <param name="transfer">The transfer</param>
    /// <param name="files">The transfer's files</param>
    /// <param name="peers">The peers the torrent is known from</param>
    protected TorrentRun(BitTorrentEngine engine, TorrentTransfer transfer, ITransferFiles files, IReadOnlyList<Uri> peers)
    {
        Engine = engine;
        Transfer = transfer;
        Options = engine.RunOptions;
        Torrent = transfer.Torrent!;
        Files = files;
        Layout = transfer.Named(files.FileName);
        Progress = transfer.Progress!;
        Checker = new PieceChecker(Torrent, Layout);
        _cache = engine.CacheFor(transfer.Request.Destination);
        _peers = peers;
    }

    /// <summary>The engine.</summary>
    protected BitTorrentEngine Engine { get; }

    /// <summary>The transfer.</summary>
    protected TorrentTransfer Transfer { get; }

    /// <summary>How it goes about it.</summary>
    protected TorrentRunOptions Options { get; }

    /// <summary>What it downloads.</summary>
    protected Torrent Torrent { get; }

    /// <summary>The transfer's files.</summary>
    protected ITransferFiles Files { get; }

    /// <summary>Where the torrent's content goes.</summary>
    protected TorrentLayout Layout { get; }

    /// <summary>What's there of it, as it's kept.</summary>
    protected TorrentProgress Progress { get; }

    /// <summary>Compares pieces with the torrent's hashes.</summary>
    protected PieceChecker Checker { get; }

    /// <summary>Whether what it saves can be read again for others.</summary>
    protected virtual bool CanShare => true;

    private bool IsDone => Progress.Complete && (Transfer.SharedEnough || !CanShare);

    /// <summary>Runs a transfer's torrent until it has shared enough.</summary>
    /// <exception cref="OperationCanceledException">It was stopped; its files are closed</exception>
    public static async Task RunAsync(BitTorrentEngine engine, TorrentTransfer transfer, CancellationToken cancellationToken)
    {
        var peers = transfer.Torrent == null ? await LearnAsync(engine, transfer, cancellationToken).ConfigureAwait(false) : [];
        if (transfer is { Placed: false, Progress.Complete: false })
        {
            // Where the user's rules say what it holds goes, if they say, which for a magnet link is known only now
            var chosen = TorrentFiles.ChosenOrAll(transfer.Request.Settings, transfer.Torrent!.Files.Count);
            transfer.GoesTo(await engine.Host.PlaceAsync(transfer.Request, TorrentFiles.ContentOf(transfer.Torrent, chosen), cancellationToken).ConfigureAwait(false));
        }
        var files = await WhenThereAsync(engine, transfer, () => engine.Host.OpenFilesAsync(transfer.Request, cancellationToken), cancellationToken).ConfigureAwait(false);
        using TorrentRun run = files.RandomAccess ? new DirectRun(engine, transfer, files, peers) : await InOrderRun.OpenAsync(engine, transfer, files, peers, cancellationToken).ConfigureAwait(false);
        await run.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Downloads what isn't there yet, until all of it is saved (<see cref="TorrentProgress.Complete"/>), or another pass has to go on.</summary>
    /// <param name="store">The files of the pass</param>
    /// <param name="cancellationToken">Stops it</param>
    protected abstract Task DownloadAsync(TorrentStore store, CancellationToken cancellationToken);

    /// <summary>Has MonoTorrent share a torrent of which all is saved.</summary>
    /// <param name="store">The files of the pass, with those that are saved</param>
    /// <param name="cancellationToken">Stops it</param>
    /// <returns>MonoTorrent's, or <c>null</c> where it can't be shared</returns>
    protected virtual async Task<TorrentManager?> StartSharingAsync(TorrentStore store, CancellationToken cancellationToken) =>
        await StartAsync(store, static (_, _) => { }).ConfigureAwait(false);

    /// <summary>A pass ends: MonoTorrent stops next.</summary>
    protected virtual void Ending()
    {
    }

    /// <summary>Notes what's there once MonoTorrent stopped and the files are closed.</summary>
    /// <param name="store">The files of the pass</param>
    /// <param name="pieces">What MonoTorrent had, if it had the torrent</param>
    /// <param name="flushed">Whether all that was written is on the storage's disk</param>
    protected abstract void Ended(TorrentStore store, BitField? pieces, bool flushed);

    /// <summary>Fails the torrent where another pass would only end as this one did.</summary>
    protected virtual void ThrowIfHopeless(TorrentStore store)
    {
    }

    /// <summary>Whether the next pass can do something about what ended this one.</summary>
    protected virtual bool CanGoOn(Exception failure)
    {
        if (Progress.Complete)
        {
            return failure is TransferException { IsTransient: true };
        }
        // A file that isn't there anymore, or is shorter than it was
        if (failure is TransferException { Kind: TransferErrorKind.NotFound or TransferErrorKind.Integrity } && _recoveries < MostRecoveries)
        {
            _recoveries++;
            if (failure is TransferException { Kind: TransferErrorKind.Integrity })
            {
                Progress.Doubt();
            }
            return true;
        }
        return false;
    }

    /// <summary>Ends what it uses.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _changed.Dispose();
        }
    }

    /// <summary>Has MonoTorrent go on from the pieces that are there.</summary>
    /// <param name="content">Where it reads and writes them</param>
    /// <param name="came">Hears of each piece that came and is right</param>
    /// <param name="has">The pieces MonoTorrent has to begin with; all that are there, unless said</param>
    /// <param name="picker">Makes what chooses the pieces to ask for; MonoTorrent's own, unless there's one</param>
    protected async Task<TorrentManager> StartAsync(ITorrentContent content, Action<TorrentManager, int> came, ReadOnlyBitField? has = null, Func<TorrentManager, IPieceRequester>? picker = null)
    {
        var manager = await Engine.AddAsync(Transfer, CancellationToken.None).ConfigureAwait(false);
        foreach (var place in Enumerable.Range(0, manager.Files.Count).Except(Layout.Wanted))
        {
            await manager.SetFilePriorityAsync(manager.Files[place], Priority.DoNotDownload).ConfigureAwait(false);
        }
        Engine.Writer.Use(manager, content);
        if (picker != null)
        {
            await manager.ChangePickerAsync(picker(manager)).ConfigureAwait(false);
        }
        await manager.LoadFastResumeAsync(new FastResume(manager.InfoHashes, has ?? Progress.All!, new BitField(Torrent.PieceCount)!)).ConfigureAwait(false);
        if (!Torrent.IsPrivate && _peers.Count > 0)
        {
            await manager.AddPeersAsync(_peers.Select(peer => new PeerInfo(peer))).ConfigureAwait(false);
        }
        manager.TorrentStateChanged += (_, _) => Changed();
        manager.PieceHashed += (_, hashed) =>
        {
            if (hashed.HashPassed)
            {
                came(manager, hashed.PieceIndex);
            }
        };
        await manager.StartAsync().ConfigureAwait(false);
        return manager;
    }

    /// <summary>Waits until something may have changed (<see cref="Changed"/>), or a moment (<see cref="TorrentRunOptions.Interval"/>).</summary>
    protected Task WaitAsync(CancellationToken cancellationToken) => _changed.WaitAsync(Options.Interval, cancellationToken);

    /// <summary>Has it look at once what changed.</summary>
    protected void Changed()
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

    /// <summary>Takes the files the transfer made before.</summary>
    protected async Task TakeFilesAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        foreach (var file in await Files.GetUnfinishedAsync(cancellationToken).ConfigureAwait(false))
        {
            if (TorrentStore.PlaceOf(file) is { } place && place >= TorrentLayout.Parts && place < Torrent.Files.Count)
            {
                store.Take(place, file, whole: false);
            }
        }
        var saved = (await Files.GetSavedAsync(cancellationToken).ConfigureAwait(false))
            .Select(file => (Place: TorrentStore.PlaceOf(file), File: file))
            .Where(saved => saved.Place >= 0 && saved.Place < Torrent.Files.Count)
            .Select(saved => (saved.Place!.Value, saved.File)).ToList();
        foreach (var (place, file) in saved)
        {
            store.Take(place, file, whole: true);
        }
        Transfer.SetSaved(saved);
    }

    /// <summary>Keeps what it has and uploaded, for after a restart.</summary>
    protected async Task KeepAsync(CancellationToken cancellationToken)
    {
        // Once complete, nothing of it changes
        if (!_keptComplete && Progress.Serialize() is var pieces && pieces != _kept)
        {
            await Engine.Host.State.SetAsync(Transfer.Request.TransferId, TorrentProgress.Key, pieces, cancellationToken).ConfigureAwait(false);
            (_kept, _keptComplete) = (pieces, Progress.Complete);
        }
        if (Transfer.Uploaded is var uploaded && uploaded != _keptUploaded)
        {
            await Engine.Host.State.SetAsync(Transfer.Request.TransferId, TorrentTransfer.UploadedKey, uploaded.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
            _keptUploaded = uploaded;
        }
    }

    /// <summary>Throws why its files or MonoTorrent failed, where one did.</summary>
    protected static void ThrowIfFailed(TorrentStore store, TorrentManager manager)
    {
        if (store.Failure is { } failure)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
        ThrowIfFailed(manager);
    }

    /// <summary>The files that have something of a piece, as they're kept (<see cref="TorrentLayout.Parts"/> too).</summary>
    protected IEnumerable<int> PlacesOf(int piece) =>
        Layout.SegmentsOf(piece).Where(segment => segment.Place != null).Select(segment => Layout.Locate(segment.Place!.Value, segment.Start)?.Place).OfType<int>().Distinct();

    /// <summary>How much of a piece is of files that are downloaded.</summary>
    protected long BytesOf(int piece) => Layout.SegmentsOf(piece).Where(segment => segment.Place is { } place && Layout.Locate(place, segment.Start) is { Place: >= 0 }).Sum(segment => (long)segment.Length);

    /// <summary>As many at once as a server reads at once.</summary>
    protected static ParallelOptions Together(CancellationToken cancellationToken) => new() { MaxDegreeOfParallelism = PiecesComparedAtOnce, CancellationToken = cancellationToken };

    // What a magnet link stands for, from a peer, and the peers it's known from
    private static async Task<IReadOnlyList<Uri>> LearnAsync(BitTorrentEngine engine, TorrentTransfer transfer, CancellationToken cancellationToken)
    {
        IReadOnlyList<Uri> peers = [];
        if (await engine.FetchedAsync(transfer.Id, cancellationToken).ConfigureAwait(false) is not { } content)
        {
            var manager = await engine.AddAsync(transfer, cancellationToken).ConfigureAwait(false);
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
                    await manager.ChangePickerAsync(new NoPieces()).ConfigureAwait(false);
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
                await engine.RemoveAsync(transfer, manager).ConfigureAwait(false);
            }
        }
        var torrent = Torrent.Load(content);
        await engine.KeepAsync(transfer.Id, content, cancellationToken).ConfigureAwait(false);
        transfer.Learned(torrent, progress: null);
        return peers;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!await PassAsync(cancellationToken).ConfigureAwait(false))
        {
            if (Progress.Complete)
            {
                await Task.Delay(Options.FirstWait, cancellationToken).ConfigureAwait(false);
                await WhenThereAsync(Engine, Transfer, () => TryFilesAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // Asks a storage for something, again and again while it's gone where the torrent has all it downloads: it's shared on
    // whenever the storage is back
    private static async Task<T> WhenThereAsync<T>(BitTorrentEngine engine, TorrentTransfer transfer, Func<Task<T>> ask, CancellationToken cancellationToken)
    {
        try
        {
            for (var wait = engine.RunOptions.FirstWait; ; wait = wait * 2 < engine.RunOptions.LongestWait ? wait * 2 : engine.RunOptions.LongestWait)
            {
                try
                {
                    return await ask().ConfigureAwait(false);
                }
                catch (TransferException ex) when (ex.IsTransient && transfer.Progress!.Complete)
                {
                    transfer.StorageUnavailable = true;
                }
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            transfer.StorageUnavailable = false;
        }
    }

    // Opens one of the files it shares
    private async Task<bool> TryFilesAsync(CancellationToken cancellationToken)
    {
        if ((await Files.GetSavedAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(file => file.StoragePath != null) is { } file)
        {
            await (await Files.OpenAsync(file, write: false, cancellationToken).ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);
        }
        return true;
    }

    // One pass, which answers whether the torrent is done
    private async Task<bool> PassAsync(CancellationToken cancellationToken)
    {
        var store = new TorrentStore(Layout, Files, Options.Store, _cache);
        await using (store.ConfigureAwait(false))
        {
            _ = store.Failed.ContinueWith(_ => Changed(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            try
            {
                if (Progress.Complete)
                {
                    await TakeFilesAsync(store, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await DownloadAsync(store, cancellationToken).ConfigureAwait(false);
                }
                if (Progress.Complete && !IsDone && (Transfer.Manager ?? await StartSharingAsync(store, cancellationToken).ConfigureAwait(false)) is { } manager)
                {
                    await ShareAsync(store, manager, cancellationToken).ConfigureAwait(false);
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
            ThrowIfHopeless(store);
            if (IsDone)
            {
                await DeletePartsAsync(store, cancellationToken).ConfigureAwait(false);
            }
        }
        return IsDone;
    }

    // Shares the files until it's done
    private async Task ShareAsync(TorrentStore store, TorrentManager manager, CancellationToken cancellationToken)
    {
        long? enough = null;
        for (var kept = Stopwatch.GetTimestamp(); ; await WaitAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailed(store, manager);
            if (IsDone)
            {
                enough ??= Stopwatch.GetTimestamp();
                if (Stopwatch.GetElapsedTime(enough.Value) >= Options.LastWait || !await IsDownloadedAsync(manager).ConfigureAwait(false))
                {
                    return;
                }
            }
            if (Stopwatch.GetElapsedTime(kept) >= Options.FlushInterval)
            {
                await KeepAsync(cancellationToken).ConfigureAwait(false);
                kept = Stopwatch.GetTimestamp();
            }
            await store.CloseIdleAsync().ConfigureAwait(false);
        }
    }

    // Whether a peer has yet to get all of it: what was sent to it last may be on its way, and nobody else may have that
    private static async Task<bool> IsDownloadedAsync(TorrentManager manager) =>
        (await manager.GetPeersAsync().ConfigureAwait(false)).Exists(peer => peer.IsConnected && !peer.BitField.AllTrue);

    // Ends a pass: MonoTorrent stops, the files are closed, and what's there of them is kept
    private async Task EndAsync(TorrentStore store)
    {
        BitField? pieces = null;
        if (Transfer.Manager is { } manager)
        {
            _peers = await PeersOfAsync(manager).ConfigureAwait(false);
            _ = Transfer.Uploaded;
            Ending();
            await Engine.StopAsync(manager).ConfigureAwait(false);
            pieces = new BitField(manager.Bitfield);
        }
        Ended(store, pieces, await store.CloseAsync().ConfigureAwait(false));
        await Engine.RemoveAsync(Transfer, Transfer.Manager).ConfigureAwait(false);
        await KeepAsync(CancellationToken.None).ConfigureAwait(false);
    }

    // What nobody needs once it isn't shared anymore; where it can't be deleted now, it is with the transfer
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

    private static async Task<IReadOnlyList<Uri>> PeersOfAsync(TorrentManager manager) => [.. (await manager.GetPeersAsync().ConfigureAwait(false)).Select(peer => peer.Uri).Distinct()];
}
