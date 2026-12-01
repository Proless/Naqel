using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed class PluginOperations(NaqelApp app) : IPluginOperations
{
    public Task<IReadOnlyList<PluginInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        var set = app.PluginSet;
        var plugins = new List<PluginInfo>();
        plugins.AddRange(set.Plugins.Select(plugin => From(plugin.Manifest) with { BuiltIn = plugin.Directory == null, Status = PluginStatus.Loaded }));
        plugins.AddRange(set.Failures.Select(failure =>
            (failure.Manifest is { } manifest ? From(manifest) : new PluginInfo(Path.GetFileName(failure.Directory), Path.GetFileName(failure.Directory), ""))
            with { Status = PluginStatus.Failed, Problem = failure.Reason }));
        foreach (var change in app.Catalog.Pending)
        {
            var index = plugins.FindIndex(plugin => plugin.Id == change.Id);
            if (index >= 0)
            {
                plugins[index] = plugins[index] with { PendingVersion = change.Version, PendingRemoval = change.IsRemoval };
            }
            else if (!change.IsRemoval)
            {
                plugins.Add(new PluginInfo(change.Id, change.Id, "") { Status = PluginStatus.Pending, PendingVersion = change.Version });
            }
        }
        return Task.FromResult<IReadOnlyList<PluginInfo>>(plugins);
    }

    public Task<IReadOnlyList<PluginPackage>> SearchAsync(string query = "", CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        var entries = await app.Catalog.SearchAsync(query, cancellationToken).ConfigureAwait(false);
        return (IReadOnlyList<PluginPackage>)[.. entries.Select(entry => new PluginPackage(entry.Id, entry.Version, entry.Title)
        {
            Description = entry.Description,
            Authors = entry.Authors,
            Source = entry.Source,
            Compatible = entry.Compatible
        })];
    });

    public Task InstallAsync(string pluginId, string? version = null, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        CheckNotBuiltIn(pluginId);
        await app.Catalog.InstallAsync(pluginId, version, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new PluginsChanged { Time = app.Now });
    }, cancellationToken);

    public Task RemoveAsync(string pluginId, CancellationToken cancellationToken = default) => app.ChangeAsync(() =>
    {
        CheckNotBuiltIn(pluginId);
        app.Catalog.Remove(pluginId);
        app.Events.Publish(new PluginsChanged { Time = app.Now });
        return Task.CompletedTask;
    }, cancellationToken);

    public Task<IReadOnlyList<SettingValue>> GetSettingsAsync(string pluginId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        var plugin = Loaded(pluginId);
        var stored = await app.Database.Settings.GetAllAsync(pluginId, cancellationToken).ConfigureAwait(false);
        return (IReadOnlyList<SettingValue>)[.. plugin.SettingDefinitions.Select(definition => new SettingValue(definition)
        {
            Value = definition.Kind == SettingKind.Secret ? null : plugin.Settings.GetValue(definition.Key),
            IsSet = stored.ContainsKey(definition.Key)
        })];
    });

    public Task SetSettingAsync(string pluginId, string key, string? value, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        var plugin = Loaded(pluginId);
        var definition = plugin.SettingDefinitions.FirstOrDefault(definition => definition.Key == key)
            ?? throw Errors.Invalid($"The plugin {pluginId} has no setting {key}");
        SettingRules.Check(definition, value);
        await app.Host.SetSettingAsync(pluginId, key, value, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new PluginsChanged { Time = app.Now });
    }, cancellationToken);

    private LoadedPlugin Loaded(string pluginId) =>
        app.PluginSet.Plugins.FirstOrDefault(plugin => plugin.Manifest.Id == pluginId) ?? throw Errors.NotFound($"The plugin {pluginId} isn't loaded");

    private void CheckNotBuiltIn(string pluginId)
    {
        if (app.PluginSet.Plugins.Any(plugin => plugin.Manifest.Id == pluginId && plugin.Directory == null))
        {
            throw Errors.Invalid($"{pluginId} is built into Naqel");
        }
    }

    private static PluginInfo From(PluginManifest manifest) => new(manifest.Id, manifest.Name, manifest.Version)
    {
        Description = manifest.Description,
        Authors = manifest.Authors
    };
}
