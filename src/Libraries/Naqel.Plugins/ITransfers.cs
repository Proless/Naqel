using Naqel.Storage;

namespace Naqel.Plugins;

/// <summary>
/// The transfers, for a plugin that adds some itself, such as a feed's new episodes, or links another program hands over, or that
/// says of something it lists whether there's a transfer for it already.
/// </summary>
/// <remarks>
/// A transfer a plugin adds runs as one the user adds does, and says which plugin added it. A plugin adds only what the user
/// had it do, such as with a setting: links it only found, such as on its page, go to New transfer, where the user chooses
/// (<see cref="PageResponse.Links"/>).
/// </remarks>
public interface ITransfers
{
    /// <summary>
    /// Every transfer there is, whoever added it, in the order they were added, as they are now; none while Naqel is still
    /// starting. An <see cref="ITransferObserver"/> is told what happens to them.
    /// </summary>
    IReadOnlyList<TransferInfo> All { get; }

    /// <summary>
    /// Adds a transfer, which waits in the queue until it may start.
    /// </summary>
    /// <returns>The transfer, as it was added</returns>
    /// <exception cref="TransferException">Nothing handles its link (<see cref="TransferErrorKind.Unsupported"/>)</exception>
    /// <exception cref="ArgumentException">Its destination isn't one Naqel saves to, there's no default one, or a setting
    /// can't have its value</exception>
    /// <exception cref="InvalidOperationException">Naqel is still starting, as while the plugin registers</exception>
    Task<TransferInfo> AddAsync(NewTransfer transfer, CancellationToken cancellationToken);
}

/// <summary>
/// A transfer for a plugin to add (<see cref="ITransfers.AddAsync"/>); what it doesn't say is as the user's settings say.
/// </summary>
/// <param name="Source">What to transfer, such as a link</param>
public sealed record NewTransfer(Uri Source)
{
    /// <summary>Where to put it, such as <c>location://downloads/</c>, or <c>null</c> for where the user's rules
    /// say, or else the default location.</summary>
    public Uri? Destination { get; init; }

    /// <summary>
    /// The folder in the destination, the rules' too, to put it in, as a <see cref="RelativePath"/>, such as one of the name
    /// of the list it's from, which keeps the list's transfers together; empty for none.
    /// </summary>
    public string Folder { get; init; } = "";

    /// <summary>What it's called until its files say, such as an episode's title, or <c>null</c> (<see cref="TransferInfo.Title"/>).</summary>
    public string? Title { get; init; }

    /// <summary>Labels for the transfer.</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];

    /// <summary>What its writes do when a file is there already, or <c>null</c> for the user's setting.</summary>
    public TransferWriteMode? WriteMode { get; init; }

    /// <summary>The name of the resolver for it, an engine's or a <see cref="TransferResolver"/>'s, or <c>null</c> for the
    /// first that takes it, in the user's order.</summary>
    public string? Resolver { get; init; }

    /// <summary>
    /// The transfer's own settings (<see cref="ITransferEngine.TransferSettings"/>) for each resolver it may go to, by the resolver's
    /// name, such as a video's quality.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Settings { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();
}
