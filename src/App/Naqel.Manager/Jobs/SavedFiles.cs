using System.Diagnostics;
using System.Text.Json;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// The files jobs saved, whatever engine they're of, kept with each job, so that the manager deletes them with it and
/// finds them where the user moved them.
/// </summary>
/// <param name="store">Keeps them, among the engine's state for the job, which goes with it</param>
/// <param name="routes">Say which storage a job saves to</param>
#pragma warning disable CA1001 // As the jobs' lock, it holds nothing the collector doesn't free
internal sealed class SavedFiles(IJobStore store, StorageRoutes routes)
#pragma warning restore CA1001
{
    // Among the engine's keys, which none of them starts with this
    private const string Key = "naqel.saved";

    // Each job's are kept as one list, which is read, changed and kept again
    private readonly SemaphoreSlim _turns = new(1, 1);

    /// <summary>The files a job saved, in that order.</summary>
    public async Task<IReadOnlyList<SavedFile>> OfAsync(string jobId, CancellationToken cancellationToken) =>
        await store.GetEngineStateAsync(jobId, Key, cancellationToken).ConfigureAwait(false) is { } kept ? JsonSerializer.Deserialize<List<SavedFile>>(kept) ?? [] : [];

    /// <summary>Keeps one more file a job saved.</summary>
    public Task AddAsync(string jobId, SavedFile file, CancellationToken cancellationToken) =>
        ChangeAsync(jobId, saved => [.. saved, file], cancellationToken);

    /// <summary>Finds a job's files where the user moved them, from now on.</summary>
    public Task FollowAsync(string jobId, ItemMove move, CancellationToken cancellationToken) =>
        ChangeAsync(jobId, saved => [.. saved.Select(file => file.StoragePath is { } path && move.Moves(path)
            ? file with { StoragePath = move.Of(path), Location = move.Shown(file.Location, path) }
            : file)], cancellationToken);

    /// <summary>
    /// Deletes the files a job saved, where their storage can, and the folders made for them that are empty then, but not the
    /// one the job saves to. One that's gone already is deleted too.
    /// </summary>
    /// <exception cref="TransferException">One couldn't be deleted; it and those after it stay</exception>
    public async Task DeleteAsync(JobInfo job, CancellationToken cancellationToken)
    {
        var files = (await OfAsync(job.Id, cancellationToken).ConfigureAwait(false)).Select(file => file.StoragePath).OfType<string>().ToList();
        if (files.Count == 0 || !routes.TryLocate(job.Destination, out var storage, out var folder) || storage is not IStorageDelete deleter)
        {
            return;
        }
        foreach (var path in files)
        {
            if (await storage.GetAsync(path, cancellationToken).ConfigureAwait(false) is { IsFolder: false } file)
            {
                await deleter.DeleteAsync(file, cancellationToken).ConfigureAwait(false);
            }
        }
        if (storage is not IStorageFolders folders)
        {
            return;
        }
        // Where the destination was a file's name, the folder that's in
        var within = job.Destination.AbsolutePath.EndsWith('/') || files.Exists(path => path.StartsWith(folder + "/", StringComparison.Ordinal)) ? folder : ParentOf(folder);
        foreach (var emptied in files.Select(ParentOf).Distinct(StringComparer.Ordinal))
        {
            try
            {
                await folders.DeleteEmptyFoldersAsync(emptied, within, cancellationToken).ConfigureAwait(false);
            }
            catch (TransferException ex)
            {
                // The files are gone, which is what was asked for
                Trace.TraceWarning($"The empty folder {emptied} of the job {job.Id} couldn't be deleted: {ex.Message}");
            }
        }
    }

    /// <summary>The folder a path is in; empty for the storage's own.</summary>
    public static string ParentOf(string path) => path.LastIndexOf('/') is >= 0 and var slash ? path[..slash] : "";

    private async Task ChangeAsync(string jobId, Func<IReadOnlyList<SavedFile>, IReadOnlyList<SavedFile>> change, CancellationToken cancellationToken)
    {
        await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var saved = await OfAsync(jobId, cancellationToken).ConfigureAwait(false);
            var changed = change(saved);
            if (!changed.SequenceEqual(saved))
            {
                await store.SetEngineStateAsync(jobId, Key, JsonSerializer.Serialize(changed), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _turns.Release();
        }
    }
}
