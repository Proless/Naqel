using System.Runtime.CompilerServices;
using Naqel.Http;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>
/// Turns links to the file hosts Real-Debrid supports into its downloads, while there's an account: a file's link into
/// the file, and a folder's, or a link container's, into every file in it. It checks each link for its name and size,
/// which costs nothing, and leaves fetching the file to its source.
/// </summary>
internal sealed class RealDebridResolver(RealDebridApi api, Hosters hosters, HttpTransport transport, IAccounts accounts, Func<string, string?> setting, Texts texts)
    : ISourceResolver, ISiteHost
{
    // How many links are checked at once: a folder's one after another would take a while
    private const int ChecksAtOnce = 8;

    /// <inheritdoc />
    /// <remarks>Without an account, the links are left to whoever else takes them, such as HTTP.</remarks>
    public bool CanResolve(Uri reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (accounts.OfService(RealDebridApi.Service).Count == 0)
        {
            return false;
        }
        hosters.KeepFresh();
        return hosters.KindOf(reference) != LinkKind.None && !IsExcluded(reference);
    }

    /// <inheritdoc />
    /// <remarks>Whatever the file host, the content comes from Real-Debrid.</remarks>
    public JobHost? HostOf(Uri reference) =>
        new("real-debrid.com") { MaxActiveJobs = RealDebridPlugin.AtOnceOf(setting(RealDebridPlugin.AtOnceSetting)) };

    /// <inheritdoc />
    public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var kind = hosters.KindOf(reference);
        var links = kind switch
        {
            LinkKind.Folder => await api.FolderAsync(reference, cancellationToken).ConfigureAwait(false),
            LinkKind.Container => await api.ContainerAsync(reference, cancellationToken).ConfigureAwait(false),
            _ => []
        };
        if (links.Count == 0)
        {
            // Some links that look like a folder's are a file's
            if (kind == LinkKind.Container)
            {
                throw new TransferException(texts.Of("empty"), TransferErrorKind.NotFound, side: TransferSide.Source);
            }
            var file = await CheckAsync(reference, cancellationToken).ConfigureAwait(false);
            yield return new ResolvedSource(SourceOf(reference, file), "", InfoOf(file));
            yield break;
        }

        var folder = NameOf(reference);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var some in links.Chunk(ChecksAtOnce))
        {
            var files = await Task.WhenAll(some.Select(link => CheckInFolderAsync(link, cancellationToken))).ConfigureAwait(false);
            foreach (var (link, file) in some.Zip(files))
            {
                // One that couldn't be checked goes by its link, until it's fetched and says its name, or why it can't be
                var known = SafeName(file?.Name);
                var name = Unique(known ?? NameOf(link), taken);
                yield return new ResolvedSource(SourceOf(link, file), RelativePath.Combine(folder, name), known == null ? null : InfoOf(file)! with { Name = name })
                {
                    NameIsPlaceholder = known == null
                };
            }
        }
    }

    // What's known of a file, or null where Real-Debrid doesn't check links for this address but may still fetch them
    private async Task<CheckedFile?> CheckAsync(Uri link, CancellationToken cancellationToken)
    {
        try
        {
            return await api.CheckAsync(link, cancellationToken).ConfigureAwait(false);
        }
        catch (RealDebridException ex) when (ex.Code == RealDebridException.AddressRefused && Remote)
        {
            return null;
        }
    }

    // One file that's gone doesn't keep the others from being listed; the job says so when it's its turn
    private async Task<CheckedFile?> CheckInFolderAsync(Uri link, CancellationToken cancellationToken)
    {
        try
        {
            return await CheckAsync(link, cancellationToken).ConfigureAwait(false);
        }
        catch (RealDebridException ex) when (ex.IsAboutFile)
        {
            return null;
        }
    }

    private bool Remote => setting(RealDebridPlugin.RemoteSetting) == "true";

    private HosterSource SourceOf(Uri link, CheckedFile? file) => new(link, file, api, transport, () => Remote);

    private static SourceInfo? InfoOf(CheckedFile? file) => file == null ? null : new SourceInfo { Name = file.Name, Length = file.Length };

    private bool IsExcluded(Uri link) =>
        RealDebridPlugin.DomainsOf(setting(RealDebridPlugin.ExcludedSetting)).Any(domain =>
            link.Host.Equals(domain, StringComparison.OrdinalIgnoreCase) || link.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));

    // The end of a link's path as a name, such as a folder's, without its page's or its container's extension; its host where it has none
    private static string NameOf(Uri link)
    {
        var name = Uri.UnescapeDataString(link.Segments[^1].Trim('/'));
        foreach (var extension in (string[])[".html", ".htm", .. Hosters.Containers])
        {
            name = name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? name[..^extension.Length] : name;
        }
        return SafeName(name) ?? link.Host;
    }

    // A name that's one part of a path, or null
    private static string? SafeName(string? name)
    {
        var safe = name?.Replace('/', '_').Replace('\\', '_').Trim();
        return safe is { Length: > 0 } && RelativePath.IsValid(safe) ? safe : null;
    }

    private static string Unique(string name, HashSet<string> taken)
    {
        var unique = name;
        for (var i = 1; !taken.Add(unique); i++)
        {
            unique = $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}";
        }
        return unique;
    }
}
