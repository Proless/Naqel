using Naqel;
using Naqel.Plugins;

namespace PLUGIN_NAMESPACE;

/// <summary>
/// Turns a link to a page on GitHub into the link of what it shows, which Naqel then downloads: a file's, or a
/// repository's as a ZIP file.
/// </summary>
internal sealed class GitHubResolver(IPluginSettings settings, IPluginLocalizer localizer) : ISourceResolver
{
    // Asked for every link, so it only looks at the link itself
    public bool CanResolve(Uri reference) =>
        reference.Scheme == Uri.UriSchemeHttps && reference.Host == "github.com" && PartsOf(reference) switch
        {
            [_, _] => settings.GetBoolean(Plugin.RepositoriesSetting) == true,
            [_, _, "blob" or "tree", _, ..] => true,
            _ => false
        };

    public IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, CancellationToken cancellationToken)
    {
        var file = PartsOf(reference) switch
        {
            [var owner, var repository] => $"{owner}/{repository}/archive/HEAD.zip",
            [var owner, var repository, "blob", .. var path] => $"{owner}/{repository}/raw/{string.Join('/', path)}",
            _ => throw new TransferException(
                localizer.Format("folder", "GitHub can't download a folder. Use the link to the repository or to a file."),
                TransferErrorKind.Unsupported, isTransient: false)
        };
        // Naqel's HTTP plugin takes it from here
        Resolved next = new ResolvedReference(new Uri($"https://github.com/{file}"));
        return AsyncEnumerable.Repeat(next, 1);
    }

    private static string[] PartsOf(Uri reference) => reference.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
}
