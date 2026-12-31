using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using MonoTorrent;
using MonoTorrent.Client;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// A torrent whose files are written from their start to their end, where the transfer goes to a storage that takes them only so,
/// such as a WebDAV server, or to a link: its pieces are asked for in their order, wait in a buffer of a fixed size
/// (<see cref="PieceBuffer"/>), and go on from there, file by file. What's saved is shared from where it is, as far as that
/// can be read from anywhere in a file.
/// </summary>
/// <remarks>
/// <para>
/// Where the user wants the work folder used whenever there's room (<see cref="ITransferFiles.PrefersWorkFolder"/>), and there is,
/// the buffer has all of the torrent: its pieces come in any order, each file goes on once all of it is there, and what's
/// there is shared at once, and on from there where it can't be from where it's saved. Which of the two it is stays so, also
/// after a restart, as the buffer's file says.
/// </para>
/// <para>
/// A file that's saved is right, as each piece is compared before it goes on, and the storage reads back what it got. One
/// whose saving broke off starts over: out of the buffer, where that has room for all of it, and otherwise it's downloaded
/// again, for which a new pass goes back to its first piece.
/// </para>
/// </remarks>
internal sealed class InOrderRun : TorrentRun, ITorrentContent, IInOrderProgress
{
    private const int FilesSentAtOnce = 4;
    // As a torrent can have thousands in the buffer, and those after them come later
    private const int FilesLookedAt = 64;
    // For many pieces that come one after another at once
    private static readonly TimeSpan Gathering = TimeSpan.FromMilliseconds(20);

    private readonly PieceBuffer _buffer;
    // The pieces that only have files that are downloaded, as nothing else is saved of the others
    private readonly bool[] _alone;
    // Whether the buffer has all pieces that came, until they aren't needed anymore
    private volatile bool _hasAll;
    private readonly Lock _lock = new();
    // The files that aren't saved yet, by their places, and of those that were there already and may be the torrent's the
    // pieces they have to be compared with once those are there
    private readonly SortedSet<int> _left = [];
    private readonly Dictionary<int, SortedSet<int>> _unsure = [];
    // The pieces that can be read from where they're saved
    private readonly BitField _shared;
    private readonly ConcurrentDictionary<int, TransferProgress?> _sending = new();
    private readonly Dictionary<int, int> _attempts = [];
    private readonly Dictionary<int, int> _spoiled = [];
    private CancellationTokenSource _ending = new();
    private TorrentStore? _store;
    private InOrderPicker? _picker;
    // What the buffer has on the work folder's disk, until all is saved
    private IDisposable? _room;
    // Whether what's saved can be read from anywhere in it, once that's known
    private bool? _reads;
    private bool _looked;

    private InOrderRun(BitTorrentEngine engine, TorrentTransfer transfer, ITransferFiles files, IReadOnlyList<Uri> peers, bool hasAll) : base(engine, transfer, files, peers)
    {
        _hasAll = hasAll;
        _buffer = hasAll ? new PieceBuffer(Layout, Checker, WholePath(files), PieceBuffer.SizeOf(Layout)) : new PieceBuffer(Layout, Checker, WindowPath(files), engine.Options.BufferSize);
        _shared = new BitField(Torrent.PieceCount);
        _alone = [.. Enumerable.Range(0, Torrent.PieceCount).Select(piece => !PlacesOf(piece).Contains(TorrentLayout.Parts))];
        transfer.InOrder = this;
    }

    /// <summary>A run of a transfer whose torrent is known, with all of it in the work folder where that's to be, and there's room.</summary>
    /// <param name="engine">The engine</param>
    /// <param name="transfer">The transfer</param>
    /// <param name="files">The transfer's files</param>
    /// <param name="peers">The peers the torrent is known from</param>
    /// <param name="cancellationToken">Stops asking for room</param>
    public static async Task<InOrderRun> OpenAsync(BitTorrentEngine engine, TorrentTransfer transfer, ITransferFiles files, IReadOnlyList<Uri> peers, CancellationToken cancellationToken)
    {
        if (File.Exists(WholePath(files)) || files.PrefersWorkFolder && !transfer.Progress!.Complete && !File.Exists(WindowPath(files)))
        {
            var run = new InOrderRun(engine, transfer, files, peers, hasAll: true);
            try
            {
                run._room = await files.ReserveAsync(run._buffer.Size, cancellationToken).ConfigureAwait(false);
                if (run._buffer.TryAllocate())
                {
                    return run;
                }
            }
            catch (TransferException ex) when (ex.Kind == TransferErrorKind.InsufficientStorage)
            {
                // Then it goes through a small part of it
            }
            catch
            {
                run.Dispose();
                throw;
            }
            run.Dispose();
        }
        return new InOrderRun(engine, transfer, files, peers, hasAll: false);
    }

