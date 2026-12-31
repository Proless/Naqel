namespace Naqel.Plugins;

/// <summary>
/// One transfer of an engine: what the user added, from its source to its destination. It can have many files, such as a
/// folder or a torrent, and keep running after its content is complete, such as a torrent that seeds. In the libraries, a
/// <c>TransferOperation</c> moves one piece of content; a transfer of Naqel's own engine has one for each of its files.
/// </summary>
public interface IEngineTransfer
{
    /// <summary>
    /// The engine's own id for the transfer, which the manager keeps to find it again with
    /// <see cref="ITransferEngine.AttachAsync"/>.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// What the transfer is doing now. Safe to read from any thread.
    /// </summary>
    TransferSnapshot Snapshot { get; }

    /// <summary>
    /// Stops the transfer so it can continue later where it stopped. Completes once it has stopped.
    /// </summary>
    Task PauseAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Continues a paused or failed transfer.
    /// </summary>
    Task ResumeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Stops the transfer for good and forgets it, deleting what it transferred when <paramref name="deleteData"/> is set and
    /// the engine can (<see cref="EngineCapabilities.DeleteData"/>), with the folders it made for that, once they're empty,
    /// but not the transfer's destination. What nothing could use once the transfer is gone, such as part of a file under a name of
    /// the engine's own, it deletes either way.
    /// </summary>
    Task RemoveAsync(bool deleteData, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the transfer's own limits, also while it runs.
    /// </summary>
    Task SetLimitsAsync(TransferLimits limits, CancellationToken cancellationToken);

    /// <summary>
    /// What the transfer is doing now, in more detail than its snapshot, as a view of its own, such as a torrent's peers and
    /// trackers; <c>null</c> for none, as unless the engine says otherwise. While a UI shows it, it asks again every few
    /// seconds, so it answers quickly, from what the engine knows. It's to look at: a UI leaves out its fields and items
    /// to choose from, as what's chosen in it isn't kept. Its engine says it has views
    /// (<see cref="EngineCapabilities.TransferViews"/>).
    /// </summary>
    Task<PluginView?> GetViewAsync(CancellationToken cancellationToken) => Task.FromResult<PluginView?>(null);

    /// <summary>
    /// The links the transfer gets its content from, as far as they're known now, for the user to copy: what its own link led to,
    /// such as the one a file host's file is downloaded from, or a torrent file's magnet link. None, as unless the engine says
    /// otherwise.
    /// </summary>
    Task<IReadOnlyList<TransferFileLinks>> GetLinksAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TransferFileLinks>>([]);
}
