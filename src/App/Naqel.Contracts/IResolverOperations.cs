using Naqel.Plugins;

namespace Naqel.Contracts;

/// <summary>
/// The resolvers, which say how Naqel gets at what a link leads to: each engine, for the links it takes itself, and those
/// plugins add, such as a service that fetches files for its subscribers.
/// </summary>
public interface IResolverOperations
{
    /// <summary>
    /// The resolvers there are now, in the order a new transfer is offered to them while none is chosen for it
    /// (<see cref="NaqelSettings.ResolverOrder"/>).
    /// </summary>
    Task<IReadOnlyList<ResolverInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Which resolvers take each of some links, from a quick look at the links alone, so a UI can offer them to choose from.
    /// </summary>
    /// <returns>For each link, in their order, its resolvers</returns>
    Task<IReadOnlyList<LinkResolvers>> FindAsync(FindResolversRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// A resolver, as a UI shows it.
/// </summary>
/// <param name="Name">Its stable name, which each of its transfers has as <see cref="TransferInfo.Resolver"/>, such as <c>real-debrid</c></param>
/// <param name="Title">Its name, to show, such as <c>Real-Debrid</c></param>
/// <param name="Engine">The name of the engine that runs its transfers; its own name for an engine's own</param>
public sealed record ResolverInfo(string Name, string Title, string Engine)
{
    /// <summary>The id of the plugin it comes from, or <c>null</c> for Naqel's own.</summary>
    public string? PluginId { get; init; }

    /// <summary>
    /// The service its links may need an account at (<see cref="ServiceInfo.Service"/>), to sign in to for a transfer that failed for
    /// want of one: its plugin's own, or the websites' for one that asks sites with the user's sign-ins; <c>null</c> for none.
    /// </summary>
    public string? Service { get; init; }

    /// <summary>
    /// Whether it can be chosen for a link it doesn't know, such as the video engine's for a page; it tries the link, and the
    /// transfer fails when it can't.
    /// </summary>
    public bool AcceptsAnyLink { get; init; }

    /// <summary>
    /// What its engine needs of the storage its transfers save to. One that needs <see cref="StorageNeeds.RandomAccess"/>
    /// transfers files in order, which can be slower, where a location hasn't it (<see cref="LocationInfo.Abilities"/>) and
    /// for a link that's uploaded to.
    /// </summary>
    public StorageNeeds Needs { get; init; }

    /// <summary>
    /// The settings a transfer of it can have of its own, such as a video's quality, chosen when it's added
    /// (<see cref="AddTransferRequest.Settings"/>); translated as <c>transferSettings.&lt;key&gt;.…</c> in its engine's plugin's
    /// catalogs.
    /// </summary>
    public IReadOnlyList<SettingDefinition> TransferSettings { get; init; } = [];
}

/// <summary>
/// Links to find the resolvers of.
/// </summary>
/// <param name="Links">The links</param>
public sealed record FindResolversRequest(IReadOnlyList<Uri> Links)
{
    /// <summary>Where they're to go, or <c>null</c> while that isn't known; a resolver for destinations takes none then.</summary>
    public Uri? Destination { get; init; }
}

/// <summary>
/// The resolvers of one link.
/// </summary>
/// <param name="Names">The names of those that take it when they're chosen, in order; not of those that can be chosen for any
/// link (<see cref="ResolverInfo.AcceptsAnyLink"/>) without knowing this one</param>
/// <param name="Automatic">The name of the one a transfer for it goes to while none is chosen, or <c>null</c> when none takes it</param>
public sealed record LinkResolvers(IReadOnlyList<string> Names, string? Automatic);
