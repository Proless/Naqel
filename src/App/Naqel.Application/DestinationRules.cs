using System.Globalization;
using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// The user's rules for where jobs go (<see cref="NaqelSettings.Rules"/>): the first that's for a job says, by its link and
/// its labels as it's added, and by what it holds too once its engine knows.
/// </summary>
internal sealed class DestinationRules(NaqelApp app) : IJobPlacement
{
    public Uri? Place(JobInfo job, ITransferEngine engine, JobContent content) =>
        Find(job.Reference, engine, job.Labels, content) is { } destination ? In(destination, job.Data.GetValueOrDefault(JobData.Folder) ?? "") : null;

    /// <summary>
    /// Where the first rule for a job says it goes, or <c>null</c> where there's none; a rule for a type of file isn't for a
    /// job whose <paramref name="content"/> isn't known yet.
    /// </summary>
    public Uri? Find(Uri reference, ITransferEngine engine, IReadOnlyCollection<string> labels, JobContent? content)
    {
        var sites = SitesOf(reference, engine);
        var type = content == null ? null : FileTypes.Of(content.Files);
        foreach (var rule in app.AppSettings.Current.Rules.Where(rule => rule.Enabled))
        {
            var site = rule.Sites.FirstOrDefault(site => sites.Any(host => IsIn(host, site)));
            var label = rule.Labels.FirstOrDefault(label => labels.Contains(label, StringComparer.OrdinalIgnoreCase));
            if (rule.Sites.Count > 0 && site == null || rule.Labels.Count > 0 && label == null || rule.Types.Count > 0 && !(type is { } known && rule.Types.Contains(known)))
            {
                continue;
            }
            var now = app.LocalNow;
            var folder = PathPattern.Fill(rule.Folder, name => name switch
            {
                "site" => site ?? sites.FirstOrDefault(),
                "type" => type is { } held ? FileTypes.FolderOf(held) : null,
                "label" => label ?? labels.Order(StringComparer.CurrentCultureIgnoreCase).FirstOrDefault(),
                "year" => now.ToString("yyyy", CultureInfo.InvariantCulture),
                "month" => now.ToString("MM", CultureInfo.InvariantCulture),
                _ => content?.Values.GetValueOrDefault(name)
            });
            var destination = In(rule.Destination, folder);
            if (engine.CannotSaveTo(destination) == null)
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
        ((JobOperations)app.Jobs).CheckDestination(rule.Destination);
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
        return rule with
        {
            Destination = rule.Destination.AbsoluteUri.EndsWith('/') ? rule.Destination : new Uri(rule.Destination.AbsoluteUri + "/"),
            Folder = folder,
            Sites = [.. rule.Sites.Select(SiteOf).Distinct(StringComparer.Ordinal)],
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
    private static List<string> SitesOf(Uri reference, ITransferEngine engine)
    {
        var host = reference.IsFile || reference.Scheme == StorageLocations.Scheme ? "" : reference.IdnHost;
        List<string?> sites = [engine is NaqelEngine ? null : engine.HostOf(reference)?.Name, WithoutWww(host.ToLowerInvariant())];
        return [.. sites.OfType<string>().Where(site => site.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string WithoutWww(string host) => host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;

    private static bool IsIn(string host, string site) =>
        host.Equals(site, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase);

    /// <summary>A folder in a destination, which is a folder itself then; the destination as it is for none.</summary>
    internal static Uri In(Uri destination, string folder)
    {
        if (folder.Length == 0)
        {
            return destination;
        }
        var root = destination.AbsoluteUri.EndsWith('/') ? destination.AbsoluteUri : destination.AbsoluteUri + "/";
        return new Uri(root + string.Join('/', folder.Split('/').Select(Uri.EscapeDataString)) + "/");
    }
}
