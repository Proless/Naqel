using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed partial class SettingsOperations(NaqelApp app) : ISettingsOperations
{
    public Task<NaqelSettings> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(app.CurrentSettings);

    public Task<NaqelSettings> SetAsync(NaqelSettings settings, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.MaxActiveJobs <= 0)
        {
            throw Errors.Invalid("settings.maxActiveJobs");
        }
        if (settings.ConnectionsPerJob <= 0)
        {
            throw Errors.Invalid("settings.connections");
        }
        if (settings.MaxBytesPerSecond < 0)
        {
            throw Errors.Invalid("settings.negativeLimit");
        }
        if (settings.DefaultDestination is { } destination)
        {
            ((JobOperations)app.Jobs).CheckDestination(destination);
        }
        if (settings.PluginSources.Any(string.IsNullOrWhiteSpace))
        {
            throw Errors.Invalid("settings.emptySource");
        }
        if (!IsDesignId(settings.Design))
        {
            throw Errors.Invalid("settings.design");
        }
        if (!Enum.IsDefined(settings.Scheme))
        {
            throw Errors.Invalid("settings.scheme");
        }
        if (settings.Language is not null && !IsLanguageTag(settings.Language))
        {
            throw Errors.Invalid("settings.language");
        }

        var before = app.CurrentSettings;
        if (settings.MaxActiveJobs != before.MaxActiveJobs)
        {
            await app.Manager.SetMaxActiveJobsAsync(settings.MaxActiveJobs, cancellationToken).ConfigureAwait(false);
        }
        if (settings.MaxBytesPerSecond != before.MaxBytesPerSecond)
        {
            await app.Manager.SetEngineLimitsAsync(new EngineLimits { MaxBytesPerSecond = settings.MaxBytesPerSecond }, cancellationToken).ConfigureAwait(false);
        }
        app.Manager.HandsOver = settings.HandOverToEngines;
        var kept = settings with { PluginSources = [.. settings.PluginSources] };
        await app.SaveSettingsAsync(kept, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new SettingsChanged { Time = app.Now, Settings = kept });
        return kept;
    }, cancellationToken);

    // A design's id, as the UI names its designs' folders: short, and safe in an attribute
    // A language tag as the UI matches it: a language of two or three letters, and optionally a region or script
    internal static bool IsLanguageTag([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? tag) =>
        tag is { Length: >= 2 and <= 35 } && LanguageTag().IsMatch(tag);

    [System.Text.RegularExpressions.GeneratedRegex("^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$", System.Text.RegularExpressions.RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial System.Text.RegularExpressions.Regex LanguageTag();

    internal static bool IsDesignId([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? id) =>
        id is { Length: > 0 and <= 64 } && char.IsAsciiLetterLower(id[0]) && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');
}
