using System.Diagnostics;
using System.Runtime.ExceptionServices;
using MonoTorrent;
using MonoTorrent.Client;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// A torrent whose files are written anywhere in them, straight where they go: it compares what's there already, has
/// MonoTorrent download the rest, and gives each file its name once all of it is there and right.
/// </summary>
internal sealed class DirectRun(BitTorrentEngine engine, TorrentTransfer transfer, ITransferFiles files, IReadOnlyList<Uri> peers) : TorrentRun(engine, transfer, files, peers)
{
    private const int FilesFinishedAtOnce = 4;
    private const int MostDoubts = 3;

    private readonly Lock _lock = new();
    // The files that were there already and are taken for the torrent's, by their places
    private readonly HashSet<int> _found = [];
    // The pieces that weren't right where they were written, in this pass, and how often in all
    private readonly HashSet<int> _wrong = [];
    private readonly Dictionary<int, int> _attempts = [];
    // Whether all pieces that may be there were compared in this pass
    private bool _prepared;
    private int _doubts;

    /// <inheritdoc />
    protected override async Task DownloadAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        await PrepareAsync(store, cancellationToken).ConfigureAwait(false);
        await WatchAsync(store, await StartAsync(store, Came).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override bool CanGoOn(Exception failure)
    {
        if (!Progress.Complete && failure is FoundFileDiffersException differs)
        {
            Progress.SetFound(differs.Place, torrents: false);
            return true;
        }
        return base.CanGoOn(failure);
    }

    /// <inheritdoc />
    protected override void Ended(TorrentStore store, BitField? pieces, bool flushed)
    {
        if (Progress.Complete)
        {
            return;
        }
        pieces ??= Progress.All;
        foreach (var piece in store.Lost.Concat(_wrong))
        {
            pieces[piece] = false;
        }
        foreach (var piece in _wrong)
        {
            _attempts[piece] = _attempts.GetValueOrDefault(piece) + 1;
        }
        _wrong.Clear();
        Progress.Take(pieces!, flushed && _prepared);
    }

    /// <inheritdoc />
    protected override void ThrowIfHopeless(TorrentStore store)
    {
        if (_attempts.FirstOrDefault(piece => piece.Value >= MostAttempts) is { Value: > 0 } wrong)
        {
            var files = string.Join(", ", PlacesOf(wrong.Key).Select(place => $"'{(place == TorrentLayout.Parts ? Layout.PartsPath : Layout.Paths[place])}'"));
            throw new TransferException($"What was written to {files} isn't what's there, also after {MostAttempts} times", TransferErrorKind.Integrity, isTransient: false, side: TransferSide.Target);
        }
        // A server that never says that it has what was written is asked again later
        if (store.Doubt is { } doubt && ++_doubts > MostDoubts)
        {
            ExceptionDispatchInfo.Throw(doubt);
        }
    }

    // Only a piece that may be a file's last is waited for
    private void Came(TorrentManager manager, int piece)
    {
        if (PlacesOf(piece).Any(place => place >= 0 && manager.Files[place].BitField.AllTrue))
        {
            Changed();
        }
    }

    // What's there of an unfinished torrent: what was written before and is still there, and what else is there already
    private async Task PrepareAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        _prepared = false;
        Transfer.Enter(TransferStatus.Preparing);
        await store.InsistAsync(Files.ForgetMissingAsync, cancellationToken).ConfigureAwait(false);
        await TakeFilesAsync(store, cancellationToken).ConfigureAwait(false);
        await FindFilesAsync(store, cancellationToken).ConfigureAwait(false);
        for (var piece = 0; piece < Torrent.PieceCount; piece++)
        {
            var places = PlacesOf(piece).ToList();
            if (Progress.Has(piece) && places.Exists(place => store.FileAt(place) == null))
            {
                Progress.Set(piece, there: false);
            }
            // Naqel ended after a file got its name and before that it has its pieces was kept
            else if (Layout.Needed[piece] && !Progress.Has(piece) && places.TrueForAll(place => store.FileAt(place) is { Whole: true }))
            {
                Progress.Set(piece, there: true, sure: false);
            }
        }
        await CompareAsync(store, cancellationToken).ConfigureAwait(false);
        await TakeFoundAsync(store, cancellationToken).ConfigureAwait(false);
        _prepared = true;
    }

