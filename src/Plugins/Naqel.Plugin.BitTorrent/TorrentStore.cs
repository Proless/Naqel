using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// One run of a torrent's files, wherever its job saves them: what MonoTorrent writes goes into unfinished files there
/// (<see cref="IJobFiles.CreateAsync"/>), each made with its first block, and what it reads comes from there.
/// </summary>
/// <remarks>
/// Blocks that wait to be written are written together with their neighbours, and MonoTorrent goes on with one only once the
/// storage has it. A server that's gone for a moment is asked again (<see cref="TorrentStoreOptions.Patience"/>); after that
/// the store failed (<see cref="Failure"/>), and takes blocks without keeping them (<see cref="Lost"/>), as MonoTorrent
/// couldn't stop in order if they failed: whoever runs the torrent stops it then.
/// </remarks>
internal sealed class TorrentStore : IAsyncDisposable
{
    private readonly TorrentLayout _layout;
    private readonly IJobFiles _files;
    private readonly TorrentStoreOptions _options;
    private readonly BlockCache? _cache;
    private readonly Lock _lock = new();
    private readonly LinkedList<PendingWrite> _writes = [];
    private readonly ConcurrentDictionary<int, Entry> _entries = new();
    private readonly HashSet<int> _lost = [];
    private readonly ConcurrentDictionary<(int Place, long Start), Lazy<Task<byte[]>>> _reading = new();
    private readonly TaskCompletionSource _failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _closing = new();
    private Task _writers = Task.CompletedTask;
    private int _writing;
    private long _trouble;
    private bool _closed;
    private volatile TransferException? _doubt;
    private volatile Exception? _failure;

    /// <summary>A store of a job's files.</summary>
    /// <param name="layout">Where the torrent's content goes</param>
    /// <param name="files">The job's files</param>
    /// <param name="options">How it goes about it</param>
    /// <param name="cache">Keeps blocks in memory, for a storage that isn't a folder of this computer</param>
    public TorrentStore(TorrentLayout layout, IJobFiles files, TorrentStoreOptions options, BlockCache? cache)
    {
        _layout = layout;
        _files = files;
        _options = options;
        _cache = cache;
    }

    /// <summary>Why it takes nothing anymore, once it doesn't.</summary>
    public Exception? Failure => _failure;

    /// <summary>Why something that was written may be lost, once it may (<see cref="FlushAsync"/>).</summary>
    public TransferException? Doubt => _doubt;

    /// <summary>Completes once it failed.</summary>
    public Task Failed => _failed.Task;

    /// <summary>The pieces of which something wasn't kept, as it failed or was closed meanwhile.</summary>
    public IReadOnlyCollection<int> Lost
    {
        get
        {
            lock (_lock)
            {
                return [.. _lost];
            }
        }
    }

    /// <summary>Whether something was written since it was last known to be on the storage's disk.</summary>
    public bool IsDirty => _entries.Values.Any(entry => entry.Dirty);

    /// <summary>What's known of a file, by its place: nothing yet, or where it is and whether it's whole.</summary>
    public (SavedFile File, bool Whole)? FileAt(int place) =>
        _entries.TryGetValue(place, out var entry) && entry.File is { } file ? (file, entry.State == EntryState.Whole) : null;

    /// <summary>Goes on with a file from before, unfinished or saved, by its place.</summary>
    public void Take(int place, SavedFile file, bool whole) =>
        _entries[place] = new Entry(place) { File = file, State = whole ? EntryState.Whole : EntryState.Unfinished };

    /// <summary>
    /// Takes a file that was there already, which seems to be the torrent's, for it: what's written to it is only compared,
    /// and it's kept as the job's once it's all right (<see cref="CompleteAsync"/>).
    /// </summary>
    public void TakeFound(int place, SavedFile file) => _entries[place] = new Entry(place) { File = file, State = EntryState.Found };

    /// <summary>Forgets a file that was there already, as it isn't the torrent's.</summary>
    public async Task LeaveFoundAsync(int place, CancellationToken cancellationToken)
    {
        if (_entries.TryGetValue(place, out var entry))
        {
            await AloneAsync(entry, () => CloseAsync(entry), cancellationToken).ConfigureAwait(false);
            _entries.TryRemove(place, out _);
        }
    }

