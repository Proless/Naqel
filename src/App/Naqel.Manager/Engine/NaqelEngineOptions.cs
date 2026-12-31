using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// What Naqel's own engine works with.
/// </summary>
public sealed class NaqelEngineOptions
{
    /// <summary>
    /// The resolvers that turn a transfer's reference into sources, in order. The engine handles every reference one of
    /// them handles.
    /// </summary>
    public IList<ISourceResolver> SourceResolvers { get; } = new List<ISourceResolver>();

    /// <summary>
    /// Those of <see cref="SourceResolvers"/> whose links the engine shows before a transfer is added, with the files to
    /// choose from: sites' and formats', as a protocol's resolver knows no more of a link than its address.
    /// </summary>
    public IList<ISourceResolver> ShownResolvers { get; } = new List<ISourceResolver>();

    /// <summary>
    /// The resolvers the user can choose for a transfer by name.
    /// </summary>
    public IList<TransferResolver> AddedResolvers { get; } = new List<TransferResolver>();

    /// <summary>
    /// The resolvers that turn a transfer's destination into targets, in order.
    /// </summary>
    public IList<ITargetResolver> TargetResolvers { get; } = new List<ITargetResolver>();

    /// <summary>
    /// How each file is transferred, such as its connections and retries; the transfer's limits apply on top. A file whose
    /// server asks to wait longer than the manager lets a transfer hold its place fails, and its transfer waits in the queue
    /// (<see cref="TransferManager.ShortestWait"/>).
    /// </summary>
    public TransferOptions TransferOptions { get; set; } = new() { Retry = RetryPolicy.Default with { MaxRequestedDelay = TransferManager.ShortestWait } };
}