    /// <inheritdoc />
    public double Downloaded => (double)(_hasAll ? Enumerable.Range(0, Torrent.PieceCount).Count(Has) : _buffer.CountCome()) / Torrent.PieceCount;

    /// <inheritdoc />
    public bool HasAll => _hasAll;

    /// <inheritdoc />
    public bool Has(int piece) => IsShared(piece) || _buffer.Has(piece);

    /// <inheritdoc />
    public long? SendingRate => _buffer.IsMissing ? null : _sending.Values.Sum(sending => sending is { State: not TransferState.Verifying } ? (long)sending.CurrentRate : 0);

    /// <inheritdoc />
    protected override bool CanShare => _reads != false || _hasAll;

    /// <inheritdoc />
    public long TransferredOf(int place) => _sending.GetValueOrDefault(place)?.Transferred ?? 0;

    /// <inheritdoc />
    /// <remarks>Whatever becomes of it, the buffer says (<see cref="PieceBuffer.Failure"/>).</remarks>
    Task ITorrentContent.WriteAsync(int place, long offset, ReadOnlyMemory<byte> content)
    {
        var (piece, within) = Layout.PieceAt(place, offset);
        return _buffer.WriteAsync(piece, within, content);
    }

    /// <inheritdoc />
    /// <remarks>
    /// A piece that's on its way to the storage is waited for: a peer may ask for it before MonoTorrent is told that it isn't
    /// to be shared yet, and an answer without it would be a wrong one.
    /// </remarks>
    async Task ITorrentContent.ReadAsync(int place, long offset, Memory<byte> buffer)
    {
        var (piece, within) = Layout.PieceAt(place, offset);
        for (var changed = _buffer.Changed; !IsShared(piece); changed = _buffer.Changed)
        {
            if (await _buffer.TryReadAsync(piece, within, buffer, _ending.Token).ConfigureAwait(false))
            {
                return;
            }
            await changed.WaitAsync(_ending.Token).ConfigureAwait(false);
        }
        await _store!.ReadAsync(place, offset, buffer).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task DownloadAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        await PrepareAsync(store, cancellationToken).ConfigureAwait(false);
        var manager = await StartAsync(cancellationToken).ConfigureAwait(false);
        await WatchAsync(store, manager, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task<TorrentManager?> StartSharingAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        var saved = Layout.Wanted.Where(place => Layout.LengthOf(place) > 0).Select(store.FileAt).FirstOrDefault(file => file != null);
        if (saved is { } file && !await ReadsAsync(store, file.File, cancellationToken).ConfigureAwait(false))
        {
            if (_hasAll)
            {
                await FindPiecesAsync(cancellationToken).ConfigureAwait(false);
                _hasAll = Enumerable.Range(0, Torrent.PieceCount).Any(_buffer.Has);
            }
            if (!_hasAll)
            {
                return null;
            }
        }
        else
        {
            Free();
        }
        Begin(store);
        return await StartAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override void Ending()
    {
        // Or a peer that waits for a piece would hold up MonoTorrent as it stops
        _ending.Cancel();
        _picker = null;
    }

    /// <inheritdoc />
    protected override void Ended(TorrentStore store, BitField? pieces, bool flushed)
    {
        if (!Progress.Complete)
        {
            TakeShared();
        }
    }

    /// <inheritdoc />
    protected override bool CanGoOn(Exception failure)
    {
        // It said it could be read from anywhere, and can't: then it's only saved
        if (failure is TransferException { Kind: TransferErrorKind.Unsupported } && _reads == true && !Progress.Complete)
        {
            _reads = false;
            return true;
        }
        return base.CanGoOn(failure);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Transfer.InOrder = null;
            _buffer.Dispose();
            _room?.Dispose();
            _ending.Dispose();
        }
        base.Dispose(disposing);
    }

    private Task<TorrentManager> StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TakeShared();
        var offered = Enumerable.Range(0, Torrent.PieceCount).Where(IsOffered).ToList();
        var has = new BitField(Torrent.PieceCount);
        offered.ForEach(piece => has[piece] = true);
        var offersAll = _hasAll && Array.TrueForAll(_alone, alone => alone);
        return StartAsync(this, (_, piece) =>
        {
            _buffer.Add(piece);
            if (!IsOffered(piece))
            {
                _picker?.Came(piece);
            }
            else if (!offersAll)
            {
                // Said once more, as taking back another may have kept MonoTorrent from saying it
                _picker?.Share([piece]);
            }
            Changed();
        }, has!, manager => _picker = new InOrderPicker(manager, _buffer, offered, inAnyOrder: _hasAll));
    }

