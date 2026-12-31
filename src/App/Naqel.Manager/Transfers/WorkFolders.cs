using System.Diagnostics;
using System.Globalization;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The folders on this computer that transfers' engines write in before a file is whole, one for each transfer, named by its id
/// (<see cref="ITransferFiles.WorkFolder"/>), and the room they have there together. The folder they're in can be changed while
/// transfers run: those that have content in the one before finish there.
/// </summary>
/// <param name="root">The folder they're in, which holds nothing else</param>
/// <param name="limit">The most bytes transfers may have there together, or <c>null</c> for all the disk has</param>
/// <param name="formers">The folders they were in before, where transfers may have content still</param>
/// <param name="missing">Says why a folder they're in can't be used now, such as a share that isn't mounted, or
/// <c>null</c> where it can; anew where asked for, or as it was a moment ago</param>
/// <param name="within">Says which folder transfers work in that save to a folder of this computer, given that, or <c>null</c> for
/// <paramref name="root"/></param>
/// <param name="diskOf">Says how many bytes the disk a folder is on has available, and in all</param>
/// <param name="freed">Called when there may be room for a transfer that waits for it</param>
internal sealed class WorkFolders(string root, long? limit, IEnumerable<string> formers, Func<string, bool, CancellationToken, Task<TransferError?>>? missing,
    Func<string, CancellationToken, Task<string?>>? within, Func<string, (long Available, long Total)> diskOf, Action freed)
{
    /// <summary>
    /// What stays available on the disk whatever transfers write, as the system and Naqel's own data need it; a tenth of a disk
    /// that's smaller than ten times that.
    /// </summary>
    internal const long KeptAvailable = 2_000_000_000;

    private static readonly EnumerationOptions Everything = new() { RecurseSubdirectories = true, AttributesToSkip = 0 };

    private readonly Lock _lock = new();
    private readonly List<string> _formers = [.. formers.Where(former => former != root)];
    // The transfers that work in another folder: one they were in before, as they have content there, or one where they save to
    private readonly Dictionary<string, string> _elsewhere = new(StringComparer.Ordinal);
    private readonly List<Reservation> _reserved = [];
    // How much each transfer that waits in the queue for room needs, until it has it
    private readonly Dictionary<string, long> _waiting = new(StringComparer.Ordinal);
    private string _root = root;
    private long? _limit = limit;
    // How often a transfer took room, so one that counted it meanwhile counts again
    private int _taken;

    /// <summary>The full path of a transfer's folder, whether or not it's there.</summary>
    public string Of(string transferId) => Path.Combine(RootOf(transferId), transferId);

    /// <summary>
    /// Finds which transfers have content in which folder, as the manager starts, and deletes the folders of those that aren't
    /// there anymore.
    /// </summary>
    /// <param name="transferIds">The transfers there are</param>
    /// <param name="cancellationToken">Stops looking</param>
    public async Task OpenAsync(IReadOnlySet<string> transferIds, CancellationToken cancellationToken)
    {
        List<string> formers;
        lock (_lock)
        {
            formers = [.. _formers];
        }
        var here = await TransfersInAsync(_root, cancellationToken).ConfigureAwait(false);
        foreach (var transferId in here.Where(transferId => !transferIds.Contains(transferId)))
        {
            DeleteFrom(_root, transferId);
        }
        foreach (var former in formers)
        {
            var there = await TransfersInAsync(former, cancellationToken).ConfigureAwait(false);
            if (there.Any(here.Contains) && IsSame(former, _root))
            {
                // Only by another path, such as a link's
                continue;
            }
            foreach (var transferId in there)
            {
                // One that couldn't be reached for a while may have what its transfer began anew since
                if (!transferIds.Contains(transferId) || here.Contains(transferId))
                {
                    DeleteFrom(former, transferId);
                }
                else
                {
                    lock (_lock)
                    {
                        _elsewhere[transferId] = former;
                    }
                }
            }
            DeleteIfLeft(former);
        }
    }

    /// <summary>
    /// Has the transfers' folders in another folder from now on, but for those that have content in the one they're in now.
    /// </summary>
    public async Task ChangeAsync(string root, long? limit, CancellationToken cancellationToken)
    {
        string before;
        lock (_lock)
        {
            before = _root;
        }
        // Where that can't be reached now, there's nothing its transfers could finish
        var there = before == root ? [] : await TransfersInAsync(before, cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            (_root, _limit) = (root, limit);
            if (before != root)
            {
                _formers.Remove(root);
                _formers.Add(before);
                foreach (var transferId in there)
                {
                    _elsewhere.TryAdd(transferId, before);
                }
                // Back where they were before
                foreach (var transferId in _elsewhere.Where(transfer => transfer.Value == root).Select(transfer => transfer.Key).ToList())
                {
                    _elsewhere.Remove(transferId);
                }
            }
        }
        DeleteIfLeft(before);
        freed();
    }

    /// <summary>
    /// Has a transfer that saves to a folder of this computer work there, where it's on a disk of its own, unless it has begun
    /// somewhere else.
    /// </summary>
    public async Task WorkWithinAsync(string transferId, string folder, CancellationToken cancellationToken)
    {
        // Where the folder it would be in isn't there it can't be told, and what's on a share isn't asked for then
        if (within == null || IsElsewhere() || await MissingAsync(transferId, fresh: false, cancellationToken).ConfigureAwait(false) == null && Directory.Exists(Of(transferId))
            || await within(folder, cancellationToken).ConfigureAwait(false) is not { } root)
        {
            return;
        }
        lock (_lock)
        {
            if (root != _root && _elsewhere.TryAdd(transferId, root) && !_formers.Contains(root))
            {
                _formers.Add(root);
            }
        }

        bool IsElsewhere()
        {
            lock (_lock)
            {
                return _elsewhere.ContainsKey(transferId);
            }
        }
    }

    /// <summary>Why a transfer's folder can't be used now, or <c>null</c> where it can.</summary>
    public Task<TransferError?> MissingAsync(string transferId, bool fresh, CancellationToken cancellationToken) => MissingInAsync(RootOf(transferId), fresh, cancellationToken);

    /// <summary>Makes a transfer's folder and keeps room in it (<see cref="ITransferFiles.ReserveAsync"/>).</summary>
    public async Task<IDisposable> ReserveAsync(string transferId, long length, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (await MissingAsync(transferId, fresh: true, cancellationToken).ConfigureAwait(false) is { } gone)
        {
            throw new TransferErrorException(gone, TransferSide.Engine);
        }
        var folder = Of(transferId);
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new TransferException($"The work folder {folder} can't be made: {ex.Message}", TransferErrorKind.AccessDenied, side: TransferSide.Engine, innerException: ex);
        }
        while (true)
        {
            var room = RoomFor(transferId, length);
            // What's written already is there, however large
            if (length > room.Most && room.Lacking > 0)
            {
                throw new TransferErrorException(WorkFolderErrors.TooLargeFor(length, room.Most), TransferSide.Engine);
            }
            lock (_lock)
            {
                if (room.Taken != _taken)
                {
                    // Another transfer may have taken it meanwhile
                    continue;
                }
                if (room.Lacking > 0)
                {
                    throw new TransferErrorException(room.ErrorFor(length), TransferSide.Engine);
                }
                _waiting.Remove(transferId);
                _taken++;
                var reservation = new Reservation(this, transferId, length);
                _reserved.Add(reservation);
                return reservation;
            }
        }
    }

    /// <summary>
    /// Has a transfer that failed as it found no room wait for it. Not every one that finds none: it may go on with what it has,
    /// and what that takes is what it lacked.
    /// </summary>
    public void Wait(string transferId, TransferError full)
    {
        if (long.TryParse(full.Arguments.GetValueOrDefault(WorkFolderErrors.NeededArgument), NumberStyles.None, CultureInfo.InvariantCulture, out var length))
        {
            lock (_lock)
            {
                _waiting[transferId] = length;
            }
        }
    }

    /// <summary>What a transfer that waits for room waits with, until there's enough; <c>null</c> for one that doesn't wait.</summary>
    public TransferError? WaitOf(string transferId)
    {
        long length;
        lock (_lock)
        {
            if (!_waiting.TryGetValue(transferId, out length))
            {
                return null;
            }
        }
        var room = RoomFor(transferId, length);
        return room.Lacking > 0 ? room.ErrorFor(length) : null;
    }

    /// <summary>How many bytes transfers have room for and haven't written yet, in each folder they're in.</summary>
    public IReadOnlyList<(string Root, long Bytes)> Coming()
    {
        List<(string TransferId, string Root, long Length)> reserved;
        lock (_lock)
        {
            reserved = [.. _reserved.GroupBy(each => each.TransferId, StringComparer.Ordinal).Select(transfer => (transfer.Key, RootOf(transfer.Key), transfer.Sum(each => each.Length)))];
        }
        return [.. reserved.GroupBy(transfer => transfer.Root, StringComparer.Ordinal).Select(root => (root.Key, root.Sum(transfer => Math.Max(0, transfer.Length - SizeOf(Path.Combine(transfer.Root, transfer.TransferId))))))];
    }

    /// <summary>How many bytes transfers have in the folder they're in now.</summary>
    public long Measure()
    {
        var root = _root;
        return Names(root).Sum(transferId => SizeOf(Path.Combine(root, transferId)));
    }

    /// <summary>
    /// Deletes a transfer's folder with all that's in it. One that can't be deleted stays until Naqel starts again, such as while a
    /// program that wrote in it hasn't quite exited, or while the share it's on isn't there.
    /// </summary>
    public async Task DeleteAsync(string transferId, CancellationToken cancellationToken)
    {
        string root;
        lock (_lock)
        {
            root = RootOf(transferId);
            _elsewhere.Remove(transferId);
            _waiting.Remove(transferId);
        }
        if (await MissingInAsync(root, fresh: false, cancellationToken).ConfigureAwait(false) != null)
        {
            return;
        }
        DeleteFrom(root, transferId);
        DeleteIfLeft(root);
        freed();
    }

    private string RootOf(string transferId)
    {
        lock (_lock)
        {
            return _elsewhere.GetValueOrDefault(transferId, _root);
        }
    }

    private async Task<TransferError?> MissingInAsync(string root, bool fresh, CancellationToken cancellationToken) =>
        missing == null ? null : await missing(root, fresh, cancellationToken).ConfigureAwait(false);

    // The room there is for a transfer to have so many bytes more: how much of it is lacking, and how much there can be at most.
    // What was reserved and isn't written yet is taken already, and what's written counts whether it was reserved or not.
    private Room RoomFor(string transferId, long length)
    {
        var root = RootOf(transferId);
        Dictionary<string, long> reserved;
        long? limit;
        int taken;
        lock (_lock)
        {
            // The limit is for that folder; in one before transfers only finish, and one they save to is the user's for that
            limit = root == _root ? _limit : null;
            taken = _taken;
            reserved = _reserved.Where(each => RootOf(each.TransferId) == root).GroupBy(each => each.TransferId, StringComparer.Ordinal).ToDictionary(transfer => transfer.Key, transfer => transfer.Sum(each => each.Length), StringComparer.Ordinal);
        }
        var written = Names(root).ToDictionary(name => name, name => SizeOf(Path.Combine(root, name)), StringComparer.Ordinal);
        var (used, coming) = (0L, 0L);
        foreach (var each in reserved.Keys.Union(written.Keys))
        {
            var (kept, there) = (reserved.GetValueOrDefault(each), written.GetValueOrDefault(each));
            used += Math.Max(kept, there);
            coming += Math.Max(0, kept - there);
        }
        var own = reserved.GetValueOrDefault(transferId);
        var more = Math.Max(own + length, written.GetValueOrDefault(transferId)) - Math.Max(own, written.GetValueOrDefault(transferId));
        var disk = diskOf(root);
        var stays = Math.Min(KeptAvailable, disk.Total / 10);
        var lacking = Math.Max(more - (disk.Available - coming - stays), limit is { } most ? used + more - most : long.MinValue);
        return new Room(more == 0 ? 0 : lacking, Math.Min(disk.Total - stays, limit ?? long.MaxValue), taken);
    }

    // The transfers that have a folder in one, where that can be reached
    private async Task<IReadOnlyCollection<string>> TransfersInAsync(string root, CancellationToken cancellationToken) =>
        await MissingInAsync(root, fresh: true, cancellationToken).ConfigureAwait(false) == null ? Names(root).ToHashSet(StringComparer.Ordinal) : [];

    // Whether two paths are of the same folder, as what's written by one is there by the other
    private static bool IsSame(string one, string other)
    {
        var name = $"same-{Guid.NewGuid():N}";
        var file = Path.Combine(one, name);
        try
        {
            File.WriteAllBytes(file, []);
            try
            {
                return File.Exists(Path.Combine(other, name));
            }
            finally
            {
                File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It can't be told, so nothing in it is deleted
            return true;
        }
    }

    // Only what has the name of a transfer, should anything else have come in
    private static IReadOnlyList<string> Names(string root)
    {
        try
        {
            return Directory.Exists(root) ? [.. Directory.EnumerateDirectories(root).Select(Path.GetFileName).OfType<string>().Where(name => Guid.TryParseExact(name, "N", out _))] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static long SizeOf(string folder)
    {
        var size = 0L;
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", Everything))
            {
                // On Windows its folder says how large one is only once it's closed
                file.Refresh();
                size += file.Exists ? file.Length : 0;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Deleted meanwhile
        }
        return size;
    }

    private static void DeleteFrom(string root, string transferId)
    {
        var folder = Path.Combine(root, transferId);
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"The work folder {folder} couldn't be deleted: {ex.Message}");
        }
    }

    // Deletes a folder that transfers aren't in anymore, once the last of them is done, with the one it's in where that has nothing else
    private void DeleteIfLeft(string former)
    {
        lock (_lock)
        {
            if (!_formers.Contains(former) || _elsewhere.ContainsValue(former))
            {
                return;
            }
        }
        try
        {
            if (Directory.Exists(former))
            {
                Directory.Delete(former);
                if (Path.GetFileName(Path.GetDirectoryName(former)) == StorageLocations.WorkFolder)
                {
                    Directory.Delete(Path.GetDirectoryName(former)!);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another's content is in it, or it can't be reached now
        }
    }

    private void Release(Reservation reservation)
    {
        lock (_lock)
        {
            if (!_reserved.Remove(reservation))
            {
                return;
            }
        }
        freed();
    }

    private readonly record struct Room(long Lacking, long Most, int Taken)
    {
        public TransferError ErrorFor(long length) => WorkFolderErrors.FullFor(length, Math.Max(0, length - Lacking));
    }

    private sealed class Reservation(WorkFolders folders, string transferId, long length) : IDisposable
    {
        public string TransferId => transferId;

        public long Length => length;

        public void Dispose() => folders.Release(this);
    }
}