    /// <summary>Has all that's unfinished flushed the next time, such as after a run that couldn't.</summary>
    public void DoubtUnfinished()
    {
        foreach (var entry in _entries.Values.Where(entry => entry.State == EntryState.Unfinished))
        {
            entry.Dirty = true;
        }
    }

    /// <summary>Writes a block of a file; it completes once the storage has it, or never will.</summary>
    public Task WriteAsync(int place, long offset, ReadOnlyMemory<byte> content)
    {
        if (_layout.Locate(place, offset) is not { } at)
        {
            return Task.CompletedTask;
        }
        // It's as it's to be, and only here again as it shares a piece with one that isn't
        if (_entries.TryGetValue(at.Place, out var known) && known.State == EntryState.Whole)
        {
            return Task.CompletedTask;
        }
        var write = new PendingWrite(at.Place, at.Position, content, _layout.PieceAt(place, offset).Piece);
        lock (_lock)
        {
            if (_closed || _failure != null)
            {
                _lost.Add(write.Piece);
                return Task.CompletedTask;
            }
            _writes.AddLast(write);
            if (_writing < _options.WritesAtOnce)
            {
                _writing++;
                _writers = Task.WhenAll(_writers, Task.Run(WriteQueuedAsync));
            }
        }
        return write.Done.Task;
    }

    /// <summary>Reads a file, by its place, until <paramref name="buffer"/> is full.</summary>
    /// <exception cref="TransferException">It couldn't be read, or has less than that</exception>
    public async Task ReadAsync(int place, long offset, Memory<byte> buffer)
    {
        if (_layout.Locate(place, offset) is not { } at)
        {
            throw Missing(place);
        }
        if (_cache == null || at.Place == TorrentLayout.Parts)
        {
            await ReadAllAsync(place, offset, buffer).ConfigureAwait(false);
        }
        else if (!_cache.TryRead(this, at.Place, at.Position, buffer))
        {
            await ReadAheadAsync(at.Place, at.Position, buffer).ConfigureAwait(false);
        }
    }

    /// <summary>Reads a file as <see cref="ReadAsync"/> does, but always from the storage, to compare what it has.</summary>
    /// <returns>Whether it has as much</returns>
    /// <exception cref="TransferException">It couldn't be read</exception>
    public async Task<bool> ReadStoredAsync(int place, long offset, Memory<byte> buffer, CancellationToken cancellationToken) =>
        _layout.Locate(place, offset) is { } at && _entries.TryGetValue(at.Place, out var entry)
            && await InsistAsync(token => UseAsync(entry, open => open.ReadAsync(at.Position, buffer, token), token), cancellationToken).ConfigureAwait(false) == buffer.Length;

    // What MonoTorrent asks for was all written before
    private async Task ReadAllAsync(int place, long offset, Memory<byte> buffer)
    {
        if (!await ReadStoredAsync(place, offset, buffer, _closing.Token).ConfigureAwait(false))
        {
            var shorter = new TransferException($"The file '{PathOf(place)}' is shorter than it was", TransferErrorKind.Integrity, side: TransferSide.Target);
            Fail(shorter);
            throw shorter;
        }
    }

