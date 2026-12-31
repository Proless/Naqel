using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using MonoTorrent;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// The pieces of a torrent whose files are written from their start to their end, from when they come until they went on to
/// the storage: a window over those that are downloaded, in their order, which moves on as the storage takes them. They're in
/// a file of a fixed size, where a piece takes the place of one that went on, so however large the torrent and slow the
/// storage, it needs no more room.
/// </summary>
/// <remarks>
/// With room for all of them, they can come in any order, and stay until the torrent doesn't need them anymore.
/// What's in the file is found by the pieces' hashes after a restart, so nothing else is kept of it. Writing to it never fails
/// towards MonoTorrent, which would stop the torrent: whoever runs it looks at <see cref="Failure"/>.
/// </remarks>
internal sealed class PieceBuffer : IDisposable
{
    // Fewer couldn't hold what an upload keeps back while the piece it goes on with is on its way
    private const int FewestPieces = 4;

    private readonly TorrentLayout _layout;
    private readonly PieceChecker _checker;
    private readonly string _path;
    private readonly Lock _lock = new();
    // The pieces that are downloaded, in their order, and where each is among them, or less than none
    private readonly int[] _pieces;
    private readonly int[] _ranks;
    private readonly bool[] _wanted;
    private readonly bool[] _here;
    // Of those that were compared since they came, the checksums of what each file has of them, as many can be in one
    private readonly Dictionary<int, byte[]>?[] _checksums;
    // Those that are to come yet
    private readonly BitField _missing;
    private SafeFileHandle? _file;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _front;
    private int _version = 1;
    private int _awaited = -1;
    private long _awaitedSince;
    private volatile Exception? _failure;

    /// <summary>A buffer for the pieces of a torrent, with none of them wanted yet (<see cref="Want"/>).</summary>
    /// <param name="layout">What the pieces are made of</param>
    /// <param name="checker">Compares them with the torrent's hashes</param>
    /// <param name="path">The file they're in, which is made where it isn't there</param>
    /// <param name="size">How large that may get</param>
    public PieceBuffer(TorrentLayout layout, PieceChecker checker, string path, long size)
    {
        _layout = layout;
        _checker = checker;
        _path = path;
        _ranks = new int[layout.Needed.Length];
        _pieces = [.. Enumerable.Range(0, layout.Needed.Length).Where(piece => layout.Needed[piece])];
        Array.Fill(_ranks, -1);
        for (var rank = 0; rank < _pieces.Length; rank++)
        {
            _ranks[_pieces[rank]] = rank;
        }
        _wanted = new bool[layout.Needed.Length];
        _here = new bool[layout.Needed.Length];
        _checksums = new Dictionary<int, byte[]>?[layout.Needed.Length];
        _missing = new BitField(layout.Needed.Length);
        Slots = (int)Math.Clamp(size / layout.PieceLength, FewestPieces, Math.Max(FewestPieces, _pieces.Length));
    }

    /// <summary>How many pieces it has room for.</summary>
    public int Slots { get; }

    /// <summary>How large its file gets at most.</summary>
    public long Size => (long)Slots * _layout.PieceLength;

    /// <summary>Why it takes nothing anymore, once it doesn't, such as as the disk is full.</summary>
    public Exception? Failure => _failure;

    /// <summary>Completes once something of it changed: a piece came, or went on.</summary>
    public Task Changed
    {
        get
        {
            lock (_lock)
            {
                return _changed.Task;
            }
        }
    }

    /// <summary>How much room all of a torrent's pieces need that are downloaded.</summary>
    public static long SizeOf(TorrentLayout layout) => (long)Math.Max(FewestPieces, layout.Needed.Count(needed => needed)) * layout.PieceLength;

