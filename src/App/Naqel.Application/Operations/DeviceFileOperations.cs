using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// The files of the user's device: each announced file or folder is a storage location of its own, which is in no list, so
/// transfers read it, wait for it and go on with it as with any other. Naqel keeps only their names, sizes and dates.
/// </summary>
/// <param name="directory">Where those are kept</param>
/// <param name="locations">Gets their locations</param>
/// <param name="manager">Has the transfers, once Naqel started</param>
/// <param name="time">The clock</param>
/// <param name="stopping">Cancelled when Naqel stops</param>
internal sealed class DeviceFileOperations(string directory, StorageLocations locations, Func<TransferManager> manager, TimeProvider time, CancellationToken stopping)
    : IDeviceFileOperations, ITransferObserver
{
    private const string LocationPrefix = "device-";
    private const int MostFiles = 100_000;

    private static readonly TimeSpan WithoutTransfer = TimeSpan.FromDays(1);
    private static readonly TimeSpan LongestAsking = TimeSpan.FromSeconds(25);

    private readonly ConcurrentDictionary<string, DeviceStorage> _all = new(StringComparer.Ordinal);
    private readonly DeviceRanges _ranges = new(time);

    /// <summary>How long after a device was last heard of its files still count as there.</summary>
    public TimeSpan LongestAbsence { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Brings back what was announced before Naqel stopped.</summary>
    public void Start()
    {
        Directory.CreateDirectory(directory);
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            try
            {
                var kept = JsonSerializer.Deserialize<Kept>(File.ReadAllBytes(path), NaqelJson.Options);
                if (kept is { Files: { } files } && files.Id == Path.GetFileNameWithoutExtension(path))
                {
                    Register(new DeviceStorage(files, kept.AddedAt, _ranges));
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                Trace.TraceWarning($"What {path} says of files of the user's device couldn't be read: {ex.Message}");
            }
        }
    }

    /// <summary>Forgets those older than a day that no transfer is for.</summary>
    public void Sweep()
    {
        var old = _all.Values.Where(files => time.GetUtcNow() - files.AddedAt > WithoutTransfer).ToList();
        if (old.Count > 0)
        {
            var used = manager().Transfers.Select(transfer => FilesOf(transfer.Source)).OfType<DeviceStorage>().ToHashSet();
            old.Where(files => !used.Contains(files)).ToList().ForEach(Forget);
        }
    }

    public Task<IReadOnlyList<DeviceFiles>> AddAsync(AddDeviceFilesRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        Check(request.Files);
        Sweep();
        var device = new Device(LongestAbsence, time);
        var added = new List<DeviceFiles>();
        // A file on its own is a group of its own, and can't have a folder's name, as its path would be the folder's then
        foreach (var group in request.Files.GroupBy(file => file.Path.Split('/')[0], StringComparer.Ordinal))
        {
            var id = Guid.NewGuid().ToString("N")[..12];
            var files = group.ToList();
            var isFolder = files[0].Path.Contains('/', StringComparison.Ordinal);
            var about = new DeviceFiles(id, group.Key, StorageLocations.UriOf(LocationPrefix + id, group.Key, isFolder), files) { IsFolder = isFolder };
            var kept = new Kept(about, time.GetUtcNow());
            var path = PathOf(id);
            await File.WriteAllBytesAsync(path + ".new", JsonSerializer.SerializeToUtf8Bytes(kept, NaqelJson.Options), cancellationToken).ConfigureAwait(false);
            File.Move(path + ".new", path);
            Register(new DeviceStorage(about, kept.AddedAt, _ranges) { Device = device });
            added.Add(about);
        }
        return (IReadOnlyList<DeviceFiles>)added;
    });

    public Task<DeviceFiles> GetAsync(string id, CancellationToken cancellationToken = default) =>
        _all.TryGetValue(id, out var files) ? Task.FromResult(files.About) : Task.FromException<DeviceFiles>(Errors.NotFound("deviceFiles.notFound", ("id", id)));

    public async Task<NextDeviceRange> NextAsync(NextDeviceRangeRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request?.Ids, nameof(request));
        var ids = request.Ids.ToHashSet(StringComparer.Ordinal);
        var files = ids.Select(id => _all.GetValueOrDefault(id)).OfType<DeviceStorage>().ToList();
        if (request.IsLeaving)
        {
            files.ForEach(files => files.Device = null);
            return new NextDeviceRange(null, []);
        }
        var isBack = files.Exists(files => !files.IsPresent);
        // Those asked about together are there together, so sending one of them says so for the others
        var device = new Device(LongestAbsence, time);
        device.BeginAsking();
        files.ForEach(files => files.Device = device);
        _ranges.Ask(request.Sending, device, request.SenderId);
        // The transfers that waited for them
        var starting = isBack ? manager().CheckQueueAsync(stopping) : Task.CompletedTask;
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stopping);
        try
        {
            for (var started = time.GetTimestamp(); ;)
            {
                var changed = _ranges.Changed;
                var forgotten = ids.Where(id => !_all.ContainsKey(id)).ToList();
                var range = request.Sending.Count < DeviceRanges.MostAtOnce ? _ranges.Take(ids, device, request.SenderId) : null;
                var left = LongestAsking - time.GetElapsedTime(started);
                if (range != null || forgotten.Count > 0 || left <= TimeSpan.Zero || _ranges.IsOver(device, request.SenderId))
                {
                    return new NextDeviceRange(range, forgotten);
                }
                try
                {
                    await changed.WaitAsync(left, time, either.Token).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    // Nothing to send, which it then says
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new NextDeviceRange(null, []);
        }
        finally
        {
            device.EndAsking();
            _ranges.EndAsking(device, request.SenderId);
            await StartedAsync(starting).ConfigureAwait(false);
        }
    }

    public Task SendAsync(string id, int file, long offset, Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return _ranges.Begin(id, file, offset) is { } range
            ? range.SendAsync(content, cancellationToken)
            : Task.FromException(ErrorMessages.Create(NaqelErrorCode.InvalidState, "deviceFiles.notWanted"));
    }

    public async Task RefuseAsync(string id, int file, CancellationToken cancellationToken = default)
    {
        var files = await GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (file < 0 || file >= files.Files.Count)
        {
            throw Errors.NotFound("deviceFiles.notFound", ("id", id));
        }
        _ranges.Refuse(id, file, new TransferErrorException(DeviceErrors.Changed(files.Files[file].Path), TransferSide.Source));
    }

    /// <inheritdoc />
    public Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken)
    {
        if (transferEvent.Kind == TransferEventKind.Removed && FilesOf(transferEvent.Transfer.Source) is { } files && !manager().Transfers.Any(transfer => FilesOf(transfer.Source) == files))
        {
            Forget(files);
        }
        return Task.CompletedTask;
    }

    private static void Check(IReadOnlyList<DeviceFile>? files)
    {
        if (files is not { Count: > 0 })
        {
            throw Errors.Invalid("deviceFiles.none");
        }
        if (files.Count > MostFiles)
        {
            throw Errors.Invalid("deviceFiles.tooMany", ("most", MostFiles));
        }
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            if (file?.Path is not { Length: > 0 } path || !RelativePath.IsValid(path) || path.Contains('\\', StringComparison.Ordinal))
            {
                throw Errors.Invalid("deviceFiles.path", ("path", file?.Path));
            }
            if (file.Size < 0)
            {
                throw Errors.Invalid("deviceFiles.size", ("path", path));
            }
            if (!paths.Add(path))
            {
                throw Errors.Invalid("deviceFiles.samePath", ("path", path));
            }
            for (var slash = path.LastIndexOf('/'); slash > 0 && folders.Add(path[..slash]); slash = path.LastIndexOf('/', slash - 1))
            {
            }
        }
        // A file can't be a folder too
        if (paths.FirstOrDefault(folders.Contains) is { } both)
        {
            throw Errors.Invalid("deviceFiles.samePath", ("path", both));
        }
    }

    private static async Task StartedAsync(Task starting)
    {
        try
        {
            await starting.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            // Naqel stops
        }
    }

    private DeviceStorage? FilesOf(Uri link) => locations.TryLocate(link, out var storage, out _) ? storage as DeviceStorage : null;

    private string PathOf(string id) => Path.Combine(directory, id + ".json");

    private void Register(DeviceStorage files)
    {
        locations.Add(LocationPrefix + files.Id, files, maxActiveTransfers: 0);
        _all[files.Id] = files;
    }

    private void Forget(DeviceStorage files)
    {
        locations.Remove(LocationPrefix + files.Id);
        _all.TryRemove(files.Id, out _);
        _ranges.Signal();
        try
        {
            File.Delete(PathOf(files.Id));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tried again a day after the next start
        }
    }

    private sealed record Kept(DeviceFiles Files, DateTimeOffset AddedAt);
}
