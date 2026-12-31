using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// A transfer for an engine to start.
/// </summary>
/// <param name="TransferId">The manager's id for the transfer, which the engine's state for it is kept under</param>
/// <param name="Reference">What to transfer, such as a link, a <c>magnet:</c> link or a folder</param>
/// <param name="Destination">Where to put it, such as a folder</param>
public sealed record TransferRequest(string TransferId, Uri Reference, Uri Destination)
{
    /// <summary>The name of the transfer's resolver (<see cref="TransferInfo.Resolver"/>).</summary>
    public string Resolver { get; init; } = "";

    /// <summary>The transfer's own limits.</summary>
    public TransferLimits Limits { get; init; } = TransferLimits.None;

    /// <summary>What a write does when a file is there already.</summary>
    public WriteMode WriteMode { get; init; } = WriteMode.KeepBoth;

    /// <summary>
    /// Whether the files are moved rather than copied (<see cref="TransferInfo.Move"/>), which only Naqel's own engine does.
    /// </summary>
    public bool Move { get; init; }

    /// <summary>
    /// The transfer's own settings, by key, among the engine's <see cref="ITransferEngine.TransferSettings"/>; one that isn't here is
    /// the engine's to decide.
    /// </summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();
}
