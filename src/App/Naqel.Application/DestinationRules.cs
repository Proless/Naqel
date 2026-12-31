using System.Globalization;
using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// The user's rules for where transfers go (<see cref="NaqelSettings.Rules"/>): the first that's for a transfer says, by its source,
/// its type and its labels as it's added, and by what it holds too once its engine knows.
/// </summary>
/// <param name="settings">Has the rules</param>
/// <param name="destinations">Says where can be saved to</param>
/// <param name="canSave">Says whether an engine's transfers can save to a destination</param>
/// <param name="time">Says the day, for a folder named by it</param>
internal sealed class DestinationRules(AppSettingsStore settings, Destinations destinations, Func<ITransferEngine, Uri, bool> canSave, TimeProvider time) : ITransferPlacement
{
    public Uri? Place(TransferInfo transfer, ITransferEngine engine, TransferContent content) =>
        Find(transfer.Source, engine, transfer.Resolver, transfer.Labels, content) is { } destination ? Destinations.FolderIn(destination, transfer.Folder) : null;

    /// <summary>
    /// Where the first rule for a transfer says it goes, or <c>null</c> where there's none; a rule for a type of file isn't for a
    /// transfer whose <paramref name="content"/> isn't known yet.
    /// </summary>
    public Uri? Find(Uri source, ITransferEngine engine, string resolver, IReadOnlyCollection<string> labels, TransferContent? content)
    {
        var sites = SitesOf(source, engine);
        var type = content == null ? null : FileTypes.Of(content.Files);
        foreach (var rule in settings.Current.Rules.Where(rule => rule.Enabled))
        {
            var site = rule.Sites.FirstOrDefault(site => sites.Any(host => IsIn(host, site)));
            var label = rule.Labels.FirstOrDefault(label => labels.Contains(label, StringComparer.OrdinalIgnoreCase));
            var isFrom = rule.Sites.Count == 0 && rule.Locations.Count == 0 || site != null || source.Scheme == StorageLocations.Scheme && rule.Locations.Contains(source.Host);
            if (!isFrom || rule.TransferTypes.Count > 0 && !rule.TransferTypes.Contains(TransferTypes.Of(source, rule.Destination, resolver, move: false)) || rule.Labels.Count > 0 && label == null || rule.Types.Count > 0 && !(type is { } known && rule.Types.Contains(known)))
            {
                continue;
            }
            var now = time.GetLocalNow();
            var folder = PathPattern.Fill(rule.Folder, name => name switch
            {
                "site" => site ?? sites.FirstOrDefault(),
                "type" => type is { } held ? FileTypes.FolderOf(held) : null,
                "label" => label ?? labels.Order(StringComparer.CurrentCultureIgnoreCase).FirstOrDefault(),
                "year" => now.ToString("yyyy", CultureInfo.InvariantCulture),
                "month" => now.ToString("MM", CultureInfo.InvariantCulture),
                _ => content?.Values.GetValueOrDefault(name)
            });
            var destination = Destinations.FolderIn(rule.Destination, folder);
            if (canSave(engine, destination))
            {
                return destination;
            }
        }
        return null;
    }

    /// <summary>
    /// Checks a rule the user made or changed, as it's kept: its sites as hosts, and nothing twice.
    /// </summary>
    /// <exception cref="NaqelException">Its folder isn't one, or has a name in braces that isn't known, a site isn't one, or
    /// nothing can be saved where it says</exception>
    public DestinationRule Checked(DestinationRule rule)
    {
        destinations.Check(rule.Destination);
        var folder = string.Join('/', rule.Folder.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        if (!RelativePath.IsValid(folder) || folder.Contains('\\', StringComparison.Ordinal))
        {
            throw Errors.Invalid("settings.ruleFolder", ("folder", rule.Folder));
        }
        if (PathPattern.NamesIn(folder).FirstOrDefault(name => !DestinationRule.FolderNames.Contains(name)) is { } unknown)
        {
            throw Errors.Invalid("settings.ruleName", ("name", $"{{{unknown}}}"));
        }
        if (rule.Types.Any(type => !Enum.IsDefined(type)))
        {
            throw Errors.Invalid("settings.ruleType");
        }
        if (rule.TransferTypes.Any(type => !Enum.IsDefined(type) || type == TransferType.Move))
        {
            throw Errors.Invalid("settings.ruleTransferType");
        }
        foreach (var location in rule.Locations)
        {
            if (!Uri.TryCreate($"{StorageLocations.Scheme}://{location}/", UriKind.Absolute, out var from) || from.Host != location)
            {
                throw Errors.Invalid("transfers.noSuchLocation", ("name", location));
            }
            destinations.Check(from);
        }
        return rule with
        {
            Destination = Destinations.AsFolder(rule.Destination),
            Folder = folder,
            Sites = [.. rule.Sites.Select(SiteOf).Distinct(StringComparer.Ordinal)],
            Locations = [.. rule.Locations.Distinct(StringComparer.Ordinal)],
            TransferTypes = [.. rule.TransferTypes.Distinct()],
            Types = [.. rule.Types.Distinct()],
            Labels = [.. rule.Labels.Select(label => label.Trim()).Where(label => label.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)]
        };
    }

    // A site as typed, also as a link to it, by its host
    private static string SiteOf(string typed)
    {
        var text = typed.Trim();
        var host = Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out var link) ? link.IdnHost : "";
        return host.Length > 0 ? WithoutWww(host.ToLowerInvariant()) : throw Errors.Invalid("settings.ruleSite", ("site", typed));
    }

    // The sites a link is from: as an engine for sites names it, such as youtube.com for youtu.be, then by its own host.
    // Naqel's own engine says only who fetches a file host's files. None for this side's own files.
    private static List<string> SitesOf(Uri source, ITransferEngine engine)
    {
        var host = source.IsFile || source.Scheme == StorageLocations.Scheme ? "" : source.IdnHost;
        List<string?> sites = [engine is NaqelEngine ? null : engine.HostOf(source)?.Name, WithoutWww(host.ToLowerInvariant())];
        return [.. sites.OfType<string>().Where(site => site.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string WithoutWww(string host) => host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;

    private static bool IsIn(string host, string site) =>
        host.Equals(site, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase);
}
