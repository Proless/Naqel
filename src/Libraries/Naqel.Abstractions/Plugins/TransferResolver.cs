namespace Naqel.Plugins;

/// <summary>
/// A resolver the user knows by its name and can choose for a transfer, such as a service that fetches files for its
/// subscribers: it says how Naqel gets at what a link leads to, or at a destination, and Naqel's own engine then moves it,
/// with the files to choose from, several connections, and going on where a job stopped. Every engine is one too, for the
/// links it takes itself, so a job always has one (<see cref="JobInfo.Resolver"/>).
/// </summary>
/// <param name="Name">Its stable name, such as <c>real-debrid</c>, which its jobs keep; no engine or other resolver has it</param>
/// <param name="Title">Its name, to show. Its English: the plugin's catalogs word it as <c>resolvers.&lt;name&gt;.title</c>.</param>
/// <remarks>
/// It has <see cref="Sources"/>, <see cref="Targets"/> or both, each only this resolver's: one whose links nobody has to
/// choose it for is added with <see cref="IPluginRegistry.AddSourceResolver"/> or
/// <see cref="IPluginRegistry.AddTargetResolver"/> instead.
/// </remarks>
public sealed record TransferResolver(string Name, string Title)
{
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
    /// Whether a link it takes may go to it while the user chose no resolver, when it's its turn, or <c>null</c> for always:
    /// not while its account is missing, say. Asked as often as <see cref="ISourceResolver.CanResolve"/>, and as quick.
    /// </summary>
    public Func<Uri, bool>? HandlesAutomatically { get; init; }
}
