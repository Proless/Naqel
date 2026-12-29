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
        plugins.AddRange(set.Plugins.Select(plugin => From(plugin.Manifest) with
        {
            BuiltIn = plugin.Directory == null,
            Status = PluginStatus.Loaded,
            EntryKinds = plugin.EntryKinds,
            SettingGroups = plugin.SettingGroups,
            Actions = plugin.Actions,
            Pages = [.. plugin.Pages.Where(page => page.Service == null || app.Manager.Accounts.OfService(page.Service).Count > 0)],
            LastFault = plugin.LastFault is { } fault ? new PluginFaultInfo(fault.At, fault.Doing, fault.Reason) : null,
            HasSettings = plugin.SettingDefinitions.Count > 0 || plugin.EntryKinds.Count > 0 || plugin.Actions.Count > 0
        }));
        plugins.AddRange(set.Disabled.Select(manifest => From(manifest) with { Status = PluginStatus.Disabled }));
        plugins.AddRange(set.Failures.Select(failure =>
            (failure.Manifest is { } manifest ? From(manifest) : new PluginInfo(Path.GetFileName(failure.Directory), Path.GetFileName(failure.Directory), ""))
            with
            { Status = PluginStatus.Failed, Problem = failure.Reason, ProblemKey = OtherContract(failure)?.Key, ProblemArguments = OtherContract(failure)?.Arguments }));
        foreach (var change in app.PluginSources.Catalog.Pending)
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
        Task.FromResult<IReadOnlyList<PluginSource>>(app.PluginSources.Bundled is { } bundled ? [bundled, .. app.AppSettings.Current.PluginSources] : app.AppSettings.Current.PluginSources);

    public Task<PluginSearch> SearchAsync(string query = "", CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        var search = await app.PluginSources.Catalog.SearchAsync(query, cancellationToken).ConfigureAwait(false);
        var known = await app.AppSettings.LoadPluginPublishersAsync(cancellationToken).ConfigureAwait(false);
        var installed = (await ListAsync(cancellationToken).ConfigureAwait(false)).Select(plugin => plugin.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new PluginSearch([.. search.Entries.Select(entry => From(entry, known, installed))]) { UnreachableSources = search.Unreachable };
    });

    private PluginPackage From(CatalogEntry entry, IReadOnlySet<string> known, HashSet<string> installed)
    {
        return new PluginPackage(entry.Id, entry.Version, entry.Title)
        {
            Description = entry.Description,
            Authors = entry.Authors,
            Category = entry.Category,
            Source = entry.Source,
            Compatible = entry.Compatible,
            Owners = entry.Owners,
            Verified = entry.Verified,
            Official = entry.Origin.Official,
            NewPublisher = !entry.Origin.Official && !entry.Publishers.Any(known.Contains),
            ReplacesAnother = installed.Contains(entry.Id) && app.PluginSources.Catalog.OriginOf(entry.Id)?.IsSameAs(entry.Origin) != true,
            HomePage = entry.HomePage,
            License = entry.License,
            LicensePage = entry.LicensePage
        };
    }

    public Task<IReadOnlyList<PluginPackage>> GetUpdatesAsync(CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        var updates = new List<PluginPackage>();
        var known = await app.AppSettings.LoadPluginPublishersAsync(cancellationToken).ConfigureAwait(false);
        foreach (var plugin in await ListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (plugin.BuiltIn || plugin.PendingRemoval)
            {
                continue;
            }
            var newest = await app.PluginSources.Catalog.FindUpdateAsync(plugin.Id, plugin.PendingVersion ?? plugin.Version, cancellationToken).ConfigureAwait(false);
            if (newest != null)
            {
                updates.Add(From(newest, known, []));
            }
        }
        return (IReadOnlyList<PluginPackage>)updates;
    });

    // An update replaces a loaded plugin's folder once it's unloaded, and loads the new version; a plugin that's
    // turned off stays off. Files still in use keep the change for the next start, with the plugin as it was meanwhile.
    public Task InstallAsync(string pluginId, string? version = null, string? source = null, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        var loaded = CheckReplaceable(pluginId);
        var installed = await app.PluginSources.Catalog.InstallAsync(pluginId, version, source, cancellationToken).ConfigureAwait(false);
        var known = await app.AppSettings.LoadPluginPublishersAsync(cancellationToken).ConfigureAwait(false);
        if (!installed.Publishers.All(known.Contains))
        {
            await app.AppSettings.SavePluginPublishersAsync(known.Concat(installed.Publishers).ToHashSet(StringComparer.Ordinal), cancellationToken).ConfigureAwait(false);
        }
        await PutInPlaceAsync(installed.Manifest.Id, loaded, cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    public async Task<PluginInfo> InstallFileAsync(Stream content, CancellationToken cancellationToken = default)
    {
        // Received before anything waits for it, as that lasts as long as the user's connection takes
        using var file = await Errors.Guard(async () =>
        {
            ArgumentNullException.ThrowIfNull(content);
            try
            {
                return await app.PluginSources.Catalog.OpenAsync(content, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidDataException ex)
            {
                throw Errors.Invalid("plugins.fileRefused", ("reason", ex.Message));
            }
        }).ConfigureAwait(false);
        var id = file.Manifest.Id;
        await app.ChangeAsync(async () =>
        {
            var loaded = CheckReplaceable(id);
            try
            {
                await app.PluginSources.Catalog.InstallAsync(file, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidDataException ex)
            {
                throw Errors.Invalid("plugins.fileRefused", ("reason", ex.Message));
            }
            await PutInPlaceAsync(id, loaded, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return (await ListAsync(cancellationToken).ConfigureAwait(false)).First(plugin => plugin.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    // The loaded plugin another version is about to replace, or null; refused while it can't be
    private LoadedPlugin? CheckReplaceable(string pluginId)
    {
        CheckNotBuiltIn(pluginId);
        var loaded = app.Host.Find(pluginId);
        if (loaded != null)
        {
            CheckNotInUse(loaded);
        }
        return loaded;
    }

    // Unloads the version before, moves what's staged in its place, and loads it
    private async Task PutInPlaceAsync(string id, LoadedPlugin? loaded, CancellationToken cancellationToken)
    {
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
    }

    public Task RemoveAsync(string pluginId, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        CheckNotBuiltIn(pluginId);
        var loaded = app.Host.Find(pluginId);
        if (loaded != null)
        {
            await UnloadAsync(loaded.Manifest.Id, disable: false, cancellationToken).ConfigureAwait(false);
        }
        app.PluginSources.Catalog.Remove(pluginId);
        if (loaded?.UsesNativeFiles != true)
        {
            PluginCatalog.ApplyPending(app.PluginsDirectory, pluginId);
        }
        app.Host.Forget(pluginId);
        var disabled = await app.AppSettings.LoadDisabledPluginsAsync(cancellationToken).ConfigureAwait(false);
        await app.AppSettings.SaveDisabledPluginsAsync(disabled.Where(id => !id.Equals(pluginId, StringComparison.OrdinalIgnoreCase)), cancellationToken).ConfigureAwait(false);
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
        var disabled = await app.AppSettings.LoadDisabledPluginsAsync(cancellationToken).ConfigureAwait(false);
        await app.AppSettings.SaveDisabledPluginsAsync(disabled.Where(id => !id.Equals(manifest.Id, StringComparison.OrdinalIgnoreCase)), cancellationToken).ConfigureAwait(false);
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
        var disabled = await app.AppSettings.LoadDisabledPluginsAsync(cancellationToken).ConfigureAwait(false);
        await app.AppSettings.SaveDisabledPluginsAsync([.. disabled.Where(known => !known.Equals(id, StringComparison.OrdinalIgnoreCase)), id], cancellationToken).ConfigureAwait(false);
        Changed();
    }, cancellationToken);

    public Task<IReadOnlyList<SettingValue>> GetSettingsAsync(string pluginId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        var plugin = Loaded(pluginId);
        var stored = await app.Database.Settings.GetAllAsync(plugin.Manifest.Id, cancellationToken).ConfigureAwait(false);
        return (IReadOnlyList<SettingValue>)[.. plugin.SettingDefinitions.Select(definition => new SettingValue(definition)
        {
            Value = definition.Kind == SettingKind.Secret ? null : plugin.Settings.GetValue(definition.Key),
            IsSet = stored.ContainsKey(definition.Key)
        })];
    });

    public Task SetSettingsAsync(string pluginId, IReadOnlyDictionary<string, string?> values, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(values);
        var plugin = Loaded(pluginId);
        foreach (var (key, value) in values)
        {
            var definition = plugin.SettingDefinitions.FirstOrDefault(definition => definition.Key == key)
                ?? throw Errors.Invalid("plugins.noSetting", ("id", pluginId), ("key", key));
            SettingRules.Check(definition, value);
        }
        try
        {
            plugin.CheckSettings(plugin.SettingValuesWith(values));
        }
        catch (ArgumentException ex)
        {
            throw Errors.Invalid("plugins.settingsRefused", ("reason", ex.Message));
        }
        await app.Host.SetSettingsAsync(plugin.Manifest.Id, values, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new PluginsChanged { Time = app.Now });
        // One may be how many jobs run at once from the plugin's site, whether or not the caller still waits
        await app.Manager.CheckQueueAsync(CancellationToken.None).ConfigureAwait(false);
    }, cancellationToken);

    public Task<PluginActionResult> RunActionAsync(string pluginId, string action, RunPluginActionRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Settings);
        var plugin = Loaded(pluginId);
        var found = plugin.Actions.FirstOrDefault(known => known.Key == action && known.EntryKind == request.EntryKind)
            ?? throw Errors.NotFound("plugins.noAction", ("id", pluginId), ("action", action));
        IReadOnlyDictionary<string, string> values;
        if (found.EntryKind is { } kindName)
        {
            var kind = plugin.EntryKinds.First(kind => kind.Kind == kindName);
            var kept = request.EntryId is { } entryId ? KeptOf(FindEntry(plugin, entryId)) : null;
            // What's typed is checked as saving would check it, but refused as the action failing, as nothing's saved
            values = EntryValues(plugin, kind, request.Settings, kept, "plugins.actionFailed");
        }
        else
        {
            // What's typed, over what's kept: a secret not typed again stays as it is
            var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var (key, value) in request.Settings)
            {
                var definition = plugin.SettingDefinitions.FirstOrDefault(definition => definition.Key == key)
                    ?? throw Errors.Invalid("plugins.noSetting", ("id", pluginId), ("key", key));
                var given = value.Length == 0 ? null : value;
                SettingRules.Check(definition, given);
                changes[key] = given;
            }
            values = plugin.SettingValuesWith(changes);
            try
            {
                plugin.CheckSettings(values);
            }
            catch (ArgumentException ex)
            {
                throw Errors.Invalid("plugins.actionFailed", ("reason", ex.Message));
            }
        }
        try
        {
            return new PluginActionResult(await plugin.RunActionAsync(found, values, cancellationToken).ConfigureAwait(false));
        }
        catch (ArgumentException ex)
        {
            throw Errors.Invalid("plugins.actionFailed", ("reason", ex.Message));
        }
#pragma warning disable CA1031 // Whatever a plugin's action throws, the user is told why it failed
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            throw ErrorMessages.Create(NaqelErrorCode.Failed, "plugins.actionFailed", ("reason", ex.Message));
        }
    });

    public Task<PageResponse> ShowPageAsync(string pluginId, string page, PageRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Values);
        ArgumentNullException.ThrowIfNull(request.Rows);
        var plugin = Loaded(pluginId);
        if (!plugin.Pages.Any(known => known.Key == page))
        {
            throw Errors.NotFound("plugins.noPage", ("id", pluginId), ("page", page));
        }
        try
        {
            return await plugin.ShowPageAsync(page, request, cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            throw Errors.Invalid("plugins.pageFailed", ("reason", ex.Message));
        }
#pragma warning disable CA1031 // Whatever a plugin's page throws, the user is told why it failed
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            throw ErrorMessages.Create(NaqelErrorCode.Failed, "plugins.pageFailed", ("reason", ex.Message));
        }
    });

    public Task<IReadOnlyList<PluginEntryInfo>> ListEntriesAsync(string pluginId, CancellationToken cancellationToken = default) => Errors.Guard(() =>
        Task.FromResult<IReadOnlyList<PluginEntryInfo>>([.. Loaded(pluginId).StoredEntries.Select(ToInfo)]));

    public Task<PluginEntryInfo> AddEntryAsync(string pluginId, AddPluginEntryRequest request, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        var plugin = Loaded(pluginId);
        var kind = plugin.EntryKinds.FirstOrDefault(kind => kind.Kind == request.Kind)
            ?? throw Errors.Invalid("plugins.noEntryKind", ("id", pluginId), ("kind", request.Kind));
        var entry = Entry(plugin, Guid.NewGuid().ToString("N"), kind, request.Name, request.Settings, kept: null);
        await app.Host.SaveEntryAsync(plugin.Manifest.Id, entry, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new PluginsChanged { Time = app.Now });
        return ToInfo(entry);
    }, cancellationToken);

    public Task<PluginEntryInfo> UpdateEntryAsync(string pluginId, string entryId, UpdatePluginEntryRequest request, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        var plugin = Loaded(pluginId);
        var known = FindEntry(plugin, entryId);
        var kind = plugin.EntryKinds.First(kind => kind.Kind == known.Kind);
        var entry = Entry(plugin, known.Id, kind, request.Name, request.Settings, kept: KeptOf(known));
        await app.Host.SaveEntryAsync(plugin.Manifest.Id, entry, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new PluginsChanged { Time = app.Now });
        return ToInfo(entry);
    }, cancellationToken);

    public Task RemoveEntryAsync(string pluginId, string entryId, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        var plugin = Loaded(pluginId);
        var known = FindEntry(plugin, entryId);
        await app.Host.RemoveEntryAsync(plugin.Manifest.Id, known.Id, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new PluginsChanged { Time = app.Now });
    }, cancellationToken);

    private static KeptSettings KeptOf(StoredPluginEntry entry) => new(entry.Settings, entry.Secrets);

    private static StoredPluginEntry FindEntry(LoadedPlugin plugin, string entryId) =>
        plugin.StoredEntries.FirstOrDefault(entry => entry.Id == entryId)
        ?? throw Errors.NotFound("plugins.noEntry", ("id", plugin.Manifest.Id), ("entry", entryId));

    // What the user gave, checked, by the plugin too, with the defaults and without what doesn't apply; a secret not
    // given keeps its value, and one given as empty, as any other value, is none
    private static StoredPluginEntry Entry(LoadedPlugin plugin, string id, EntryKind kind, string name, IReadOnlyDictionary<string, string> given, KeptSettings? kept)
    {
        ArgumentNullException.ThrowIfNull(given);
        name = (name ?? "").Trim();
        if (name.Length == 0)
        {
            throw Errors.Invalid("plugins.entryName");
        }
        var (settings, secrets) = SettingRules.Split(kind.Settings, EntryValues(plugin, kind, given, kept, "plugins.entryRefused"));
        return new StoredPluginEntry(id, kind.Kind, name) { Settings = settings, Secrets = secrets };
    }

    // An entry's values as given, checked, by the plugin too, with the defaults and without what doesn't apply; a secret
    // not given keeps its value, and one given as empty, as any other value, is none; the plugin's refusal is worded by
    // the message refused names
    private static Dictionary<string, string> EntryValues(LoadedPlugin plugin, EntryKind kind, IReadOnlyDictionary<string, string> given, KeptSettings? kept,
        string refused)
    {
        var values = SettingRules.WithKeptSecrets(kind.Settings, given, kept);
        SettingRules.CheckAll(kind.Settings, values);
        var resolved = SettingValues.Resolve(kind.Settings, values);
        try
        {
            plugin.CheckEntry(kind.Kind, resolved);
        }
        catch (ArgumentException ex)
        {
            throw Errors.Invalid(refused, ("reason", ex.Message));
        }
        return resolved;
    }

    private static PluginEntryInfo ToInfo(StoredPluginEntry entry) => new(entry.Id, entry.Kind, entry.Name)
    {
        Settings = entry.Settings,
        Secrets = [.. entry.Secrets.Where(secret => secret.Value.Length > 0).Select(secret => secret.Key)]
    };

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
        return ErrorMessages.Create(NaqelErrorCode.InvalidState, "plugins.inUse", ("name", name), ("count", jobs.Count), ("links", Errors.FirstFew(jobs, job => job.Reference.OriginalString)));
    }

    // The plugins changed, and with them maybe the storage kinds the locations use, and the engines
    private void Changed()
    {
        app.Events.Publish(new PluginsChanged { Time = app.Now });
        if (app.LocationRegistry.Refresh())
        {
            app.Events.Publish(new LocationsChanged { Time = app.Now });
        }
        if (app.RefreshEngines())
        {
            app.Events.Publish(new EnginesChanged { Time = app.Now });
        }
    }

    private LoadedPlugin Loaded(string pluginId) =>
        app.PluginSet.Plugins.FirstOrDefault(plugin => plugin.Manifest.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase)) ?? throw Errors.NotFound("plugins.notLoaded", ("id", pluginId));

    private void CheckNotBuiltIn(string pluginId)
    {
        if (app.PluginSet.Plugins.Any(plugin => plugin.Manifest.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase) && plugin.Directory == null))
        {
            throw Errors.Invalid("plugins.builtIn", ("id", pluginId));
        }
    }

    // A plugin built for other contracts, which the UIs word themselves; other problems are the plugin's own words
    private static (string Key, IReadOnlyDictionary<string, string> Arguments)? OtherContract(PluginFailure failure) =>
        failure.Manifest is { } manifest && !PluginContract.Supports(manifest.AbstractionsVersion)
            ? ("plugins.otherContract", new Dictionary<string, string>
            {
                ["built"] = manifest.AbstractionsVersion,
                ["current"] = PluginContract.Version.ToString(3),
            })
            : null;

    private PluginInfo From(PluginManifest manifest)
    {
        var origin = app.PluginSources.Catalog.OriginOf(manifest.Id);
        return new PluginInfo(manifest.Id, manifest.Name, manifest.Version)
        {
            Description = manifest.Description,
            Authors = manifest.Authors,
            Category = manifest.Category,
            Official = origin?.Official == true,
            Local = origin?.Local == true,
            HomePage = HomePageOf(manifest.HomePage),
            License = manifest.License
        };
    }

    // Only a page on the web: whoever made the plugin wrote it, and the UIs open it
    private static Uri? HomePageOf(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var page) && page.Scheme is "https" or "http" ? page : null;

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
