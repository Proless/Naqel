using System.Runtime.CompilerServices;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>
/// Turns links to the file hosts Real-Debrid supports into its downloads: a file's link into the file, and a folder's, or
/// a link container's, into every file in it; and a magnet link or a torrent file into the torrent's files, which
/// Real-Debrid downloads first. It checks each host's link for its name and size, which costs nothing, and leaves fetching
/// the file to its source.
/// </summary>
internal sealed class RealDebridResolver(RealDebridApi api, Hosters hosters, Torrents torrents, HandedOut handedOut, IDownloads downloads, IAccounts accounts, IPluginSettings settings, Texts texts)
    : ISourceResolver, ISiteHost
{
    // How many links are checked at once: a folder's one after another would take a while
    private const int ChecksAtOnce = 8;

    /// <inheritdoc />
    /// <remarks>
    /// Without an account it takes torrents all the same, once the user chose it for one, to say that it needs one; but no
    /// links to file hosts, as only Real-Debrid says which it supports, and it isn't asked before the user signed in to it.
    /// </remarks>
    public bool CanResolve(Uri reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (Torrents.IsTorrent(reference))
        {
            return true;
        }
        if (!HasAccount)
        {
            return false;
        }
        hosters.KeepFresh();
        return hosters.KindOf(reference) != LinkKind.None;
    }

    /// <summary>Whether a link it takes may go to it without the user choosing it for that: with an account, and not at an excluded domain.</summary>
    public bool HandlesAutomatically(Uri reference) => HasAccount && !IsExcluded(reference);

    private bool HasAccount => accounts.OfService(RealDebridApi.Service).Count > 0;

    /// <inheritdoc />
    /// <remarks>Whatever the file host, the content comes from Real-Debrid.</remarks>
    public TransferHost? HostOf(Uri reference) =>
        new("real-debrid.com") { MaxActiveTransfers = RealDebridPlugin.AtOnceOf(settings.GetValue(RealDebridPlugin.AtOnceSetting)) };

    /// <inheritdoc />
    public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(context);
        if (!HasAccount)
        {
            throw new TransferException(texts.Of("notSignedIn"), TransferErrorKind.Unauthorized, side: TransferSide.Source);
        }
        if (Torrents.IsTorrent(reference))
        {
            foreach (var file in await TorrentAsync(reference, context, cancellationToken).ConfigureAwait(false))
            {
                yield return file;
            }
            yield break;
        }
        var transferId = context.Get<TransferContext>()?.TransferId;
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
            yield return new ResolvedSource(SourceOf(reference, file, transferId), "", InfoOf(file));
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
                yield return new ResolvedSource(SourceOf(link, file, transferId), RelativePath.Combine(folder, name), known == null ? null : InfoOf(file)! with { Name = name })
                {
                    NameIsPlaceholder = known == null,
                    Link = hosters.KindOf(link) == LinkKind.None ? null : link
                };
            }
        }
    }

    // A torrent's files, by their places in it; for a transfer, only those chosen are fetched, by Real-Debrid too
    private async Task<IEnumerable<ResolvedSource>> TorrentAsync(Uri reference, ResolveContext context, CancellationToken cancellationToken)
    {
        var reader = context.Get<ILinkReader>();
        if (context.Get<TransferContext>()?.TransferId is not { } transferId)
        {
            var found = await torrents.LookAsync(reference, reader, cancellationToken).ConfigureAwait(false);
            var places = PlacesOf(found);
            // Of one the user has in the account, those selected there, which Real-Debrid has or gets; before that, all to choose from
            var there = places.Where(file => file.File.IsSelected).ToList();
            places = there.Count > 0 ? there : places;
            // Once Real-Debrid has them, each can be a transfer of its own
            var separate = Torrents.IsReady(found) && found.Links.Count == places.Count && found.Links.All(link => hosters.KindOf(link) == LinkKind.File);
            return places.Select((file, i) => new ResolvedSource(new TorrentSource(found, file.File, () => torrents.NotYet(found)), file.Path, file.Info) { Link = separate ? found.Links[i] : null });
        }

        // The files chosen are those the transfer keeps when they come out of here
        bool IsChosen((TorrentFile File, string Path, SourceInfo Info) file) =>
            context.Filter?.Invoke(new ResolvedSource(NoSource.Instance, file.Path, file.Info)) != false;
        var torrent = await torrents.OfTransferAsync(transferId, reference, reader, info =>
        {
            var chosen = PlacesOf(info).Where(IsChosen).Select(file => file.File.Id).ToList();
            return chosen.Count == info.Files.Count || chosen.Count == 0 ? null : chosen;
        }, cancellationToken).ConfigureAwait(false);
        var files = PlacesOf(torrent).Where(file => file.File.IsSelected).ToList();
        if (!Torrents.IsReady(torrent))
        {
            // Shown already, with their sizes; reading the first says how far Real-Debrid is, and the transfer waits
            return files.Select(file => new ResolvedSource(new TorrentSource(torrent, file.File, () => torrents.NotYet(torrent)), file.Path, file.Info));
        }
        if (torrent.Links.Count == files.Count)
        {
            return files.Select((file, i) => new ResolvedSource(SourceOf(torrent, file.File, torrent.Links[i], transferId), file.Path, file.Info));
        }
        // Many small files can come packed in fewer: each of those is where one of its files would be, under its own name
        return torrent.Links.Count > 0 && torrent.Links.Count < files.Count
            ? torrent.Links.Select((link, i) => new ResolvedSource(SourceOf(link, null, transferId), files[i].Path) { NameIsPlaceholder = true })
            : throw new TransferException(texts.Of("torrentFailed"), TransferErrorKind.Protocol, side: TransferSide.Source);
    }

    private TorrentSource SourceOf(TorrentInfo torrent, TorrentFile file, Uri link, string transferId) =>
        new(torrent, file, SourceOf(link, null, transferId), () => torrents.ForgetAsync(transferId, CancellationToken.None));

    // Each file of a torrent with where it goes: one alone by its name, and several in a folder of the torrent's name
    private static List<(TorrentFile File, string Path, SourceInfo Info)> PlacesOf(TorrentInfo torrent)
    {
        var files = torrent.Files.Select(file => (File: file, Parts: file.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(part => SafeName(part) ?? "_").ToList())).ToList();
        if (files is [var only])
        {
            var name = only.Parts.LastOrDefault() ?? SafeName(torrent.Name) ?? "torrent";
            return [(only.File, "", new SourceInfo { Name = name, Length = only.File.Length })];
        }
        var folder = SafeName(torrent.Name) ?? "torrent";
        // Where every path starts with the torrent's name already, it isn't said twice
        var within = files.All(file => file.Parts.Count > 1 && file.Parts[0] == folder) ? 1 : 0;
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return
        [
            .. files.Select(file =>
            {
                var inside = file.Parts.Skip(within).DefaultIfEmpty($"{file.File.Id}").ToList();
                var place = string.Join('/', inside.SkipLast(1).Prepend(folder));
                var name = inside[^1];
                for (var i = 1; !taken.Add($"{place}/{name}"); i++)
                {
                    name = $"{Path.GetFileNameWithoutExtension(inside[^1])} ({i}){Path.GetExtension(inside[^1])}";
                }
                return (file.File, $"{place}/{name}", new SourceInfo { Name = name, Length = file.File.Length });
            })
        ];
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

    // One file that's gone doesn't keep the others from being listed; the transfer says so when it's its turn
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

    private bool Remote => settings.GetBoolean(RealDebridPlugin.RemoteSetting) ?? false;

    private HosterSource SourceOf(Uri link, CheckedFile? file, string? transferId) =>
        new(link, file, api, downloads, () => Remote, transferId == null ? null : ready => handedOut.Add(transferId, ready));

    private static SourceInfo? InfoOf(CheckedFile? file) => file == null ? null : new SourceInfo { Name = file.Name, Length = file.Length };

    private bool IsExcluded(Uri link) =>
        RealDebridPlugin.DomainsOf(settings.GetLines(RealDebridPlugin.ExcludedSetting)).Any(domain =>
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