    /// <summary>
    /// Has the storage put what was written on its disk: all of it, or a file's, by its place.
    /// </summary>
    /// <returns>Whether it's there; otherwise something written since the last time may be lost, as its server was gone</returns>
    public async Task<bool> FlushAsync(int? place, CancellationToken cancellationToken)
    {
        foreach (var entry in _entries.Values.Where(entry => entry.Dirty && (place == null || entry.Place == place)))
        {
            try
            {
                entry.Dirty = false;
                await UseAsync(entry, async open =>
                {
                    await open.FlushAsync(cancellationToken).ConfigureAwait(false);
                    return true;
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (TransferException ex) when (ex.IsTransient)
            {
                entry.Dirty = true;
                _doubt = ex;
            }
            catch (Exception ex)
            {
                entry.Dirty = true;
                if (ex is not OperationCanceledException)
                {
                    Fail(ex);
                }
                throw;
            }
        }
        return _doubt == null;
    }

    /// <summary>
    /// Gives a file its name, once all of it was written, flushed and is right, or makes it, where it's empty.
    /// </summary>
    /// <returns>Whether it's saved; otherwise something of it may be lost, as with <see cref="FlushAsync"/></returns>
    public async Task<bool> CompleteAsync(int place, CancellationToken cancellationToken)
    {
        var entry = _entries.GetOrAdd(place, static place => new Entry(place));
        return await AloneAsync(entry, async () =>
        {
            if (entry.State == EntryState.Whole)
            {
                return true;
            }
            if (entry.State == EntryState.Found)
            {
                entry.File = entry.File! with { Tag = TagOf(place), Length = _layout.LengthOf(place) };
                await _files.AddAsync(entry.File, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var file = entry.File ??= await InsistAsync(token => _files.CreateAsync(_layout.Paths[place], TagOf(place), token), cancellationToken).ConfigureAwait(false);
                await CloseAsync(entry).ConfigureAwait(false);
                if (_doubt != null)
                {
                    return false;
                }
                entry.File = await InsistAsync(token => _files.CompleteAsync(file, _layout.LengthOf(place), token), cancellationToken).ConfigureAwait(false);
            }
            // Opened anew, only to be read
            await CloseAsync(entry).ConfigureAwait(false);
            entry.State = EntryState.Whole;
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes the parts of files not chosen, once the torrent isn't shared anymore.</summary>
    public async Task DeletePartsAsync(CancellationToken cancellationToken)
    {
        if (_entries.TryGetValue(TorrentLayout.Parts, out var parts) && parts.File is { } file)
        {
            await AloneAsync(parts, () => CloseAsync(parts), cancellationToken).ConfigureAwait(false);
            await _files.DeleteAsync(file, cancellationToken).ConfigureAwait(false);
            _entries.TryRemove(TorrentLayout.Parts, out _);
        }
    }

    /// <summary>Closes the files nothing was read from or written to for a while.</summary>
    public async Task CloseIdleAsync()
    {
        foreach (var entry in _entries.Values.Where(entry => entry.Open != null && !entry.Dirty && _options.Time.GetElapsedTime(entry.LastUsed) > _options.IdleTime))
        {
            if (entry.Gate.Wait(0))
            {
                try
                {
                    if (entry.Users == 0)
                    {
                        await CloseAsync(entry).ConfigureAwait(false);
                    }
                }
                finally
                {
                    entry.Gate.Release();
                }
            }
        }
    }

    /// <summary>
    /// Ends the run: waits a little for what's still to be written, and closes the files, flushed. What wasn't written then
    /// is <see cref="Lost"/>.
    /// </summary>
    /// <returns>Whether all that was written is on the storage's disk</returns>
    public async Task<bool> CloseAsync()
    {
        Task writers;
        lock (_lock)
        {
            _closed = true;
            writers = _writers;
        }
        await writers.WaitAsync(_options.CloseTime, _options.Time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!writers.IsCompleted)
        {
            await _closing.CancelAsync().ConfigureAwait(false);
            await writers.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        var flushed = _failure == null;
        using (var patience = new CancellationTokenSource(_options.CloseTime * 2, _options.Time))
        {
            try
            {
                flushed = flushed && await FlushAsync(place: null, patience.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Too late to do anything about it but compare it the next time
                flushed = false;
            }
        }
        await _closing.CancelAsync().ConfigureAwait(false);
        foreach (var entry in _entries.Values)
        {
            await AloneAsync(entry, () => DropAsync(entry), CancellationToken.None).ConfigureAwait(false);
        }
        _cache?.Forget(this);
        return flushed;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (!_closed)
        {
            await CloseAsync().ConfigureAwait(false);
        }
        _closing.Dispose();
    }

    /// <summary>The place a file is kept with, and back.</summary>
    public static string TagOf(int place) => place.ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc cref="TagOf"/>
    public static int? PlaceOf(SavedFile file) => int.TryParse(file.Tag, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var place) ? place : null;

    private string PathOf(int place) => place == TorrentLayout.Parts ? _layout.PartsPath : _layout.Paths[place];

    private TransferException Missing(int place) => new($"Nothing of '{PathOf(place)}' was saved", TransferErrorKind.NotFound, side: TransferSide.Target);

    private void Fail(Exception error)
    {
        lock (_lock)
        {
            // Whatever comes after it is only its consequence
            _failure ??= error;
        }
        _failed.TrySetResult();
    }

    // As many of these run as there is to write, up to the most at once
    private async Task WriteQueuedAsync()
    {
        while (Next() is { } writes)
        {
            try
            {
                await StoreAsync(writes).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (ex is not OperationCanceledException || !_closing.IsCancellationRequested)
                {
                    Fail(ex);
                }
                lock (_lock)
                {
                    _lost.UnionWith(writes.Select(write => write.Piece));
                }
            }
            writes.ForEach(write => write.Done.TrySetResult());
        }
    }

    // The write that waits longest, with those that go before and after it, in their order, or null once there's none
    private List<PendingWrite>? Next()
    {
        lock (_lock)
        {
            if (_writes.First is not { } first || _failure != null || _closing.IsCancellationRequested)
            {
                _writing--;
                foreach (var left in _writes)
                {
                    _lost.Add(left.Piece);
                    left.Done.TrySetResult();
                }
                _writes.Clear();
                return null;
            }
            _writes.Remove(first);
            var together = new List<PendingWrite> { first.Value };
            var length = first.Value.Content.Length;
            for (var write = _writes.First; write != null;)
            {
                var next = write.Next;
                var (last, start) = (together[^1], together[0]);
                if (write.Value.Place == start.Place && length + write.Value.Content.Length <= _options.LargestWrite
                    && (write.Value.Position == last.Position + last.Content.Length || write.Value.Position + write.Value.Content.Length == start.Position))
                {
                    together.Insert(write.Value.Position < start.Position ? 0 : together.Count, write.Value);
                    length += write.Value.Content.Length;
                    _writes.Remove(write);
                    // One seen before may go with it now
                    next = _writes.First;
                }
                write = next;
            }
            return together;
        }
    }

    private async Task StoreAsync(List<PendingWrite> writes)
    {
        var entry = _entries.GetOrAdd(writes[0].Place, static place => new Entry(place));
        var length = writes.Sum(write => write.Content.Length);
        var joined = writes.Count > 1 ? ArrayPool<byte>.Shared.Rent(length) : null;
        try
        {
            var content = writes[0].Content;
            if (joined != null)
            {
                var end = 0;
                foreach (var write in writes)
                {
                    write.Content.CopyTo(joined.AsMemory(end));
                    end += write.Content.Length;
                }
                content = joined.AsMemory(0, length);
            }
            await InsistAsync(token => UseAsync(entry, async open =>
            {
                if (entry.State == EntryState.Found)
                {
                    await CompareAsync(entry, open, writes[0].Position, content, token).ConfigureAwait(false);
                }
                else
                {
                    await open.WriteAsync(writes[0].Position, content, token).ConfigureAwait(false);
                    entry.Dirty = true;
                }
                return true;
            }, token), _closing.Token).ConfigureAwait(false);
        }
        finally
        {
            if (joined != null)
            {
                ArrayPool<byte>.Shared.Return(joined);
            }
        }
        if (entry.Place != TorrentLayout.Parts)
        {
            writes.ForEach(write => _cache?.Put(this, write.Place, write.Position, write.Content.Span));
        }
    }

    private static async Task CompareAsync(Entry entry, IStorageFile open, long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var there = new byte[content.Length];
        if (await open.ReadAsync(position, there, cancellationToken).ConfigureAwait(false) != there.Length || !content.Span.SequenceEqual(there))
        {
            throw new FoundFileDiffersException(entry.Place);
        }
    }

    // A piece's part of the file, or as much of it as is read at once, for all who ask for some of it meanwhile
    private async Task ReadAheadAsync(int place, long position, Memory<byte> buffer)
    {
        var within = _layout.PieceAt(place, position).Offset;
        var before = within % _options.LargestRead;
        var start = Math.Max(0, position - before);
        var end = Math.Min(Math.Min(position - before + _options.LargestRead, position - within + _layout.PieceLength), _layout.LengthOf(place));
        if (position + buffer.Length > end)
        {
            await ReadAllAsync(place, position, buffer).ConfigureAwait(false);
            return;
        }
        var reading = _reading.GetOrAdd((place, start), _ => new Lazy<Task<byte[]>>(async () =>
        {
            var content = new byte[end - start];
            await ReadAllAsync(place, start, content).ConfigureAwait(false);
            return content;
        }));
        try
        {
            var content = await reading.Value.ConfigureAwait(false);
            content.AsMemory((int)(position - start), buffer.Length).CopyTo(buffer);
            if (_reading.TryRemove(KeyValuePair.Create((place, start), reading)))
            {
                foreach (var (from, count) in BlocksOf(place, start, content.Length))
                {
                    _cache!.Put(this, place, start + from, content.AsSpan(from, count));
                }
            }
        }
        catch
        {
            _reading.TryRemove(KeyValuePair.Create((place, start), reading));
            throw;
        }
    }

    // The blocks peers ask for, which begin where a piece's do, so a file's first can be shorter
    private IEnumerable<(int From, int Count)> BlocksOf(int place, long start, int length)
    {
        const int Block = 16 * 1024;
        for (int from = 0, count; from < length; from += count)
        {
            count = Math.Min(Block - (int)(_layout.PieceAt(place, start + from).Offset % Block), length - from);
            yield return (from, count);
        }
    }

    /// <summary>
    /// Asks the storage for something, again while its server is gone, for as long as that may be for this and all others who
    /// wait for it together (<see cref="TorrentStoreOptions.Patience"/>); after that, and on any other error, the store failed.
    /// </summary>
    public async Task<T> InsistAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token);
        long? first = null;
        for (var wait = _options.FirstWait; ; wait = wait * 2 < _options.LongestWait ? wait * 2 : _options.LongestWait)
        {
            try
            {
                var result = await action(stopping.Token).ConfigureAwait(false);
                Interlocked.Exchange(ref _trouble, 0);
                return result;
            }
            catch (TransferException ex) when (ex.IsTransient && _failure == null)
            {
                var now = _options.Time.GetTimestamp();
                var since = Interlocked.CompareExchange(ref _trouble, now, 0) is not 0 and var started ? started : now;
                if (_options.Time.GetElapsedTime(Math.Min(since, first ??= now), now) >= _options.Patience)
                {
                    Fail(ex);
                    throw;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Fail(ex);
                throw;
            }
            await Task.Delay(wait, _options.Time, stopping.Token).ConfigureAwait(false);
        }
    }

    // Has something done with a file, which is opened for it, and made where it's to be written, together with others
    private async Task<T> UseAsync<T>(Entry entry, Func<IStorageFile, Task<T>> action, CancellationToken cancellationToken)
    {
        IStorageFile open;
        await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            open = entry.Open ?? await OpenAsync(entry, cancellationToken).ConfigureAwait(false);
            lock (entry)
            {
                entry.Users++;
            }
        }
        finally
        {
            entry.Gate.Release();
        }
        try
        {
            return await action(open).ConfigureAwait(false);
        }
        finally
        {
            entry.LastUsed = _options.Time.GetTimestamp();
            lock (entry)
            {
                if (--entry.Users == 0)
                {
                    entry.Unused?.TrySetResult();
                }
            }
        }
    }

    // Has something done with a file that nothing else uses meanwhile
    private static async Task<T> AloneAsync<T>(Entry entry, Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Task unused;
            lock (entry)
            {
                entry.Unused = entry.Users == 0 ? null : new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                unused = entry.Unused?.Task ?? Task.CompletedTask;
            }
            await unused.WaitAsync(cancellationToken).ConfigureAwait(false);
            return await action().ConfigureAwait(false);
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    private async Task<IStorageFile> OpenAsync(Entry entry, CancellationToken cancellationToken)
    {
        entry.File ??= await _files.CreateAsync(PathOf(entry.Place), TagOf(entry.Place), cancellationToken).ConfigureAwait(false);
        await MakeRoomAsync().ConfigureAwait(false);
        return entry.Open = await _files.OpenAsync(entry.File, write: entry.State == EntryState.Unfinished, cancellationToken).ConfigureAwait(false);
    }

    // Closes the file that wasn't used for the longest, where as many as may be are open
    private async Task MakeRoomAsync()
    {
        var open = _entries.Values.Where(entry => entry.Open != null).ToList();
        if (open.Count < _options.MostOpen)
        {
            return;
        }
        foreach (var entry in open.OrderBy(entry => entry.LastUsed))
        {
            if (entry.Gate.Wait(0))
            {
                try
                {
                    if (entry.Users == 0)
                    {
                        await CloseAsync(entry).ConfigureAwait(false);
                        return;
                    }
                }
                finally
                {
                    entry.Gate.Release();
                }
            }
        }
    }

    // Closes a file nothing uses, flushed, as only what was opened knows whether what it wrote is there
    private async Task<bool> CloseAsync(Entry entry)
    {
        if (entry is { Open: { } open, Dirty: true })
        {
            try
            {
                await open.FlushAsync(_closing.Token).ConfigureAwait(false);
                entry.Dirty = false;
            }
            catch (TransferException ex)
            {
                _doubt = ex;
            }
        }
        return await DropAsync(entry).ConfigureAwait(false);
    }

    private static async Task<bool> DropAsync(Entry entry)
    {
        if (entry.Open is { } open)
        {
            entry.Open = null;
            try
            {
                await open.DisposeAsync().ConfigureAwait(false);
            }
            catch (TransferException)
            {
                // Its server is gone, and with it what was open there
            }
        }
        return true;
    }

    private enum EntryState
    {
        Unfinished,
        Whole,
        Found
    }

    private sealed class Entry(int place)
    {
        public int Place { get; } = place;

        public SavedFile? File { get; set; }

        public volatile EntryState State;

        /// <summary>Held to open or close it, and while nothing else may use it.</summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public IStorageFile? Open { get; set; }

        /// <summary>How many use it now; under the entry's lock, as <see cref="Unused"/>.</summary>
        public int Users { get; set; }

        public TaskCompletionSource? Unused { get; set; }

        public long LastUsed { get; set; }

        /// <summary>Whether something was written since it was last flushed.</summary>
        public volatile bool Dirty;
    }

    private sealed record PendingWrite(int Place, long Position, ReadOnlyMemory<byte> Content, int Piece)
    {
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

/// <summary>How a <see cref="TorrentStore"/> goes about it.</summary>
internal sealed record TorrentStoreOptions
{
    /// <summary>How many writes run at once.</summary>
    public int WritesAtOnce { get; init; } = 4;

    /// <summary>The most bytes written at once, several blocks together.</summary>
    public int LargestWrite { get; init; } = 64 * 1024;

    /// <summary>The most bytes read at once from a server, for the blocks asked for next.</summary>
    public int LargestRead { get; init; } = 1024 * 1024;

    /// <summary>How many files are open at once.</summary>
    public int MostOpen { get; init; } = 16;

    /// <summary>How long a file stays open that nothing is read from or written to.</summary>
    public TimeSpan IdleTime { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>How long a server may be gone before the torrent stops.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>How long to wait before the server is asked again, twice as long each time, and at most.</summary>
    public TimeSpan FirstWait { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <inheritdoc cref="FirstWait"/>
    public TimeSpan LongestWait { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long closing waits for what's still to be written, and twice as long for the flush.</summary>
    public TimeSpan CloseTime { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The clock.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;
}

/// <summary>A file that was there already isn't the torrent's, as a block of it that came since says.</summary>
internal sealed class FoundFileDiffersException(int place) : Exception("A file that was there already isn't the torrent's")
{
    /// <summary>The file's place in the torrent.</summary>
    public int Place { get; } = place;
}
