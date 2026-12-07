using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed class SettingsOperations(NaqelApp app) : ISettingsOperations
{
    public Task<NaqelSettings> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(app.CurrentSettings);

    public Task<NaqelSettings> SetAsync(NaqelSettings settings, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.MaxActiveJobs <= 0)
        {
            throw Errors.Invalid("At least one job needs to be able to run");
        }
        if (settings.ConnectionsPerJob <= 0)
        {
            throw Errors.Invalid("A job needs at least one connection");
        }
        if (settings.MaxBytesPerSecond < 0)
        {
            throw Errors.Invalid("A limit can't be negative");
        }
        if (settings.DefaultDestination is { } destination)
        {
            ((JobOperations)app.Jobs).CheckDestination(destination);
        }
        if (settings.PluginSources.Any(string.IsNullOrWhiteSpace))
        {
            throw Errors.Invalid("A plugin source can't be empty");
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
}
