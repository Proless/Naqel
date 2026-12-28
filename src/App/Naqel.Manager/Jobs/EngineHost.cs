using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// What the manager gives one engine: reports go into the manager's queue, state goes to the job store, and links
/// become the storages they're in.
/// </summary>
internal sealed class EngineHost(ChannelWriter<ManagerMessage> reports, IJobStore store, Prompts prompts, StorageLocations locations, StorageRoutes routes, WrittenFiles files, SavedFiles saved, WorkFolders workFolders, Deliveries deliveries,
    Func<bool> checkSavedFiles, Func<bool> prefersWorkFolder, Func<JobRequest, JobContent, CancellationToken, Task<Uri>> place, FileMoves moves, JobLinks links)
    : IEngineHost, IEngineState
{
    public IEngineState State => this;

    /// <summary>The files Naqel's own engine writes, by which the queue has a job wait.</summary>
    public WrittenFiles Files => files;

    /// <summary>Keeps the jobs in step with the files a job moves.</summary>
    public FileMoves Moves => moves;

    /// <summary>Keeps the links jobs get their files from.</summary>
    public JobLinks Links => links;

    /// <summary>Whether what jobs save is read back and compared, as the user has it now.</summary>
    public bool CheckSavedFiles => checkSavedFiles();

    public IUserPrompt PromptFor(string jobId) => prompts.For(jobId);

    public void Report(string jobId, JobSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(jobId);
        ArgumentNullException.ThrowIfNull(snapshot);
        // The queue has no bound, so a report never waits; after shutdown it's dropped
        reports.TryWrite(new EngineReport(jobId, snapshot));
    }

    public Task<Uri> PlaceAsync(JobRequest request, JobContent content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(content);
        return place(request, content, cancellationToken);
    }

    public async Task<IJobFiles> OpenFilesAsync(JobRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await JobFiles.OpenAsync(request, new JobFileParts(workFolders, saved, routes, files, deliveries, this, checkSavedFiles, prefersWorkFolder, CheckStorageAsync), token => CheckStorageAsync(request.Destination, token), cancellationToken).ConfigureAwait(false);
    }

    public bool TryLocate(Uri reference, [NotNullWhen(true)] out IStorage? storage, [NotNullWhen(true)] out string? path)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return routes.TryLocate(reference, out storage, out path);
    }

    public async Task CheckStorageAsync(Uri reference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (await locations.MissingAsync(reference, fresh: true, cancellationToken).ConfigureAwait(false) is { } missing)
        {
            throw StorageLocations.Gone(missing, TransferSide.Target);
        }
    }

    public Task<string?> GetAsync(string jobId, string key, CancellationToken cancellationToken) =>
        store.GetEngineStateAsync(jobId, key, cancellationToken);

    public Task SetAsync(string jobId, string key, string? value, CancellationToken cancellationToken) =>
        store.SetEngineStateAsync(jobId, key, value, cancellationToken);
}

/// <summary>
/// Something for the manager's loop to take in, in order, under its lock.
/// </summary>
internal abstract record ManagerMessage(string JobId)
{
    private static long s_last;

    /// <summary>The order the message was made in, so the manager can tell what came before a job last started.</summary>
    public long Sequence { get; } = Interlocked.Increment(ref s_last);

    /// <summary>The sequence of the latest message made so far.</summary>
    public static long Last => Interlocked.Read(ref s_last);
}

/// <summary>
/// What an engine reported about one of its jobs.
/// </summary>
internal sealed record EngineReport(string JobId, JobSnapshot Snapshot) : ManagerMessage(JobId);

/// <summary>
/// A prompt about a job opened or closed, so whether it awaits a response may have changed.
/// </summary>
internal sealed record PromptChange(string JobId) : ManagerMessage(JobId);

/// <summary>
/// The rules said where a job goes, once its engine knew what it holds.
/// </summary>
internal sealed record JobPlaced(string JobId, Uri Destination) : ManagerMessage(JobId);

/// <summary>
/// A job in the queue may be able to start: it waited as long as it was asked to, or it was added with others.
/// </summary>
internal sealed record QueueChanged() : ManagerMessage("");