    // What's saved of an unfinished torrent and what isn't, and what's in the buffer of that
    private async Task PrepareAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        Transfer.Enter(TransferStatus.Preparing);
        _room ??= await Files.ReserveAsync(_buffer.Size, cancellationToken).ConfigureAwait(false);
        await store.InsistAsync(Files.ForgetMissingAsync, cancellationToken).ConfigureAwait(false);
        await TakeFilesAsync(store, cancellationToken).ConfigureAwait(false);
        await FindFilesAsync(store, cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            _left.Clear();
            _left.UnionWith(Layout.Wanted.Where(place => store.FileAt(place) is not { Whole: true }));
        }
        if (Layout.Wanted.Where(place => Layout.LengthOf(place) > 0).Select(store.FileAt).FirstOrDefault(file => file is { Whole: true }) is { } saved)
        {
            await ReadsAsync(store, saved.File, cancellationToken).ConfigureAwait(false);
        }
        Begin(store);
        for (var piece = 0; piece < Torrent.PieceCount; piece++)
        {
            _buffer.Want(piece, IsWanted(piece));
        }
        if (FirstWanted() is { } first)
        {
            _buffer.GoBack(first);
            if (!_hasAll)
            {
                _buffer.MoveOn(first);
                if (!_looked)
                {
                    await _buffer.FindAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        if (_hasAll && !_looked)
        {
            await FindPiecesAsync(cancellationToken).ConfigureAwait(false);
        }
        _looked = true;
    }

    // Which of the pieces that were kept as there are in the buffer that has them all, as they were when they came
    private async Task FindPiecesAsync(CancellationToken cancellationToken)
    {
        var there = Enumerable.Range(0, Torrent.PieceCount).Where(piece => Progress.Unsure[piece]).ToList();
        if (there.Count == 0)
        {
            return;
        }
        Transfer.SetChecked(Layout.Total - there.Sum(BytesOf));
        Transfer.Enter(TransferStatus.Checking);
        await Parallel.ForEachAsync(there, Together(cancellationToken), async (piece, token) =>
        {
            await _buffer.FindAsync(piece, token).ConfigureAwait(false);
            Transfer.AddChecked(BytesOf(piece));
        }).ConfigureAwait(false);
    }

    // Has what's shared come from the files of a pass
    private void Begin(TorrentStore store)
    {
        _ending.Dispose();
        _ending = new CancellationTokenSource();
        _store = store;
        lock (_lock)
        {
            for (var piece = 0; piece < Torrent.PieceCount; piece++)
            {
                _shared[piece] = Progress.Complete ? Progress.Sure[piece] : _reads != false && Layout.Needed[piece] && PlacesOf(piece).All(place => store.FileAt(place) is { Whole: true });
            }
        }
    }

    // Files that were there before the transfer and may be the torrent's, as they have the same names and lengths: those whose
    // pieces can all be compared where they are, and are right, are the transfer's, and of the others that aren't wrong those
    // pieces have to come that couldn't
    private async Task FindFilesAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _unsure.Clear();
        }
        var places = Layout.Wanted.Where(place => store.FileAt(place) == null && Progress.IsTorrents(place) != false).ToDictionary(place => Layout.Paths[place], StringComparer.Ordinal);
        if (places.Count == 0)
        {
            return;
        }
        var found = (await store.InsistAsync(token => Files.FindAsync(places.Keys, token), cancellationToken).ConfigureAwait(false))
            .Select(file => (Place: places[file.Path], File: file)).Where(file => file.File.Length == Layout.LengthOf(file.Place)).ToList();
        if (found.Find(file => file.File.Length > 0) is { File: { } any } && !await ReadsAsync(store, any, cancellationToken).ConfigureAwait(false))
        {
            return;
        }
        foreach (var (place, file) in found)
        {
            store.TakeFound(place, file);
        }
        var right = await CompareAsync(store, [.. found.Select(file => file.Place)], cancellationToken).ConfigureAwait(false);
        foreach (var (place, _) in found)
        {
            var pieces = Layout.PiecesOf(place).ToList();
            var alone = pieces.Where(piece => IsAlone(piece, place)).ToList();
            if (alone.Exists(piece => right.TryGetValue(piece, out var isRight) && !isRight))
            {
                await store.LeaveFoundAsync(place, cancellationToken).ConfigureAwait(false);
                Progress.SetFound(place, torrents: false);
                continue;
            }
            // Then they needn't be compared again after a restart
            if (alone.Count > 0 && alone.TrueForAll(piece => right.GetValueOrDefault(piece)))
            {
                Progress.SetFound(place, torrents: true);
            }
            var unsure = new SortedSet<int>(pieces.Where(piece => !right.GetValueOrDefault(piece)));
            if (unsure.Count == 0)
            {
                await store.CompleteAsync(place, cancellationToken).ConfigureAwait(false);
                Transfer.AddSaved(place, store.FileAt(place)!.Value.File);
                continue;
            }
            lock (_lock)
            {
                _unsure[place] = unsure;
            }
        }
    }

