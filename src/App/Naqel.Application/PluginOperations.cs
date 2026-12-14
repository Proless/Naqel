using System.Globalization;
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
        plugins.AddRange(set.Disabled.Select(manifest => From(manifest) with { Status = PluginStatus.Disabled }));
        plugins.AddRange(set.Failures.Select(failure =>
            (failure.Manifest is { } manifest ? From(manifest) : new PluginInfo(Path.GetFileName(failure.Directory), Path.GetFileName(failure.Directory), ""))
            with { Status = PluginStatus.Failed, Problem = failure.Reason, ProblemKey = OtherContract(failure)?.Key, ProblemArguments = OtherContract(failure)?.Arguments }));
        foreach (var change in app.Catalog.Pending)
        {
            var index = plugins.FindIndex(plugin => plugin.Id.Equals(change.Id, StringComparison.OrdinalIgnoreCase));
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

    public Task<IReadOnlyList<PluginSource>> ListSourcesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PluginSource>>(app.BundledSource is { } bundled ? [bundled, .. app.CurrentSettings.PluginSources] : app.CurrentSettings.PluginSources);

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

    public Task<IReadOnlyList<PluginPackage>> GetUpdatesAsync(CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        var updates = new List<PluginPackage>();
        foreach (var plugin in await ListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (plugin.BuiltIn || plugin.PendingRemoval)
            {
                continue;
            }
            var newest = await app.Catalog.FindUpdateAsync(plugin.Id, plugin.PendingVersion ?? plugin.Version, cancellationToken).ConfigureAwait(false);
            if (newest != null)
            {
                updates.Add(new PluginPackage(newest.Id, newest.Version, newest.Title)
                {
                    Description = newest.Description,
                    Authors = newest.Authors,
                    Source = newest.Source,
                    Compatible = true
                });
            }
        }
        return (IReadOnlyList<PluginPackage>)updates;
    });

    // An update replaces a loaded plugin's folder once it's unloaded, and loads the new version; a plugin that's
    // turned off stays off. Files still in use keep the change for the next start, with the plugin as it was meanwhile.
    public Task InstallAsync(string pluginId, string? version = null, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        CheckNotBuiltIn(pluginId);
        var loaded = app.Host.Find(pluginId);
        if (loaded != null)
        {
            CheckNotInUse(loaded);
        }
        var manifest = await app.Catalog.InstallAsync(pluginId, version, cancellationToken).ConfigureAwait(false);
        var id = manifest.Id;
        var disabled = app.PluginSet.Disabled.Any(plugin => plugin.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (loaded != null)
        {
            await UnloadAsync(loaded.Manifest.Id, disable: false, cancellationToken).ConfigureAwait(false);
        }
        var applied = loaded?.UsesNativeFiles != true && PluginCatalog.ApplyPending(app.PluginsDirectory, id);
        if (disabled)
        {
            app.Host.Forget(id);
            app.Host.Disable(id);
        }
        else if (applied || loaded != null)
        {
            await app.Runtime.LoadAsync(id, cancellationToken).ConfigureAwait(false);
        }
        Changed();
    }, cancellationToken);

    public Task RemoveAsync(string pluginId, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        CheckNotBuiltIn(pluginId);
        var loaded = app.Host.Find(pluginId);
        if (loaded != null)
        {
            await UnloadAsync(loaded.Manifest.Id, disable: false, cancellationToken).ConfigureAwait(false);
        }
        app.Catalog.Remove(pluginId);
        if (loaded?.UsesNativeFiles != true)
        {
            PluginCatalog.ApplyPending(app.PluginsDirectory, pluginId);
        }
        app.Host.Forget(pluginId);
        var disabled = await app.LoadDisabledAsync(cancellationToken).ConfigureAwait(false);
        await app.SaveDisabledAsync(disabled.Where(id => !id.Equals(pluginId, StringComparison.OrdinalIgnoreCase)), cancellationToken).ConfigureAwait(false);
        Changed();
    }, cancellationToken);

    public Task EnableAsync(string pluginId, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        if (app.Host.Find(pluginId) != null)
        {
            return;
        }
        var manifest = app.PluginSet.Disabled.FirstOrDefault(plugin => plugin.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase))
            ?? throw Errors.NotFound("plugins.notTurnedOff", ("id", pluginId));
        var disabled = await app.LoadDisabledAsync(cancellationToken).ConfigureAwait(false);
        await app.SaveDisabledAsync(disabled.Where(id => !id.Equals(manifest.Id, StringComparison.OrdinalIgnoreCase)), cancellationToken).ConfigureAwait(false);
        await app.Runtime.LoadAsync(manifest.Id, cancellationToken).ConfigureAwait(false);
        Changed();
    }, cancellationToken);

    public Task DisableAsync(string pluginId, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        CheckNotBuiltIn(pluginId);
        var set = app.PluginSet;
        if (set.Disabled.Any(plugin => plugin.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }
        string id;
        if (app.Host.Find(pluginId) is { } loaded)
        {
            id = loaded.Manifest.Id;
            await UnloadAsync(id, disable: true, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // One that failed to load is turned off too, so it stops trying
            id = set.Failures.FirstOrDefault(failure => failure.Manifest?.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase) == true)?.Manifest!.Id
                ?? throw Errors.NotFound("plugins.notInstalled", ("id", pluginId));
            app.Host.Disable(id);
        }
        var disabled = await app.LoadDisabledAsync(cancellationToken).ConfigureAwait(false);
        await app.SaveDisabledAsync([.. disabled.Where(known => !known.Equals(id, StringComparison.OrdinalIgnoreCase)), id], cancellationToken).ConfigureAwait(false);
        Changed();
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
            ?? throw Errors.Invalid("plugins.noSetting", ("id", pluginId), ("key", key));
        SettingRules.Check(definition, value);
        await app.Host.SetSettingAsync(pluginId, key, value, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new PluginsChanged { Time = app.Now });
    }, cancellationToken);

    private async Task UnloadAsync(string id, bool disable, CancellationToken cancellationToken)
    {
        try
        {
            await app.Runtime.UnloadAsync(id, disable, cancellationToken).ConfigureAwait(false);
        }
        catch (PluginInUseException ex)
        {
            throw InUse(app.Host.Find(id)?.Manifest.Name ?? id, ex.Jobs);
        }
    }

    private void CheckNotInUse(LoadedPlugin plugin)
    {
        var jobs = app.Runtime.JobsUsing(plugin.Manifest.Id);
        if (jobs.Count > 0)
        {
            throw InUse(plugin.Manifest.Name, jobs);
        }
    }

    private static NaqelException InUse(string name, IReadOnlyList<JobInfo> jobs)
    {
        // The first few links, and an ellipsis for any more
        var links = string.Join(", ", jobs.Take(3).Select(job => job.Reference.OriginalString)) + (jobs.Count > 3 ? ", …" : "");
        return ErrorMessages.Create(NaqelErrorCode.InvalidState, "plugins.inUse", ("name", name), ("count", jobs.Count), ("links", links));
    }

    // The plugins changed, and with them maybe the storage kinds the locations use, and the engines
    private void Changed()
    {
        app.Events.Publish(new PluginsChanged { Time = app.Now });
        if (app.RefreshLocations())
        {
            app.Events.Publish(new LocationsChanged { Time = app.Now });
        }
        if (app.RefreshEngines())
        {
            app.Events.Publish(new EnginesChanged { Time = app.Now });
        }
    }

    private LoadedPlugin Loaded(string pluginId) =>
        app.PluginSet.Plugins.FirstOrDefault(plugin => plugin.Manifest.Id == pluginId) ?? throw Errors.NotFound("plugins.notLoaded", ("id", pluginId));

    private void CheckNotBuiltIn(string pluginId)
    {
        if (app.PluginSet.Plugins.Any(plugin => plugin.Manifest.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase) && plugin.Directory == null))
        {
            throw Errors.Invalid("plugins.builtIn", ("id", pluginId));
        }
    }

    // A plugin built for other contracts, which the UIs word themselves; other problems are the plugin's own words
    private static (string Key, IReadOnlyDictionary<string, string> Arguments)? OtherContract(PluginFailure failure) =>
        failure.Manifest is { } manifest && manifest.Contract != PluginContract.Version
            ? ("plugins.otherContract", new Dictionary<string, string>
            {
                ["built"] = manifest.Contract.ToString(CultureInfo.InvariantCulture),
                ["current"] = PluginContract.Version.ToString(CultureInfo.InvariantCulture),
            })
            : null;

    private static PluginInfo From(PluginManifest manifest) => new(manifest.Id, manifest.Name, manifest.Version)
    {
        Description = manifest.Description,
        Authors = manifest.Authors
    };

    public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> GetTranslationsAsync(string language, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(language);
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> translations = app.PluginSet.Plugins
            .Select(plugin => (plugin.Manifest.Id, Messages: plugin.Translations.ForLanguage(language)))
            .Where(plugin => plugin.Messages.Count > 0)
            .ToDictionary(plugin => plugin.Id, plugin => plugin.Messages, StringComparer.Ordinal);
        return Task.FromResult(translations);
    }
}
