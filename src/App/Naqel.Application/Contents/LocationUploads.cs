using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Storage;

namespace Naqel.Application;

/// <summary>
/// The files being written in the locations by whoever uses Naqel, each kept in a file of its own, so they go on after a
/// restart.
/// </summary>
/// <param name="directory">Where they're kept</param>
/// <param name="manager">Knows which files transfers write, once Naqel started</param>
/// <param name="time">The clock</param>
internal sealed class LocationUploads(string directory, Func<TransferManager> manager, TimeProvider time)
{
    private static readonly TimeSpan Unused = TimeSpan.FromDays(1);
    private static readonly TimeSpan BetweenSweeps = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<string, Upload> _all = new(StringComparer.Ordinal);

    internal static NaqelException NotFound(string id) => Errors.NotFound("locations.uploadNotFound", ("id", id));

    /// <summary>Brings back those from before Naqel stopped.</summary>
    public void Start()
    {
        Directory.CreateDirectory(directory);
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<KeptUpload>(File.ReadAllBytes(path), NaqelJson.Options) is { } kept && kept.Id == Path.GetFileNameWithoutExtension(path))
                {
                    // One a server takes only whole begins anew
                    Register(kept.AnyOrder ? kept : kept with { Written = [] });
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning($"What {path} says of an upload couldn't be read: {ex.Message}");
            }
        }
    }

    /// <summary>Begins one.</summary>
    /// <exception cref="NaqelException">Something else writes the file</exception>
    /// <exception cref="TransferException">The storage can't write it</exception>
    public async Task<Upload> CreateAsync(StorageLocation location, string path, long length, WriteMode mode, CancellationToken cancellationToken)
    {
        if (mode != WriteMode.KeepBoth && await location.Storage.GetAsync(path, cancellationToken).ConfigureAwait(false) is { } there && (there.IsFolder || mode == WriteMode.Fail))
        {
            throw ErrorMessages.Create(NaqelErrorCode.AlreadyExists, "locations.pathExists", ("path", path));
        }
        var upload = Register(new KeptUpload(Guid.NewGuid().ToString("N"), location.Name, path, length, mode, time.GetUtcNow()));
        try
        {
            await upload.BeginAsync(location.Storage, cancellationToken).ConfigureAwait(false);
            return upload;
        }
        catch
        {
            Forget(upload);
            throw;
        }
    }

    /// <summary>The upload <paramref name="id"/> in the location <paramref name="name"/>.</summary>
    /// <exception cref="NaqelException">There's none</exception>
    public Upload Get(string name, string id) => _all.TryGetValue(id ?? "", out var upload) && upload.Location == name ? upload : throw NotFound(id ?? "");

    /// <summary>Whether a file at <paramref name="path"/>, or in the folder there, is being written.</summary>
    public bool IsWriting(string name, string path) => _all.Values.Any(upload => !upload.IsCompleted && upload.Location == name
        && (upload.Path == path || upload.Path.StartsWith(path + "/", StringComparison.Ordinal)));

    /// <summary>Completes one, whose answer is kept for whoever didn't get it.</summary>
    public async Task<LocationItem> CompleteAsync(Upload upload, IStorage storage, Func<string, Task<LocationItem>> describe, CancellationToken cancellationToken)
    {
        var item = await upload.CompleteAsync(storage, describe, cancellationToken).ConfigureAwait(false);
        DeleteKept(upload.Id);
        return item;
    }

    /// <summary>Cancels one.</summary>
    /// <param name="upload">The upload</param>
    /// <param name="storage">Its location's storage, or <c>null</c> where that's gone</param>
    /// <param name="cancellationToken">Stops waiting to begin</param>
    public async Task CancelAsync(Upload upload, IStorage? storage, CancellationToken cancellationToken)
    {
        await upload.DiscardAsync(storage, cancellationToken).ConfigureAwait(false);
        Forget(upload);
    }

    /// <summary>
    /// Cancels those nobody has written to for a day, now and every hour, until Naqel stops.
    /// </summary>
    /// <param name="find">Finds a location's storage: whether there's such a location, and its storage while it's there</param>
    /// <param name="cancellationToken">Stops it</param>
    public async Task SweepAsync(Func<string, CancellationToken, Task<(bool Exists, IStorage? Storage)>> find, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                foreach (var upload in _all.Values.Where(upload => upload.IsUnusedSince(time.GetUtcNow() - Unused)))
                {
                    try
                    {
                        var (exists, storage) = await find(upload.Location, cancellationToken).ConfigureAwait(false);
                        // What's written of it is deleted once its location is back
                        if (storage != null || !exists || upload.IsCompleted)
                        {
                            await CancelAsync(upload, storage, cancellationToken).ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Trace.TraceWarning($"The unfinished upload of {upload.Path} to {upload.Location} couldn't be deleted: {ex.Message}");
                    }
                }
                await Task.Delay(BetweenSweeps, time, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Naqel stops
        }
    }

    /// <summary>Lets go of all of them as Naqel stops.</summary>
    public Task ReleaseAsync() => Task.WhenAll(_all.Values.Select(async upload =>
    {
        try
        {
            await upload.ReleaseAsync().ConfigureAwait(false);
        }
        catch (NaqelException)
        {
            // Canceled just now
        }
    }));

    private Upload Register(KeptUpload kept) => _all[kept.Id] = new Upload(kept, manager, SaveAsync, time);

    private async Task SaveAsync(KeptUpload kept)
    {
        var path = PathOf(kept.Id);
        try
        {
            await File.WriteAllBytesAsync(path + ".new", JsonSerializer.SerializeToUtf8Bytes(kept, NaqelJson.Options)).ConfigureAwait(false);
            File.Move(path + ".new", path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It goes on all the same, and after a restart from where it was kept last
            Trace.TraceWarning($"How far the upload of {kept.Path} is couldn't be kept: {ex.Message}");
        }
    }

    private void Forget(Upload upload)
    {
        _all.TryRemove(upload.Id, out _);
        DeleteKept(upload.Id);
    }

    private void DeleteKept(string id)
    {
        try
        {
            File.Delete(PathOf(id));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"What was kept of an upload couldn't be deleted: {ex.Message}");
        }
    }

    private string PathOf(string id) => Path.Combine(directory, id + ".json");
}
