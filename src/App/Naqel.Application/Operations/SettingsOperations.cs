using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed partial class SettingsOperations(NaqelApp app) : ISettingsOperations
{
    public Task<NaqelSettings> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(app.AppSettings.Current);

    public Task<NaqelSettings> SetAsync(NaqelSettings settings, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.MaxActiveJobs <= 0)
        {
            throw Errors.Invalid("settings.maxActiveJobs");
        }
        if (settings.MaxActiveJobsPerHost < 0 || settings.MaxBytesPerSecond < 0)
        {
            throw Errors.Invalid("settings.negativeLimit");
        }
        if (settings.ConnectionsPerJob <= 0)
        {
            throw Errors.Invalid("settings.connections");
        }
        if (settings.DefaultDestination is { } destination)
        {
            ((JobOperations)app.Jobs).CheckDestination(destination);
        }
        // A rule kept already stays as it is, also once its location is gone, so other settings can still be changed
        var known = app.AppSettings.Current.Rules.Select(KeyOf).ToHashSet(StringComparer.Ordinal);
        settings = settings with { Rules = [.. settings.Rules.Select(rule => known.Contains(KeyOf(rule)) ? rule : app.Rules.Checked(rule))] };
        if (settings.PluginSources.Any(source => string.IsNullOrWhiteSpace(source.Address)))
        {
            throw Errors.Invalid("settings.emptySource");
        }
        if (settings.PluginSources.Any(source => string.IsNullOrWhiteSpace(source.Name)))
        {
            throw Errors.Invalid("settings.unnamedSource");
        }
        if (settings.PluginSources.Any(source => source.BuiltIn))
        {
            throw Errors.Invalid("settings.builtInSource");
        }
        if (settings.PluginSources.GroupBy(source => source.Address.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(same => same.Count() > 1) is { } twice)
        {
            throw Errors.Invalid("settings.sameSource", ("address", twice.Key));
        }
        if (settings.ResolverOrder.Count > 1_000 || settings.ResolverOrder.Any(string.IsNullOrWhiteSpace) || settings.ResolverOrder.Distinct(StringComparer.Ordinal).Count() != settings.ResolverOrder.Count)
        {
            throw Errors.Invalid("settings.resolverOrder");
        }
        if (!IsDesignId(settings.Design))
        {
            throw Errors.Invalid("settings.design");
        }
        if (!Enum.IsDefined(settings.WriteMode))
        {
            throw Errors.Invalid("settings.writeMode");
        }
        if (!Enum.IsDefined(settings.Scheme))
        {
            throw Errors.Invalid("settings.scheme");
        }
        if (settings.Language is not null && !IsLanguageTag(settings.Language))
        {
            throw Errors.Invalid("settings.language");
        }

        var before = app.AppSettings.Current;
        var kept = settings with { PluginSources = [.. settings.PluginSources.Select(source => source with { Name = source.Name.Trim(), Address = source.Address.Trim() })] };
        await app.SaveSettingsAsync(kept, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new SettingsChanged { Time = app.Now, Settings = kept });

        // They're the user's now, so Naqel does as they say whether or not the caller still waits
        if (settings.MaxActiveJobs != before.MaxActiveJobs)
        {
            await app.Manager.SetMaxActiveJobsAsync(settings.MaxActiveJobs, CancellationToken.None).ConfigureAwait(false);
        }
        if (settings.MaxActiveJobsPerHost != before.MaxActiveJobsPerHost)
        {
            await app.Manager.SetMaxActiveJobsPerHostAsync(settings.MaxActiveJobsPerHost, CancellationToken.None).ConfigureAwait(false);
        }
        if (settings.MaxBytesPerSecond != before.MaxBytesPerSecond)
        {
            await app.Manager.SetEngineLimitsAsync(new EngineLimits { MaxBytesPerSecond = settings.MaxBytesPerSecond }, CancellationToken.None).ConfigureAwait(false);
        }
        app.Manager.HandsOver = settings.HandOverToEngines;
        app.Manager.Resolvers.Order = kept.ResolverOrder;
        if (app.RefreshEngines())
        {
            app.Events.Publish(new EnginesChanged { Time = app.Now });
        }
        return kept;
    }, cancellationToken);

    private static string KeyOf(DestinationRule rule) => System.Text.Json.JsonSerializer.Serialize(rule with { Enabled = true }, NaqelJson.Options);

    // A design's id, as the UI names its designs' folders: short, and safe in an attribute
    // A language tag as the UI matches it: a language of two or three letters, and optionally a region or script
    internal static bool IsLanguageTag([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? tag) =>
        tag is { Length: >= 2 and <= 35 } && LanguageTag().IsMatch(tag);

    [System.Text.RegularExpressions.GeneratedRegex("^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$", System.Text.RegularExpressions.RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial System.Text.RegularExpressions.Regex LanguageTag();

    internal static bool IsDesignId([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? id) =>
        id is { Length: > 0 and <= 64 } && char.IsAsciiLetterLower(id[0]) && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');
}