    // Files that were there before the transfer and may be the torrent's, as they have the same names and lengths
    private async Task FindFilesAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        _found.Clear();
        var places = Layout.Wanted.Where(place => store.FileAt(place) == null && Progress.IsTorrents(place) != false).ToDictionary(place => Layout.Paths[place], StringComparer.Ordinal);
        if (places.Count == 0)
        {
            return;
        }
        foreach (var file in await store.InsistAsync(token => Files.FindAsync(places.Keys, token), cancellationToken).ConfigureAwait(false))
        {
            var place = places[file.Path];
            if (file.Length != Layout.LengthOf(place))
            {
                continue;
            }
            store.TakeFound(place, file);
            _found.Add(place);
            if (Progress.IsTorrents(place) == null)
            {
                foreach (var piece in Layout.PiecesOf(place))
                {
                    Progress.Set(piece, there: true, sure: false);
                }
            }
        }
    }

    // Compares the pieces that may be there with the torrent's hashes, as the storage has them
    private async Task CompareAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        var unsure = Enumerable.Range(0, Torrent.PieceCount).Where(piece => Progress.Unsure[piece]).ToList();
        if (unsure.Count == 0)
        {
            return;
        }
        Transfer.SetChecked(Layout.Total - unsure.Sum(BytesOf));
        Transfer.Enter(TransferStatus.Checking);
        await Parallel.ForEachAsync(unsure, Together(cancellationToken), async (piece, token) =>
        {
            var right = await Checker.IsRightAsync(piece, store.ReadStoredAsync, token).ConfigureAwait(false) == true;
            lock (_lock)
            {
                Progress.Set(piece, right, sure: false);
            }
            Transfer.AddChecked(BytesOf(piece));
        }).ConfigureAwait(false);
        store.DoubtUnfinished();
        foreach (var piece in unsure.Where(piece => !Progress.Has(piece)))
        {
            // It's not the transfer's to change a file it saved, so the user has to delete it, and until then this finds it again
            var places = PlacesOf(piece).ToList();
            if (places.TrueForAll(place => store.FileAt(place) is { Whole: true }))
            {
                throw new TransferException($"The file '{Layout.Paths[places[0]]}' was changed after it was saved", TransferErrorKind.Integrity, isTransient: false, side: TransferSide.Target);
            }
        }
    }

    // Whether the files that were there are the torrent's, now they're compared: one is where all pieces it alone has are
    // right, and otherwise what's right of it is copied into one of the transfer's own, as it isn't the transfer's to change
    private async Task TakeFoundAsync(TorrentStore store, CancellationToken cancellationToken)
    {
        foreach (var place in _found.Where(place => Progress.IsTorrents(place) == null).ToList())
        {
            var alone = Layout.PiecesOf(place).Where(piece => PlacesOf(piece).All(other => other == place)).ToList();
            if (alone.TrueForAll(Progress.Has))
            {
                // One without any is compared as its pieces come
                if (alone.Count > 0)
                {
                    Progress.SetFound(place, torrents: true);
                }
                continue;
            }
            var file = store.FileAt(place)!.Value.File;
            await store.LeaveFoundAsync(place, cancellationToken).ConfigureAwait(false);
            _found.Remove(place);
            Progress.SetFound(place, torrents: false);
            var from = await store.InsistAsync(token => Files.OpenAsync(file, write: false, token), cancellationToken).ConfigureAwait(false);
            await using (from.ConfigureAwait(false))
            {
                foreach (var piece in Layout.PiecesOf(place).Where(Progress.Has))
                {
                    await CopyAsync(store, from, place, piece, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task CopyAsync(TorrentStore store, IStorageFile from, int place, int piece, CancellationToken cancellationToken)
    {
        var (_, start, length) = Layout.SegmentsOf(piece).First(segment => segment.Place == place);
        var buffer = new byte[Math.Min(length, Options.Store.LargestWrite)];
        for (var done = 0; done < length;)
        {
            var content = buffer.AsMemory(0, Math.Min(buffer.Length, length - done));
            var position = start + done;
            if (await store.InsistAsync(token => from.ReadAsync(position, content, token), cancellationToken).ConfigureAwait(false) != content.Length)
            {
                Progress.Set(piece, there: false);
                return;
            }
            await store.WriteAsync(place, position, content).ConfigureAwait(false);
            done += content.Length;
        }
    }

    // Finishes the files as their pieces come, until all are saved or what's there has to be looked at again
    private async Task WatchAsync(TorrentStore store, TorrentManager manager, CancellationToken cancellationToken)
    {
        var left = Layout.Wanted.Where(place => store.FileAt(place) is not { Whole: true }).ToHashSet();
        Transfer.SetChecked(Layout.Wanted.Where(place => !left.Contains(place)).Sum(Layout.LengthOf));
        var finishing = new Dictionary<int, Task<bool>>();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            for (long kept = Stopwatch.GetTimestamp(), flushed = kept; ; await WaitAsync(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                ThrowIfFailed(store, manager);
                foreach (var (place, finished) in finishing.Where(file => file.Value.IsCompleted).ToList())
                {
                    finishing.Remove(place);
                    if (!await finished.ConfigureAwait(false))
                    {
                        return;
                    }
                    left.Remove(place);
                    Transfer.AddSaved(place, store.FileAt(place)!.Value.File);
                }
                if (left.Count == 0)
                {
                    await CompleteAsync(store, manager, cancellationToken).ConfigureAwait(false);
                    return;
                }
                foreach (var place in left.Where(place => !finishing.ContainsKey(place) && manager.Files[place].BitField.AllTrue).Take(FilesFinishedAtOnce - finishing.Count).ToList())
                {
                    finishing[place] = Task.Run(() => FinishAsync(store, place, stopping.Token), CancellationToken.None);
                }
                Transfer.Enter(manager.State switch
                {
                    TorrentState.Downloading => TransferStatus.Transferring,
                    // All of it is there, and is compared, file by file
                    TorrentState.Seeding => Files.ReadsBack ? TransferStatus.Checking : TransferStatus.Transferring,
                    _ => TransferStatus.Preparing
                });
                if (store.IsDirty && Stopwatch.GetElapsedTime(flushed) >= Options.FlushInterval)
                {
                    // What was there before is on the disk after
                    var pieces = new BitField(manager.Bitfield);
                    if (!await store.FlushAsync(place: null, cancellationToken).ConfigureAwait(false))
                    {
                        return;
                    }
                    Progress.Take(pieces!, flushed: true);
                    _doubts = 0;
                    flushed = Stopwatch.GetTimestamp();
                }
                if (Stopwatch.GetElapsedTime(kept) >= Options.KeepInterval)
                {
                    Progress.Take(new BitField(manager.Bitfield)!, flushed: false);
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

    // All files are saved, and only shared from now on
    private async Task CompleteAsync(TorrentStore store, TorrentManager manager, CancellationToken cancellationToken)
    {
        // What's shared of files that weren't chosen
        if (!await store.FlushAsync(place: null, cancellationToken).ConfigureAwait(false))
        {
            return;
        }
        Progress.Take(new BitField(manager.Bitfield)!, flushed: true);
        Progress.Complete = true;
        await KeepAsync(cancellationToken).ConfigureAwait(false);
        Transfer.Report();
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
            if (Files.ReadsBack && Layout.LengthOf(place) > 0 && !_found.Contains(place))
            {
                if (!await IsRightAsync(store, place, cancellationToken).ConfigureAwait(false))
                {
                    return false;
                }
            }
            else
            {
                Transfer.AddChecked(Layout.LengthOf(place));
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
        var back = await store.InsistAsync(token => Files.OpenReadBackAsync(file, token), cancellationToken).ConfigureAwait(false);
        var right = true;
        await using (back.ConfigureAwait(false))
        {
            await Parallel.ForEachAsync(Layout.PiecesOf(place), Together(cancellationToken), async (piece, token) =>
            {
                // One the torrent has no hash of can't be compared
                if (await Checker.IsRightAsync(piece, ReadAsync, token).ConfigureAwait(false) == false)
                {
                    lock (_lock)
                    {
                        _wrong.Add(piece);
                        right = false;
                    }
                }
                Transfer.AddChecked(Layout.SegmentsOf(piece).Where(segment => segment.Place == place).Sum(segment => segment.Length));
            }).ConfigureAwait(false);
        }
        return right;

        async Task<bool> ReadAsync(int other, long offset, Memory<byte> buffer, CancellationToken token) =>
            other == place
                ? await store.InsistAsync(again => back.ReadAsync(offset, buffer, again), token).ConfigureAwait(false) == buffer.Length
                : await store.ReadStoredAsync(other, offset, buffer, token).ConfigureAwait(false);
    }
}
