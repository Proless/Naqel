using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// What the manager gives one engine: reports go into the manager's queue, state goes to the transfer store, and links
/// become the storages they're in.
/// </summary>
internal sealed class EngineHost(ChannelWriter<ManagerMessage> reports, ITransferStore store, Prompts prompts, StorageLocations locations, StorageRoutes routes, WrittenFiles files, SavedFiles saved, WorkFolders workFolders, Deliveries deliveries,
    Func<bool> checkSavedFiles, Func<bool> prefersWorkFolder, Func<TransferRequest, TransferContent, CancellationToken, Task<Uri>> place, FileMoves moves, TransferLinks links)
    : IEngineHost, IEngineState
{
    public IEngineState State => this;

    /// <summary>The files Naqel's own engine writes, by which the queue has a transfer wait.</summary>
    public WrittenFiles Files => files;

    /// <summary>Keeps the transfers in step with the files a transfer moves.</summary>
    public FileMoves Moves => moves;

    /// <summary>Keeps the links transfers get their files from.</summary>
    public TransferLinks Links => links;

    /// <summary>Whether what transfers save is read back and compared, as the user has it now.</summary>
    public bool CheckSavedFiles => checkSavedFiles();

    public IUserPrompt PromptFor(string transferId) => prompts.For(transferId);

    public void Report(string transferId, TransferSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(transferId);
        ArgumentNullException.ThrowIfNull(snapshot);
        // The queue has no bound, so a report never waits; after shutdown it's dropped
        reports.TryWrite(new EngineReport(transferId, snapshot));
    }

    public Task<Uri> PlaceAsync(TransferRequest request, TransferContent content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(content);
        return place(request, content, cancellationToken);
    }

    public async Task<ITransferFiles> OpenFilesAsync(TransferRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await TransferFiles.OpenAsync(request, new TransferFileParts(workFolders, saved, routes, files, deliveries, this, checkSavedFiles, prefersWorkFolder, CheckStorageAsync), token => CheckStorageAsync(request.Destination, token), cancellationToken).ConfigureAwait(false);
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

    public Task<string?> GetAsync(string transferId, string key, CancellationToken cancellationToken) =>
        store.GetEngineStateAsync(transferId, key, cancellationToken);

    public Task SetAsync(string transferId, string key, string? value, CancellationToken cancellationToken) =>
        store.SetEngineStateAsync(transferId, key, value, cancellationToken);
}

/// <summary>
/// Something for the manager's loop to take in, in order, under its lock.
/// </summary>
internal abstract record ManagerMessage(string TransferId)
{
    private static long _last;

    /// <summary>The order the message was made in, so the manager can tell what came before a transfer last started.</summary>
    public long Sequence { get; } = Interlocked.Increment(ref _last);

    /// <summary>The sequence of the latest message made so far.</summary>
    public static long Last => Interlocked.Read(ref _last);
}

/// <summary>
/// What an engine reported about one of its transfers.
/// </summary>
internal sealed record EngineReport(string TransferId, TransferSnapshot Snapshot) : ManagerMessage(TransferId);

/// <summary>
/// A prompt about a transfer opened or closed, so whether it awaits a response may have changed.
/// </summary>
internal sealed record PromptChange(string TransferId) : ManagerMessage(TransferId);

/// <summary>
/// The rules said where a transfer goes, once its engine knew what it holds.
/// </summary>
internal sealed record TransferPlaced(string TransferId, Uri Destination) : ManagerMessage(TransferId);

/// <summary>
/// A transfer in the queue may be able to start: it waited as long as it was asked to, or it was added with others.
/// </summary>
internal sealed record QueueChanged() : ManagerMessage("");
