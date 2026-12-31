using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Contracts;

/// <summary>
/// Adding transfers, and what can be done with them.
/// </summary>
public interface ITransferOperations
{
    /// <summary>
    /// Every transfer, in the order they were added.
    /// </summary>
    Task<IReadOnlyList<TransferInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// One transfer.
    /// </summary>
    /// <exception cref="NaqelException">There's no such transfer (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<TransferInfo> GetAsync(string transferId, CancellationToken cancellationToken = default);

    /// <summary>
    /// How fast all transfers together went over the last five minutes, for a graph that isn't empty when it opens; what comes
    /// after it is in the progress the events report (<see cref="TransfersProgressed"/>).
    /// </summary>
    /// <returns>The speeds, the oldest first, each until the next one; none while nothing was transferred. They aren't kept
    /// through a restart.</returns>
    Task<IReadOnlyList<SpeedSample>> GetSpeedHistoryAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a transfer, which waits in the queue until it may start.
    /// </summary>
    /// <returns>The transfer, as it was added</returns>
    /// <exception cref="NaqelException">Nothing handles its link (<see cref="NaqelErrorCode.UnsupportedLink"/>), or
    /// its destination isn't one this Naqel saves to (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task<TransferInfo> AddAsync(AddTransferRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds several transfers in one step, such as for every link pasted. Each is checked by itself: one that can't be added
    /// keeps none of the others from it. Cancelled before that step, it adds none.
    /// </summary>
    /// <returns>For each request, in their order, the transfer as it was added, still waiting in the queue, or why it wasn't</returns>
    Task<IReadOnlyList<AddTransferResult>> AddManyAsync(IReadOnlyList<AddTransferRequest> requests, CancellationToken cancellationToken = default);

