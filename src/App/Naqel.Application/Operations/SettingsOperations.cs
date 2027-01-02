using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed partial class SettingsOperations(NaqelApp app) : ISettingsOperations
{
    public Task<NaqelSettings> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(SettingsPasswords.Hide(app.AppSettings.Current));

    public Task<NaqelSettings> SetAsync(NaqelSettings settings, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings = SettingsPasswords.Restore(settings, app.AppSettings.Current);
        if (settings.MaxActiveTransfers <= 0)
        {
            throw Errors.Invalid("settings.maxActiveTransfers");
        }
        if (settings.MaxActiveTransfersPerHost < 0 || settings.MaxBytesPerSecond < 0 || settings.WorkFolderLimit < 0)
        {
            throw Errors.Invalid("settings.negativeLimit");
        }
        if (settings.ConnectionsPerTransfer <= 0)
        {
            throw Errors.Invalid("settings.connections");
        }
        if (settings.DefaultDestination is { } destination)
        {
            app.Destinations.Check(destination);
        }
        // A rule kept already stays as it is, also once its location is gone, so other settings can still be changed
        var known = app.AppSettings.Current.Rules.Select(SettingsPasswords.KeyOf).ToHashSet(StringComparer.Ordinal);
        settings = settings with { Rules = [.. settings.Rules.Select(rule => known.Contains(SettingsPasswords.KeyOf(rule)) ? rule : app.Rules.Checked(rule))] };
        if (settings.PluginSources.Any(source => string.IsNullOrWhiteSpace(source.Address)))
        {
            throw Errors.Invalid("settings.emptySource");
        }
        if (settings.PluginSources.Any(source => string.IsNullOrWhiteSpace(source.Name)))
        {
            throw Errors.Invalid("settings.unnamedSource");
        }
        if (settings.PluginSources.GroupBy(source => source.Address.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(same => same.Count() > 1) is { } twice)
        {
            throw Errors.Invalid("settings.sameSource", ("address", LinkPasswords.Without(twice.Key)));
        }
        if (settings.ResolverOrder.Count > 1_000 || settings.ResolverOrder.Any(string.IsNullOrWhiteSpace) || settings.ResolverOrder.Distinct(StringComparer.Ordinal).Count() != settings.ResolverOrder.Count)
        {
            throw Errors.Invalid("settings.resolverOrder");
        }
        if (!Enum.IsDefined(settings.WriteMode))
        {
            throw Errors.Invalid("settings.writeMode");
        }
        if (!Enum.IsDefined(settings.Scheme))
        {
            throw Errors.Invalid("settings.scheme");
        }
        settings = settings with { UserAgent = string.IsNullOrWhiteSpace(settings.UserAgent) ? null : settings.UserAgent.Trim() };
        if (settings.UserAgent != null && !AppHttp.IsUserAgent(settings.UserAgent))
        {
            throw Errors.Invalid("settings.userAgent");
        }
        if (settings.WorkFolderUse is { } use && !Enum.IsDefined(use))
        {
            throw Errors.Invalid("settings.workFolderUse");
        }
        if (settings.Language is not null && !IsLanguageTag(settings.Language))
        {
            throw Errors.Invalid("settings.language");
        }

        var before = app.AppSettings.Current;
        settings = settings with { WorkFolder = settings.WorkFolder == null ? null : AppWorkFolder.Checked(settings.WorkFolder) };
        if (settings.WorkFolder is { } workFolder && workFolder != before.WorkFolder)
        {
            // Only one that works is kept; one kept already may be gone for now, and other settings can still be changed
            await app.WorkFolder.TestAsync(workFolder, cancellationToken).ConfigureAwait(false);
        }
        var kept = settings with { PluginSources = [.. settings.PluginSources.Select(source => source with { Name = source.Name.Trim(), Address = source.Address.Trim() })] };
        await app.SaveSettingsAsync(kept, cancellationToken).ConfigureAwait(false);
        var shown = SettingsPasswords.Hide(kept);
        app.Events.Publish(new SettingsChanged { Time = app.Now, Settings = shown });

        // They're the user's now, so Naqel does as they say whether or not the caller still waits
        if (settings.MaxActiveTransfers != before.MaxActiveTransfers)
        {
            await app.Manager.SetMaxActiveTransfersAsync(settings.MaxActiveTransfers, CancellationToken.None).ConfigureAwait(false);
        }
        if (settings.MaxActiveTransfersPerHost != before.MaxActiveTransfersPerHost)
        {
            await app.Manager.SetMaxActiveTransfersPerHostAsync(settings.MaxActiveTransfersPerHost, CancellationToken.None).ConfigureAwait(false);
        }
        if (settings.MaxBytesPerSecond != before.MaxBytesPerSecond)
        {
            await app.Manager.SetEngineLimitsAsync(new EngineLimits { MaxBytesPerSecond = settings.MaxBytesPerSecond }, CancellationToken.None).ConfigureAwait(false);
        }
        if (settings.WorkFolder != before.WorkFolder || settings.WorkFolderLimit != before.WorkFolderLimit)
        {
            await app.WorkFolder.ApplyAsync(app.Manager, CancellationToken.None).ConfigureAwait(false);
        }
        app.Manager.StartFollowUps = settings.StartFollowUps;
        app.Manager.CheckSavedFiles = settings.CheckSavedFiles;
        app.Manager.PrefersWorkFolder = app.WorkFolder.IsPreferred;
        app.Manager.Resolvers.Order = kept.ResolverOrder;
        if (app.RefreshEngines())
        {
            app.Events.Publish(new EnginesChanged { Time = app.Now });
        }
        return shown;
    }, cancellationToken);

    public Task<WorkFolderInfo> GetWorkFolderAsync(CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.WorkFolder.DescribeAsync(app.Manager, cancellationToken));

    public Task<LocationDetails> TestWorkFolderAsync(string path, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.WorkFolder.TestAsync(path, cancellationToken));

    public Task<LocationDetails> UseWorkFolderWithoutMountAsync(string path, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        var details = await app.WorkFolder.UseWithoutMountAsync(path, cancellationToken).ConfigureAwait(false);
        await app.Manager.CheckQueueAsync(cancellationToken).ConfigureAwait(false);
        return details;
    });

    // A language tag as the UI matches it: a language of two or three letters, and optionally a region or script
    internal static bool IsLanguageTag([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? tag) =>
        tag is { Length: >= 2 and <= 35 } && LanguageTag().IsMatch(tag);

    [System.Text.RegularExpressions.GeneratedRegex("^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$", System.Text.RegularExpressions.RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial System.Text.RegularExpressions.Regex LanguageTag();
}
