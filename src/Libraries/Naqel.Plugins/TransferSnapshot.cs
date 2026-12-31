namespace Naqel.Plugins;

/// <summary>
/// What an engine says about one of its transfers at a moment.
/// </summary>
public sealed record TransferSnapshot
{
    /// <summary>
    /// A transfer that hasn't started yet.
    /// </summary>
    public static TransferSnapshot Empty { get; } = new();

    /// <summary>What the engine learned the content is called, such as a torrent's name, or <c>null</c> where it doesn't say.</summary>
    public string? Title { get; init; }

    /// <summary>Where the transfer stands.</summary>
    public TransferStatus State { get; init; } = TransferStatus.Preparing;

    /// <summary>The bytes moved so far, across all files.</summary>
    public long Transferred { get; init; }

    /// <summary>The bytes of all files, or <c>null</c> while any length is unknown.</summary>
    public long? Total { get; init; }

    /// <summary>
    /// While the transfer is <see cref="TransferStatus.Checking"/>, the bytes that were checked so far, across all files, for an engine
    /// that says; otherwise <c>null</c>.
    /// </summary>
    public long? Checked { get; init; }

    /// <summary>
    /// While the transfer is <see cref="TransferStatus.Saving"/>, the bytes that are where it goes so far, across all files, for an engine
    /// that says; otherwise <c>null</c>.
    /// </summary>
    public long? Saved { get; init; }

    /// <summary>The current rate in bytes per second.</summary>
    public double Rate { get; init; }

    /// <summary>
    /// Whether every file is complete. It can be <c>true</c> while the transfer still runs, such as a torrent that seeds.
    /// </summary>
    public bool ContentComplete { get; init; }

    /// <summary>The transfer's files, as far as they're known.</summary>
    public IReadOnlyList<TransferFile> Files { get; init; } = [];

    /// <summary>Why the transfer failed, when its state is <see cref="TransferStatus.Failed"/>.</summary>
    public TransferError? Error { get; init; }

    /// <summary>
    /// What the engine has to say about the transfer, such as a torrent's peers and ratio; empty unless it says
    /// something.
    /// </summary>
    public IReadOnlyList<Fact> Facts { get; init; } = [];
}
