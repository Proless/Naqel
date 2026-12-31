namespace Naqel.Plugins;

/// <summary>
/// What says how Naqel gets at what a link leads to, or at a destination, such as an HTTP server's or a file host's; Naqel's
/// own engine then moves it, with the files to choose from, several connections, and going on where a transfer stopped.
/// </summary>
/// <param name="Name">Its stable name, such as <c>real-debrid</c>, for one the user knows and can choose for a transfer, such as
/// a service that fetches files for its subscribers: its transfers keep it, and no engine or other resolver has it. Empty for one
/// nobody has to choose, as nothing else takes its links, such as a protocol's or a site's.</param>
/// <param name="Title">The name of one the user can choose, to show. Its English: the plugin's catalogs word it as
/// <c>resolvers.&lt;name&gt;.title</c>.</param>
/// <remarks>
/// It has <see cref="Sources"/>, <see cref="Targets"/> or both. Every engine is a resolver too, for the links it takes itself,
/// so a transfer always has one (<see cref="TransferInfo.Resolver"/>).
/// </remarks>
public sealed record TransferResolver(string Name = "", string Title = "")
{
    /// <summary>
    /// When one without a name is asked: a site's before a protocol's, and within a role in the order plugins and their calls
    /// added them. One with a name goes by the order the user's settings have the resolvers in.
    /// </summary>
    public ResolverRole Role { get; init; } = ResolverRole.Site;

    /// <summary>
    /// Which links it takes and what each leads to, or <c>null</c> for links as Naqel resolves them anyway. It takes a link
    /// also when something is missing that the user can see to, such as an account, and then fails saying what
    /// (<see cref="TransferErrorKind.Unauthorized"/>). It can read other links with <see cref="ILinkReader"/>, and says
    /// where its links' content comes from where it's an <see cref="ISiteHost"/>.
    /// </summary>
    public ISourceResolver? Sources { get; init; }

    /// <summary>Which destinations it takes and what's written there, or <c>null</c> for destinations as Naqel resolves them anyway.</summary>
    public ITargetResolver? Targets { get; init; }

    /// <summary>
    /// For one with a name: whether a link it takes may go to it while the user chose no resolver, when it's its turn, or <c>null</c> for always:
    /// not while its account is missing, say. Asked as often as <see cref="ISourceResolver.CanResolve"/>, and as quick.
    /// </summary>
    public Func<Uri, bool>? HandlesAutomatically { get; init; }
}