    // Whether those pieces of files that were there are right of which all is there
    private async Task<IReadOnlyDictionary<int, bool>> CompareAsync(TorrentStore store, IReadOnlyCollection<int> found, CancellationToken cancellationToken)
    {
        var right = new ConcurrentDictionary<int, bool>(found.Where(place => Progress.IsTorrents(place) == true)
            .SelectMany(place => Layout.PiecesOf(place).Where(piece => IsAlone(piece, place))).Select(piece => KeyValuePair.Create(piece, true)));
        var pieces = found.SelectMany(Layout.PiecesOf).Distinct().Where(piece => !right.ContainsKey(piece) && PlacesOf(piece).All(place => store.FileAt(place) != null)).ToList();
        if (pieces.Count > 0)
        {
            Transfer.SetChecked(Layout.Total - pieces.Sum(BytesOf));
            Transfer.Enter(TransferStatus.Checking);
            await Parallel.ForEachAsync(pieces, Together(cancellationToken), async (piece, token) =>
            {
                // One the torrent has no hash of is compared once it came
                if (await Checker.IsRightAsync(piece, store.ReadStoredAsync, token).ConfigureAwait(false) is { } isRight)
                {
                    right[piece] = isRight;
                }
                Transfer.AddChecked(BytesOf(piece));
            }).ConfigureAwait(false);
        }
        return right;
    }

    // Whether a piece has nothing of any other file
    private bool IsAlone(int piece, int place) => PlacesOf(piece).All(other => other == place);

