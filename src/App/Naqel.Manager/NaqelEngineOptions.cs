using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// What Naqel's own engine works with.
/// </summary>
public sealed class NaqelEngineOptions
{
    /// <summary>
    /// The resolvers that turn a job's reference into sources, in order. The engine handles every reference one of
    /// them handles.
    /// </summary>
    public IList<ISourceResolver> SourceResolvers { get; } = new List<ISourceResolver>();

    /// <summary>
    /// Those of <see cref="SourceResolvers"/> whose links the engine shows before a job is added, with the files to
    /// choose from: sites' and formats', as a protocol's resolver knows no more of a link than its address.
    /// </summary>
    public IList<ISourceResolver> ShownResolvers { get; } = new List<ISourceResolver>();

    /// <summary>
    /// The resolvers the user can choose for a job by name.
    /// </summary>
    public IList<TransferResolver> AddedResolvers { get; } = new List<TransferResolver>();

    /// <summary>
    /// The resolvers that turn a job's destination into targets, in order.
    /// </summary>
    public IList<ITargetResolver> TargetResolvers { get; } = new List<ITargetResolver>();

    /// <summary>
    /// The settings of every transfer, such as connections and retries; a job's limits apply on top. A transfer asked to
    /// wait longer than the manager lets a job hold its place for fails, and the job waits in the queue
    /// (<see cref="JobManager.ShortestWait"/>).
    /// </summary>
    public TransferOptions TransferOptions { get; set; } = new() { Retry = RetryPolicy.Default with { MaxRequestedDelay = JobManager.ShortestWait } };
}
