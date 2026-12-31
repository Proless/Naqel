using System.Diagnostics.CodeAnalysis;
using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// What the manager offers an engine: a way to report changes, and a place to keep state.
/// </summary>
public interface IEngineHost
{
    /// <summary>
    /// Tells the manager what a transfer is doing now: its state, its progress, its files. Call it from any thread and as
    /// often as something changes; the manager keeps the latest, and only the transfer's state changes are kept for good.
    /// </summary>
    /// <param name="transferId">The manager's id for the transfer, from <see cref="TransferRequest.TransferId"/></param>
    /// <param name="snapshot">What the transfer is doing now</param>
    void Report(string transferId, TransferSnapshot snapshot);

    /// <summary>
    /// Where the engine keeps what it needs to continue its transfers after a restart, such as checkpoints, for an engine
    /// that has no store of its own. The manager deletes a transfer's state when the transfer is removed.
    /// </summary>
    IEngineState State { get; }

    /// <summary>
    /// Prompts the user about a transfer, such as for a password its link needs; the transfer awaits the response
    /// (<see cref="TransferStatus.AwaitingResponse"/>) until the user gives it.
    /// </summary>
    /// <param name="transferId">The manager's id for the transfer</param>
    IUserPrompt PromptFor(string transferId);

    /// <summary>
    /// Where a transfer's content goes, now its engine knows what it holds: into the folder the user's rules say for it, such as
    /// videos into one of their own, or where the transfer goes already, as when the user chose a destination themselves. An
    /// engine asks once it knows its files' names, before it saves any, and saves into the answer from then on, as it
    /// stays the same for the transfer; its request has it too after a restart.
    /// </summary>
    /// <param name="request">The transfer, as the engine has it</param>
    /// <param name="content">What it holds, as far as the engine knows</param>
    /// <param name="cancellationToken">Stops waiting</param>
    Task<Uri> PlaceAsync(TransferRequest request, TransferContent content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult(request.Destination);
    }

    /// <summary>
    /// A transfer's files: a folder of its own on this computer to work in, and those it saves, which Naqel keeps, deletes with
    /// the transfer and finds where the user moves them. Asked again, such as after a restart or once the transfer was placed
    /// (<see cref="PlaceAsync"/>), it answers the same files.
    /// </summary>
    /// <param name="request">The transfer, with the destination it saves to</param>
    /// <param name="cancellationToken">Stops looking what the destination is</param>
    /// <exception cref="TransferException">The destination's storage can't say what's there</exception>
    Task<ITransferFiles> OpenFilesAsync(TransferRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// The storage and the path in it that <paramref name="reference"/> stands for, for an engine that reads or writes files
    /// through Naqel's storages itself: a link into a storage location, such as <c>location://nas/films/</c>, or a
    /// <c>file:</c> link where Naqel may use local files, as on the desktop, whose storage is a folder of this computer
    /// (<see cref="ILocalStorage"/>) as a location's may be. <c>false</c> for anything else, such as a <c>file:</c> link on a
    /// server.
    /// </summary>
    /// <param name="reference">A link to a file or a folder</param>
    /// <param name="storage">The storage it's in</param>
    /// <param name="path">The path in it</param>
    bool TryLocate(Uri reference, [NotNullWhen(true)] out IStorage? storage, [NotNullWhen(true)] out string? path)
    {
        storage = null;
        path = null;
        return false;
    }

    /// <summary>
    /// Checks that what holds a location is there now, such as the share mounted on its folder, for an engine that saves
    /// there only at its end: Naqel checks as a transfer starts, and what's saved while the share is gone would be on the disk
    /// below it. A transfer that fails so waits in the queue until it's back. Any other link has nothing to check.
    /// </summary>
    /// <param name="reference">A link into a location, such as the transfer's destination</param>
    /// <param name="cancellationToken">Stops checking</param>
    /// <exception cref="TransferException">It isn't there</exception>
    Task CheckStorageAsync(Uri reference, CancellationToken cancellationToken) => Task.CompletedTask;
}