    // Has the files saved as their pieces come, until all are or one has to be downloaded again
    private async Task WatchAsync(TorrentStore store, TorrentManager manager, CancellationToken cancellationToken)
    {
        var saving = new Dictionary<int, Task<SavedFile?>>();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            for (var kept = Stopwatch.GetTimestamp(); ; await WaitAsync(cancellationToken).ConfigureAwait(false), await Task.Delay(Gathering, cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_buffer.Failure is { } failure)
                {
                    ExceptionDispatchInfo.Throw(failure);
                }
                ThrowIfFailed(store, manager);
                foreach (var (place, saved) in saving.Where(file => file.Value.IsCompleted).ToList())
                {
                    saving.Remove(place);
                    if (await saved.ConfigureAwait(false) is not { } file)
                    {
                        return;
                    }
                    await SavedAsync(store, place, file, cancellationToken).ConfigureAwait(false);
                }
                if (_left.Count == 0)
                {
                    await CompleteAsync(cancellationToken).ConfigureAwait(false);
                    return;
                }
                if (!_hasAll)
                {
                    _buffer.MoveOn(FirstWanted());
                }
                foreach (var place in Ready(saving).Take(FilesSentAtOnce - saving.Count).ToList())
                {
                    saving[place] = Task.Run(() => SaveAsync(store, place, stopping.Token), CancellationToken.None);
                }
                Enter(manager, saving.Count);
                if (Stopwatch.GetElapsedTime(kept) >= Options.KeepInterval)
                {
                    TakeShared();
                    await KeepAsync(cancellationToken).ConfigureAwait(false);
                    kept = Stopwatch.GetTimestamp();
                }
                await store.CloseIdleAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await stopping.CancelAsync().ConfigureAwait(false);
            await ((Task)Task.WhenAll(saving.Values)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            foreach (var (place, saved) in saving.Where(file => file.Value.IsCompletedSuccessfully && file.Value.Result != null))
            {
                Transfer.AddSaved(place, saved.Result!);
            }
        }
    }

    // The files that can be saved now: the first that isn't once there's enough of it to start with, where its pieces come in
    // their order, and others once all is there that they need, or they'd take the first one's turn
    private IEnumerable<int> Ready(Dictionary<int, Task<SavedFile?>> saving)
    {
        var isFirst = true;
        foreach (var place in _left.Take(FilesLookedAt))
        {
            var needed = NeededOf(place);
            if (needed.Count > 0 && !isFirst && !_buffer.HasRoomFor(needed[0]))
            {
                yield break;
            }
            if (!saving.ContainsKey(place))
            {
                var missing = _unsure.ContainsKey(place) || !isFirst || _hasAll
                    ? _buffer.FirstMissing(isFirst && !_hasAll ? needed.Take(1) : needed)
                    : _buffer.ReadyFrom(place, 0, BufferedFile.ReserveOf(Options, _buffer, Layout)).Missing;
                if (missing == null)
                {
                    yield return place;
                }
                else if (isFirst)
                {
                    _buffer.Await(missing.Value);
                }
            }
            isFirst &= needed.Count == 0;
        }
    }

    private void Enter(TorrentManager manager, int saving)
    {
        var sent = _sending.Values.ToList();
        if (sent.Count == _left.Count && sent.TrueForAll(file => file?.State == TransferState.Verifying))
        {
            Transfer.SetChecked(Layout.Wanted.Where(place => !_left.Contains(place)).Sum(Layout.LengthOf) + sent.Sum(file => file!.Verified));
            Transfer.Enter(TransferStatus.Checking);
        }
        else if (_hasAll && !_buffer.IsMissing)
        {
            Transfer.Enter(TransferStatus.Saving);
        }
        else
        {
            Transfer.Enter(saving > 0 || manager.State is TorrentState.Downloading or TorrentState.Seeding ? TransferStatus.Transferring : TransferStatus.Preparing);
        }
    }

    // Saves a file, or takes the one that's there; null where another pass has to go on with it
    private async Task<SavedFile?> SaveAsync(TorrentStore store, int place, CancellationToken cancellationToken)
    {
        try
        {
            return _unsure.TryGetValue(place, out var unsure)
                ? await TakeFoundAsync(store, place, unsure, cancellationToken).ConfigureAwait(false)
                : await SendAsync(store, place, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sending.TryRemove(place, out _);
            Changed();
        }
    }

    private async Task<SavedFile?> SendAsync(TorrentStore store, int place, CancellationToken cancellationToken)
    {
        while (true)
        {
            var content = new BufferedFile(_buffer, Layout, place, Options);
            _sending[place] = null;
            try
            {
                return await Files.SaveAsync(content, Layout.Paths[place], TorrentStore.TagOf(place), new Sending(this, place), cancellationToken).ConfigureAwait(false);
            }
            catch (TransferException) when (content.Spoiled is { } piece)
            {
                _buffer.Remove(piece);
                lock (_lock)
                {
                    if ((_spoiled[piece] = _spoiled.GetValueOrDefault(piece) + 1) >= MostAttempts)
                    {
                        throw new TransferException($"What was written to the torrent's buffer in Naqel's work folder isn't what's there, also after {MostAttempts} times", TransferErrorKind.Integrity, isTransient: false, side: TransferSide.Engine);
                    }
                }
                if (_hasAll)
                {
                    // MonoTorrent was told that it has the piece, and asks for it again only once it isn't
                    return null;
                }
            }
            catch (TransferException ex) when (ex.IsTransient || ex.Kind == TransferErrorKind.Integrity)
            {
                lock (_lock)
                {
                    if ((_attempts[place] = _attempts.GetValueOrDefault(place) + 1) >= MostAttempts)
                    {
                        // The server may be back later, but then all of it would be downloaded again, and again
                        throw _buffer.Keeps(place)
                            ? ex
                            : new TransferException($"The file '{Layout.Paths[place]}' couldn't be saved in one go, also after {MostAttempts} times, and it's too large for the torrent's buffer, so it would have to be downloaded again: {ex.Message}", ex.Kind, isTransient: false, side: TransferSide.Target, innerException: ex);
                    }
                }
                _sending[place] = null;
                await Task.Delay(Options.SendAgainAfter, cancellationToken).ConfigureAwait(false);
                // Not before the server answers again
                await store.InsistAsync(token => Files.FindAsync([Layout.Paths[place]], token), cancellationToken).ConfigureAwait(false);
            }
            if (Layout.PiecesOf(place).Any(_buffer.WentOn))
            {
                return null;
            }
        }
    }

    // Compares a file that was there already with those pieces of it that couldn't be compared there, as they come
    private async Task<SavedFile?> TakeFoundAsync(TorrentStore store, int place, SortedSet<int> unsure, CancellationToken cancellationToken)
    {
        var here = new byte[Options.Store.LargestRead];
        var there = new byte[here.Length];
        while (First() is { } piece)
        {
            await BufferedFile.WaitForAsync(_buffer, piece, cancellationToken).ConfigureAwait(false);
            var (_, start, length) = Layout.SegmentsOf(piece).First(segment => segment.Place == place);
            for (int done = 0, count; done < length; done += count)
            {
                count = Math.Min(here.Length, length - done);
                var position = start + done;
                if (!await _buffer.TryReadAsync(piece, Layout.PieceAt(place, position).Offset, here.AsMemory(0, count), cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }
                if (!await store.ReadStoredAsync(place, position, there.AsMemory(0, count), cancellationToken).ConfigureAwait(false) || !here.AsSpan(0, count).SequenceEqual(there.AsSpan(0, count)))
                {
                    await store.LeaveFoundAsync(place, cancellationToken).ConfigureAwait(false);
                    Progress.SetFound(place, torrents: false);
                    return null;
                }
            }
            lock (_lock)
            {
                unsure.Remove(piece);
            }
            _buffer.Want(piece, IsWanted(piece));
            Changed();
        }
        return await store.CompleteAsync(place, cancellationToken).ConfigureAwait(false) ? store.FileAt(place)!.Value.File : null;

        int? First()
        {
            lock (_lock)
            {
                return unsure.Count > 0 ? unsure.Min : null;
            }
        }
    }

    // A file is saved: nobody has to wait for it anymore, and it can be shared, where it can be read
    private async Task SavedAsync(TorrentStore store, int place, SavedFile saved, CancellationToken cancellationToken)
    {
        if (store.FileAt(place) is not { Whole: true })
        {
            store.Take(place, saved, whole: true);
        }
        Transfer.AddSaved(place, saved);
        lock (_lock)
        {
            _left.Remove(place);
            _unsure.Remove(place);
        }
        var pieces = Layout.PiecesOf(place).ToList();
        if (pieces.Count == 0)
        {
            return;
        }
        foreach (var piece in pieces)
        {
            _buffer.Want(piece, IsWanted(piece));
        }
        if (!await ReadsAsync(store, saved, cancellationToken).ConfigureAwait(false))
        {
            return;
        }
        var shared = pieces.Where(piece => PlacesOf(piece).All(other => store.FileAt(other) is { Whole: true })).ToList();
        var unsaid = shared.Where(piece => !IsOffered(piece)).ToList();
        lock (_lock)
        {
            shared.ForEach(piece => _shared[piece] = true);
        }
        _picker?.Share(unsaid);
        _buffer.Signal();
    }

    // All files are saved, and only shared from now on
    private async Task CompleteAsync(CancellationToken cancellationToken)
    {
        // What can't be read from where it's saved is shared from here
        _hasAll &= _reads == false;
        TakeShared();
        Progress.Complete = true;
        await KeepAsync(cancellationToken).ConfigureAwait(false);
        if (!_hasAll)
        {
            Free();
        }
        Transfer.Report();
    }

    // Nothing of the torrent is needed here anymore
    private void Free()
    {
        _hasAll = false;
        _buffer.MoveOn(null);
        _buffer.Delete();
        _room?.Dispose();
        _room = null;
    }

    // Whether files can be read from anywhere where they're saved, which each says for all
    private async Task<bool> ReadsAsync(TorrentStore store, SavedFile saved, CancellationToken cancellationToken) =>
        _reads ??= saved.StoragePath != null && await store.InsistAsync(async token =>
        {
            try
            {
                await (await Files.OpenAsync(saved, write: false, token).ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);
                return true;
            }
            catch (TransferException ex) when (ex.Kind == TransferErrorKind.Unsupported)
            {
                return false;
            }
        }, cancellationToken).ConfigureAwait(false);

    // What's kept of the pieces are those that can be read from where they're saved: the others are found in the buffer, and
    // where that has them all, kept as unsure, so that not all of a large one has to be compared to find a few
    private void TakeShared()
    {
        if (!Progress.Complete)
        {
            lock (_lock)
            {
                Progress.Take(_shared!, flushed: true);
                foreach (var piece in _hasAll ? Enumerable.Range(0, Torrent.PieceCount).Where(piece => !_shared[piece] && _buffer.Has(piece)) : [])
                {
                    Progress.Set(piece, there: true, sure: false);
                }
            }
        }
    }

    private bool IsShared(int piece)
    {
        lock (_lock)
        {
            return _shared[piece];
        }
    }

    // Whether a piece can be read for others, from where it's saved, or from here for as long as it's shared
    private bool IsOffered(int piece) => IsShared(piece) || _hasAll && _alone[piece] && _buffer.Has(piece);

    // The pieces a file that isn't saved has to have from the buffer
    private IReadOnlyList<int> NeededOf(int place)
    {
        lock (_lock)
        {
            return _unsure.TryGetValue(place, out var unsure) ? [.. unsure] : [.. Layout.PiecesOf(place)];
        }
    }

    private bool IsWanted(int piece)
    {
        lock (_lock)
        {
            return PlacesOf(piece).Any(place => _left.Contains(place) && (!_unsure.TryGetValue(place, out var unsure) || unsure.Contains(piece)));
        }
    }

    // The first piece something is still needed of
    private int? FirstWanted()
    {
        lock (_lock)
        {
            foreach (var place in _left)
            {
                if (_unsure.TryGetValue(place, out var unsure) ? unsure.Count > 0 : Layout.LengthOf(place) > 0)
                {
                    return unsure?.Min ?? Layout.PiecesOf(place).First();
                }
            }
            return null;
        }
    }

    private static string WindowPath(ITransferFiles files) => Path.Combine(files.WorkFolder, "pieces");

    private static string WholePath(ITransferFiles files) => Path.Combine(files.WorkFolder, "torrent");

    private sealed class Sending(InOrderRun run, int place) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value)
        {
            if (run._sending.ContainsKey(place))
            {
                run._sending[place] = value;
            }
        }
    }
}

/// <summary>How far a torrent is whose files are written from their start to their end, which MonoTorrent doesn't know.</summary>
internal interface IInOrderProgress
{
    /// <summary>The share of the torrent's pieces that came.</summary>
    double Downloaded { get; }

    /// <summary>Whether all of the torrent is downloaded into the work folder, and each file saved from there once it's whole.</summary>
    bool HasAll { get; }

    /// <summary>Whether a piece is there, saved or in the buffer.</summary>
    bool Has(int piece);

    /// <summary>How fast files are saved, in bytes per second, once no more is downloaded; <c>null</c> until then.</summary>
    long? SendingRate { get; }

    /// <summary>How much of a file is saved so far, by its place, while it isn't yet.</summary>
    long TransferredOf(int place);
}