    /// <summary>
    /// Has the resolver a transfer for a link would go to look at it first, such as for a video's title and the qualities it
    /// has, without adding a transfer.
    /// </summary>
    /// <returns>The resolver, and what it found, if it has anything to say before a transfer runs</returns>
    /// <exception cref="NaqelException">Nothing takes the link, or its resolver can't read it
    /// (<see cref="NaqelErrorCode.UnsupportedLink"/>, or as the resolver says), such as for want of an account at the
    /// service its plugin signs in to (<see cref="NaqelErrorCode.SignInNeeded"/>)</exception>
    Task<InspectedLink> InspectAsync(InspectLinkRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores a small file from the user's own device, such as a torrent file, which a server can't read by itself, so a transfer
    /// can be added for it by the link this answers. It's deleted once its transfer is removed, or after a day without one.
    /// </summary>
    /// <param name="name">The file's name, such as <c>ubuntu.torrent</c></param>
    /// <param name="content">What's in it, of 20 MB at most</param>
    /// <param name="cancellationToken">Stops storing it</param>
    /// <exception cref="NaqelException">No resolver takes such a file (<see cref="NaqelErrorCode.UnsupportedLink"/>), or it's
    /// too big or not a file's name (<see cref="NaqelErrorCode.InvalidArgument"/>)</exception>
    Task<StoredFile> StoreFileAsync(string name, Stream content, CancellationToken cancellationToken = default);

    /// <summary>
    /// What a transfer is doing now, in more detail than its progress, as its engine shows it, such as a torrent's peers and
    /// trackers. A UI asks again every few seconds while it shows it, where its engine has views
    /// (<see cref="EngineCapabilities.TransferViews"/>).
    /// </summary>
    /// <exception cref="NaqelException">There's no such transfer (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<TransferView> GetViewAsync(string transferId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The links a transfer gets its files from, as far as they're known now, besides the one it was added with, such as the one a
    /// file host's file is downloaded from. They're kept with the transfer; a direct one may expire.
    /// </summary>
    /// <exception cref="NaqelException">There's no such transfer (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<IReadOnlyList<TransferFileLinks>> GetLinksAsync(string transferId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pauses a transfer, so it continues where it stopped when resumed.
    /// </summary>
    Task PauseAsync(string transferId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pauses several transfers, each by itself: one that can't be paused keeps none of the others from it. Cancelled, those not
    /// reached yet stay as they are.
    /// </summary>
    /// <returns>Those that couldn't be paused, and why; none when all are</returns>
    Task<IReadOnlyList<TransferFailure>> PauseManyAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Continues a paused transfer, or tries a failed one again; it waits in the queue for its turn.
    /// </summary>
    Task ResumeAsync(string transferId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Continues several transfers, or tries them again, each by itself, as <see cref="PauseManyAsync"/> pauses them.
    /// </summary>
    /// <returns>Those that couldn't be continued, and why; none when all are</returns>
    Task<IReadOnlyList<TransferFailure>> ResumeManyAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Has a transfer that doesn't run go to another resolver, such as one that failed with the first: it starts over in the
    /// queue, without what it transferred before and the settings chosen for the first.
    /// </summary>
    /// <exception cref="NaqelException">It runs or completed (<see cref="NaqelErrorCode.InvalidState"/>), or the resolver
    /// doesn't take its link (<see cref="NaqelErrorCode.UnsupportedLink"/>)</exception>
    Task SetResolverAsync(string transferId, string resolver, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops a transfer for good and forgets it. With <paramref name="deleteData"/>, what it transferred is deleted too, but never
    /// what it moved (<see cref="TransferInfo.Move"/>).
    /// </summary>
    Task RemoveAsync(string transferId, bool deleteData = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops several transfers for good and forgets them, each by itself, as <see cref="PauseManyAsync"/> pauses them. With
    /// <paramref name="deleteData"/>, what they transferred is deleted too, but never what they moved.
    /// </summary>
    /// <returns>Those that couldn't be removed, and why; none when all are</returns>
    Task<IReadOnlyList<TransferFailure>> RemoveManyAsync(IReadOnlyCollection<string> transferIds, bool deleteData = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes a transfer's own limits, also while it runs.
    /// </summary>
    Task SetLimitsAsync(string transferId, TransferLimits limits, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces a transfer's labels.
    /// </summary>
    Task SetLabelsAsync(string transferId, IReadOnlyCollection<string> labels, CancellationToken cancellationToken = default);
}

/// <summary>
/// How fast all transfers together went at a time.
/// </summary>
/// <param name="Time">When it was</param>
/// <param name="BytesPerSecond">The speeds of the transfers that were transferring, together</param>
public sealed record SpeedSample(DateTimeOffset Time, double BytesPerSecond);

/// <summary>
/// What became of one of several transfers added together.
/// </summary>
/// <param name="Transfer">The transfer, as it was added, or <c>null</c> when it wasn't</param>
/// <param name="Error">Why it wasn't added, or <c>null</c> when it was</param>
public sealed record AddTransferResult(TransferInfo? Transfer, NaqelError? Error);

/// <summary>
/// One of several transfers that something couldn't be done with.
/// </summary>
/// <param name="TransferId">The transfer</param>
/// <param name="Error">Why it couldn't</param>
public sealed record TransferFailure(string TransferId, NaqelError Error);

/// <summary>
/// A link to look at before a transfer is added for it.
/// </summary>
/// <param name="Reference">The link</param>
public sealed record InspectLinkRequest(Uri Reference)
{
    /// <summary>
    /// The name of the resolver to look at it, as in <see cref="AddTransferRequest.Resolver"/>; <c>null</c> for the first that
    /// takes it.
    /// </summary>
    public string? Resolver { get; init; }

    /// <summary>What's chosen for the transfer so far, by the keys of the resolver's settings for a transfer; empty the first time.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// What the resolver a transfer for a link would go to found out about it.
/// </summary>
/// <param name="Resolver">The resolver's name (<see cref="ResolverInfo.Name"/>)</param>
/// <param name="View">What it found, and how a transfer for the link can download it, or <c>null</c> when it has nothing to say
/// before the transfer runs: then <see cref="ResolverInfo.TransferSettings"/> are those it can have</param>
public sealed record InspectedLink(string Resolver, PluginView? View);

/// <summary>
/// Which resolver a transfer is to go to.
/// </summary>
/// <param name="Resolver">The resolver's name (<see cref="ResolverInfo.Name"/>)</param>
public sealed record SetResolverRequest(string Resolver);

/// <summary>
/// A file stored from the user's own device.
/// </summary>
/// <param name="Link">The link to add a transfer for it by</param>
public sealed record StoredFile(Uri Link);

/// <summary>
/// What a transfer is doing now, as its engine shows it.
/// </summary>
/// <param name="View">The engine's view of the transfer, or <c>null</c> where it shows none, as for an engine without views
/// or a transfer it doesn't run now</param>
public sealed record TransferView(PluginView? View);

/// <summary>
/// A transfer to add.
/// </summary>
/// <param name="Reference">What to transfer, such as a link</param>
public sealed record AddTransferRequest(Uri Reference)
{
    /// <summary>
    /// Where to put it, such as <c>location://downloads/</c>, or <c>null</c> for where the user's rules say
    /// (<see cref="NaqelSettings.Rules"/>), or else <see cref="NaqelSettings.DefaultDestination"/>.
    /// </summary>
    public Uri? Destination { get; init; }

    /// <summary>
    /// The folder in the destination, the rules' too, to put it in, as a <see cref="RelativePath"/>, which keeps the transfers
    /// for each of what one link holds together (<see cref="ViewItem.Folder"/>); empty for none.
    /// </summary>
    public string Folder { get; init; } = "";

    /// <summary>
    /// Whether to move what <see cref="Reference"/> leads to, a file or folder in a location, to <see cref="Destination"/>, in
    /// the same location or another, rather than copy it: each original is deleted once its copy is there and was compared with
    /// it. Removing the transfer never deletes what it moved.
    /// </summary>
    public bool Move { get; init; }

    /// <summary>What to call it until its files say, such as <see cref="ViewItem.Title"/>, or <c>null</c>.</summary>
    public string? Title { get; init; }

    /// <summary>Labels for the transfer.</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];

    /// <summary>The transfer's own limits, or <c>null</c> for none.</summary>
    public TransferLimits? Limits { get; init; }

    /// <summary>
    /// What the transfer's writes do when a file is there already, or <c>null</c> for <see cref="NaqelSettings.WriteMode"/>.
    /// </summary>
    public WriteMode? WriteMode { get; init; }

    /// <summary>
    /// The name of the resolver for it (<see cref="ResolverInfo.Name"/>): one that takes the link, or one that can be
    /// chosen for any link (<see cref="ResolverInfo.AcceptsAnyLink"/>), such as the video engine's for a page; <c>null</c>
    /// for the first that takes it, in the user's order (<see cref="NaqelSettings.ResolverOrder"/>).
    /// </summary>
    public string? Resolver { get; init; }

    /// <summary>
    /// The transfer's own settings (<see cref="ResolverInfo.TransferSettings"/>) for each resolver it may go to, by the resolver's
    /// name, such as a video's quality; the transfer keeps those of the one it goes to, and its engine decides the rest.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Settings { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();
}