    /// <summary>
    /// Takes all the room it may need on its disk at once, unless its file is there already: pieces that come in any order would
    /// leave gaps, which take none until they're filled, and others would count on that.
    /// </summary>
    /// <returns>Whether there's that much, and its file could be made</returns>
    public bool TryAllocate()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            if (!File.Exists(_path))
            {
                using var file = File.OpenHandle(_path, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.None, preallocationSize: Size);
                RandomAccess.SetLength(file, Size);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Delete();
            return false;
        }
    }

    /// <summary>
    /// Whether it has room for all of a file until that's saved, by the file's place, and so never has to have it downloaded
    /// again: one of up to half its size, so that the next can come meanwhile, or any where it has room for the whole torrent.
    /// </summary>
    public bool Keeps(int place) => _pieces.Length <= Slots || _layout.PiecesOf(place).Count() <= Slots / 2;

    /// <summary>Whether a piece is to come yet.</summary>
    public bool IsMissing
    {
        get
        {
            lock (_lock)
            {
                return !_missing.AllFalse;
            }
        }
    }

    /// <summary>Whether a piece is in it, as the torrent says.</summary>
    public bool Has(int piece)
    {
        lock (_lock)
        {
            return _here[piece];
        }
    }

    /// <summary>Whether a piece went on, so it's not in it anymore.</summary>
    public bool WentOn(int piece)
    {
        lock (_lock)
        {
            return _ranks[piece] < _front;
        }
    }

    /// <summary>Whether there's room for a piece now, so it's in it or may come.</summary>
    public bool HasRoomFor(int piece)
    {
        lock (_lock)
        {
            return IsOpen(piece);
        }
    }

    /// <summary>The first of some pieces that isn't in it, or <c>null</c> where all are.</summary>
    public int? FirstMissing(IEnumerable<int> pieces)
    {
        lock (_lock)
        {
            foreach (var piece in pieces)
            {
                if (!_here[piece])
                {
                    return piece;
                }
            }
            return null;
        }
    }

    /// <summary>A piece is wanted, or isn't as its files are there.</summary>
    public void Want(int piece, bool wanted)
    {
        lock (_lock)
        {
            _wanted[piece] = wanted;
            Update(piece);
        }
    }

    /// <summary>A piece came and is right.</summary>
    public void Add(int piece)
    {
        lock (_lock)
        {
            if (!IsOpen(piece) || _failure != null)
            {
                return;
            }
            _here[piece] = true;
            Update(piece);
        }
        Signal();
    }

    /// <summary>A piece isn't in it as the torrent says, so it has to come again.</summary>
    public void Remove(int piece)
    {
        lock (_lock)
        {
            _here[piece] = false;
            Update(piece);
        }
    }

    /// <summary>No piece before this one is needed anymore, so others may take their place.</summary>
    /// <param name="piece">The piece, or <c>null</c> where none is needed</param>
    public void MoveOn(int? piece)
    {
        lock (_lock)
        {
            var front = piece is { } next ? _ranks[next] : _pieces.Length;
            if (front <= _front)
            {
                return;
            }
            var before = _front;
            _front = front;
            for (var rank = before; rank < front; rank++)
            {
                _here[_pieces[rank]] = false;
                Update(_pieces[rank]);
            }
        }
        Signal();
    }

    /// <summary>
    /// Goes back to a piece that went on, as its file has to be written again from its start. What's in it of what comes after
    /// stays, as far as there's room. Only while nothing writes to it.
    /// </summary>
    public void GoBack(int piece)
    {
        lock (_lock)
        {
            var front = _ranks[piece];
            if (front >= _front)
            {
                return;
            }
            _front = front;
            for (var rank = front; rank < _pieces.Length; rank++)
            {
                if (rank >= front + Slots)
                {
                    _here[_pieces[rank]] = false;
                }
                Update(_pieces[rank]);
            }
        }
        Signal();
    }

    /// <summary>Finds what's in its file from before.</summary>
    /// <exception cref="TransferException">The file can't be used</exception>
    public async Task FindAsync(CancellationToken cancellationToken)
    {
        long length;
        try
        {
            var file = Open();
            length = RandomAccess.GetLength(file);
            if (length > Size)
            {
                // It was larger before
                RandomAccess.SetLength(file, Size);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw FailureOf(ex);
        }
        for (var rank = _front; length > 0 && rank < Math.Min(_front + Slots, _pieces.Length); rank++)
        {
            if (_wanted[_pieces[rank]])
            {
                await FindAsync(_pieces[rank], cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Finds whether a piece is in its file from before.</summary>
    public async Task FindAsync(int piece, CancellationToken cancellationToken)
    {
        if (await _checker.IsRightAsync(piece, ReadAsync, cancellationToken).ConfigureAwait(false) == true)
        {
            Add(piece);
        }
    }

    /// <summary>
    /// Whether a piece in it is still as the torrent says, as far as the torrent has its hash, with the SHA-256 of what a file
    /// has of it: whoever reads that later compares what it got, as the disk may spoil it in between.
    /// </summary>
    /// <param name="piece">The piece</param>
    /// <param name="place">The file's place</param>
    /// <param name="cancellationToken">Stops comparing</param>
    /// <returns>Whether it's right, and the checksum, which there's none of where the torrent has no hash</returns>
    public async Task<(bool IsRight, byte[]? Checksum)> CompareAsync(int piece, int place, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_here[piece] && _checksums[piece] is { } known)
            {
                return (true, known.GetValueOrDefault(place));
            }
        }
        var hashes = new Dictionary<int, IncrementalHash>();
        try
        {
            var isRight = await _checker.IsRightAsync(piece, async (other, offset, content, token) =>
            {
                if (!await ReadAsync(other, offset, content, token).ConfigureAwait(false))
                {
                    return false;
                }
                if (!hashes.TryGetValue(other, out var hash))
                {
                    hashes[other] = hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                }
                hash.AppendData(content.Span);
                return true;
            }, cancellationToken).ConfigureAwait(false) != false;
            if (!isRight)
            {
                return (false, null);
            }
            var checksums = hashes.ToDictionary(hash => hash.Key, hash => hash.Value.GetHashAndReset());
            lock (_lock)
            {
                _checksums[piece] = checksums;
            }
            return (true, checksums.GetValueOrDefault(place));
        }
        finally
        {
            foreach (var hash in hashes.Values)
            {
                hash.Dispose();
            }
        }
    }

    /// <summary>Writes a part of a piece, where there's room for that piece.</summary>
    public async Task WriteAsync(int piece, long offset, ReadOnlyMemory<byte> content)
    {
        lock (_lock)
        {
            if (!IsOpen(piece) || _failure != null)
            {
                return;
            }
        }
        try
        {
            await RandomAccess.WriteAsync(Open(), content, PositionOf(piece, offset)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            _failure ??= FailureOf(ex);
            Signal();
        }
    }

    /// <summary>Reads a part of a piece, also of one of which not all came yet.</summary>
    /// <returns>Whether it could, which it can't of a piece that isn't in it, or went on meanwhile</returns>
    public async Task<bool> TryReadAsync(int piece, long offset, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (!HasRoomFor(piece))
        {
            return false;
        }
        for (int done = 0, count; done < buffer.Length; done += count)
        {
            try
            {
                count = await RandomAccess.ReadAsync(Open(), buffer[done..], PositionOf(piece, offset + done), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                count = 0;
            }
            if (count == 0)
            {
                return false;
            }
        }
        // Another may have taken its place while it was read
        return HasRoomFor(piece);
    }

    /// <summary>How much of a file is in it from <paramref name="offset"/> on without a gap, and the piece missing after that.</summary>
    /// <param name="place">The file's place</param>
    /// <param name="offset">Where in the file</param>
    /// <param name="enough">How much it's enough to know of</param>
    public (long Length, int? Missing) ReadyFrom(int place, long offset, long enough)
    {
        var length = _layout.LengthOf(place);
        if (offset >= length)
        {
            return (0, null);
        }
        lock (_lock)
        {
            var (piece, within) = _layout.PieceAt(place, offset);
            for (var ready = 0L; ; ready += _layout.PieceLength - within, within = 0, piece++)
            {
                if (offset + ready >= length)
                {
                    return (length - offset, null);
                }
                if (!_here[piece])
                {
                    return (ready, piece);
                }
                if (ready >= enough)
                {
                    return (ready, null);
                }
            }
        }
    }

    /// <summary>The storage waits for a piece, so more than one peer may be asked for it.</summary>
    public void Await(int piece)
    {
        lock (_lock)
        {
            if (_awaited != piece)
            {
                _awaited = piece;
                _awaitedSince = Stopwatch.GetTimestamp();
            }
        }
    }

    /// <summary>The piece the storage waits for, if it does so for <paramref name="time"/> already.</summary>
    public int? AwaitedFor(TimeSpan time)
    {
        lock (_lock)
        {
            return _awaited >= 0 && _missing[_awaited] && Stopwatch.GetElapsedTime(_awaitedSince) >= time ? _awaited : null;
        }
    }

    /// <summary>Which pieces are to come, and which of them there's room for.</summary>
    /// <param name="known">The version of what the caller has of that</param>
    /// <param name="missing">Gets those that are to come</param>
    /// <param name="open">Gets those of them there's room for now</param>
    /// <returns>The version of what the caller has now</returns>
    public int GetMissing(int known, BitField missing, BitField open)
    {
        lock (_lock)
        {
            if (known != _version)
            {
                missing.From(_missing!);
                open.SetAll(false);
                for (var rank = _front; rank < Math.Min(_front + Slots, _pieces.Length); rank++)
                {
                    open[_pieces[rank]] = _missing[_pieces[rank]];
                }
            }
            return _version;
        }
    }

    /// <summary>How many pieces came, also those that went on.</summary>
    public int CountCome()
    {
        lock (_lock)
        {
            return _front + _pieces.Skip(_front).Take(Slots).Count(piece => _here[piece]);
        }
    }

    /// <summary>Deletes its file, as nothing's needed of it anymore.</summary>
    public void Delete()
    {
        Dispose();
        try
        {
            File.Delete(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It goes with the transfer's folder
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            _file?.Dispose();
            _file = null;
        }
    }

    /// <summary>Has who waits for a change look again (<see cref="Changed"/>).</summary>
    public void Signal()
    {
        TaskCompletionSource changed;
        lock (_lock)
        {
            changed = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        changed.TrySetResult();
    }

    private async Task<bool> ReadAsync(int place, long offset, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var (piece, within) = _layout.PieceAt(place, offset);
        return await TryReadAsync(piece, within, buffer, cancellationToken).ConfigureAwait(false);
    }

    private long PositionOf(int piece, long offset) => (long)(_ranks[piece] % Slots) * _layout.PieceLength + offset;

    private bool IsOpen(int piece) => _ranks[piece] >= _front && _ranks[piece] < _front + Slots;

    private void Update(int piece)
    {
        if (!_here[piece])
        {
            _checksums[piece] = null;
        }
        var missing = _wanted[piece] && !_here[piece] && _ranks[piece] >= _front;
        _missing[piece] = missing;
        _version++;
    }

    private SafeFileHandle Open()
    {
        lock (_lock)
        {
            if (_file == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                _file = File.OpenHandle(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, FileOptions.Asynchronous);
            }
            return _file;
        }
    }

    // No space left on the device, on Linux and on Windows
    private static TransferException FailureOf(Exception error) => error.HResult is 28 or unchecked((int)0x80070070) or unchecked((int)0x80070027)
        ? new TransferException("There isn't enough space for the torrent's buffer in Naqel's work folder", TransferErrorKind.InsufficientStorage, side: TransferSide.Engine, innerException: error)
        : new TransferException($"The torrent's buffer in Naqel's work folder can't be used: {error.Message}", TransferErrorKind.Unknown, side: TransferSide.Engine, innerException: error);
}
