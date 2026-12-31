using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Loads the plugins installed in a folder, each in a load context of its own, and collects what they register,
/// together with what the host builds in, in the order Naqel uses them. Plugins load and unload while Naqel runs.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Each plugin has a folder of its own, named by its id, with its <see cref="PluginManifest.FileName"/> and its
/// assemblies. Whether it fits is found out first (<see cref="PluginFit"/>), from its manifest and what its assemblies use:
/// of one that doesn't, no code runs.</item>
/// <item>A plugin that can't load, fails to register or doesn't end doing so is left out, with a
/// <see cref="PluginFailure"/> saying why; the others load.</item>
/// <item>A plugin's assemblies are read into memory, so its folder can change while it's loaded, and its context
/// unloads once nothing refers to its objects any more. <see cref="Current"/> is what's loaded now.</item>
/// <item>Plugins the user turned off stay installed but don't load, until turned on.</item>
/// </list>
/// </remarks>
public sealed class PluginHost : IAsyncDisposable
{
    private static readonly JsonSerializerOptions ManifestJson = new() { PropertyNameCaseInsensitive = true };

    private readonly PluginHostOptions _options;
    private readonly List<(PluginManifest Manifest, Action<IPluginRegistry> Register)> _builtIn = [];
    private volatile IAccounts? _accounts;
    private volatile Func<string, NewTransfer, CancellationToken, Task<TransferInfo>>? _addTransfer;
    private volatile Func<IReadOnlyList<TransferInfo>>? _allTransfers;
    private readonly Dictionary<string, PluginSettings> _settings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PluginEntries> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();
    private readonly List<LoadedPlugin> _plugins = [];
    private readonly List<PluginFailure> _failures = [];
    private readonly HashSet<string> _disabled = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PluginManifest> _disabledManifests = [];
    private PluginSet _current = PluginSet.Empty;

    /// <summary>
    /// A host for the plugins in <see cref="PluginHostOptions.PluginsDirectory"/>.
    /// </summary>
    public PluginHost(PluginHostOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// What's loaded now.
    /// </summary>
    public PluginSet Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    /// <summary>
    /// The plugin whose code made <paramref name="value"/>'s type, or <c>null</c> for Naqel's own types and those it
    /// shares with plugins.
    /// </summary>
    public static string? OwnerOf(object? value) =>
        value != null && AssemblyLoadContext.GetLoadContext(value.GetType().Assembly) is PluginLoadContext context ? context.PluginId : null;

    /// <summary>
    /// Adds what the host builds in, such as file resolvers or its storage locations, so it's ordered with what plugins
    /// bring. It registers before the installed plugins.
    /// </summary>
    /// <param name="id">A name for it, such as <c>naqel.builtin</c></param>
    /// <param name="register">Registers it</param>
    public void AddBuiltIn(string id, Action<IPluginRegistry> register)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(register);
        _builtIn.Add((new PluginManifest { Id = id, Name = id, Version = "", ApiVersion = PluginContract.Version.ToString(3) }, register));
    }

    /// <summary>
    /// Gives the plugins the user's accounts, once the manager that keeps them exists: each plugin those of the services it
    /// signs in to. Until then, a plugin that asks for an account while it registers gets none.
    /// </summary>
    public void Bind(IAccounts accounts) => _accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));

    /// <summary>
    /// Gives the plugins the transfers (<see cref="IPluginContext.Transfers"/>), once there's a manager of them: those there are from
    /// <paramref name="all"/>, and theirs added through <paramref name="add"/>, which gets the plugin's id and the transfer. Until
    /// then, there are none, and a plugin that adds one is refused.
    /// </summary>
    public void Bind(Func<IReadOnlyList<TransferInfo>> all, Func<string, NewTransfer, CancellationToken, Task<TransferInfo>> add)
    {
        _allTransfers = all ?? throw new ArgumentNullException(nameof(all));
        _addTransfer = add ?? throw new ArgumentNullException(nameof(add));
    }

    /// <summary>
    /// Loads the installed plugins and what the host built in, once, as Naqel starts.
    /// </summary>
    public Task<PluginSet> LoadAsync(CancellationToken cancellationToken = default) => LoadAsync([], cancellationToken: cancellationToken);

    /// <summary>
    /// Loads the installed plugins, except those turned off, and what the host built in, once, as Naqel starts.
    /// </summary>
    /// <param name="disabled">The ids of the plugins the user turned off</param>
    /// <param name="leaveOut">Which of the others not to load this time, as Naqel couldn't start with them, if any; they're
    /// listed as failed, and load once the user turns them on again</param>
    /// <param name="cancellationToken">Stops loading</param>
    public async Task<PluginSet> LoadAsync(IEnumerable<string> disabled, Func<PluginManifest, bool>? leaveOut = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(disabled);
        lock (_lock)
        {
            _disabled.UnionWith(disabled);
        }
        foreach (var (manifest, register) in _builtIn)
        {
            var (settings, entries) = await SettingsOfAsync(manifest.Id, cancellationToken).ConfigureAwait(false);
            var registry = new PluginSet.Registry(settings, entries);
            register(registry);
            Add(new LoadedPlugin(manifest, directory: null, PluginTranslations.None, settings, entries, registry.Registrations, context: null, instance: null));
        }

        if (Directory.Exists(_options.PluginsDirectory))
        {
            // Before anything loads, while no plugin's files are in use
            PluginCatalog.ApplyPending(_options.PluginsDirectory);
            foreach (var directory in Directory.GetDirectories(_options.PluginsDirectory).Order(StringComparer.Ordinal))
            {
                // Folders starting with a dot belong to the catalog, such as plugins waiting to be installed
                if (!Path.GetFileName(directory).StartsWith('.'))
                {
                    await LoadPluginAsync(directory, leaveOut, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        return Current;
    }

    /// <summary>
    /// Loads the installed plugin <paramref name="id"/> while Naqel runs, turning it on if it was turned off.
    /// </summary>
    /// <returns>The plugin, or <c>null</c> when it didn't load; <see cref="Current"/> then says why</returns>
    /// <exception cref="InvalidOperationException">It's loaded already</exception>
    public async Task<LoadedPlugin?> LoadAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        if (Find(id) != null)
        {
            throw new InvalidOperationException($"The plugin {id} is loaded already");
        }
        lock (_lock)
        {
            _disabled.Remove(id);
        }
        return await LoadPluginAsync(Path.Combine(_options.PluginsDirectory, id), leaveOut: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Unloads a plugin while Naqel runs: it leaves <see cref="Current"/> at once, and its load context unloads once
    /// nothing refers to its objects any more. The caller first stops using what it registered, and ends its
    /// <see cref="LoadedPlugin.Life"/>.
    /// </summary>
    /// <param name="id">The plugin's id</param>
    /// <param name="disable">Whether the user turned it off, so it doesn't load again until turned on</param>
    /// <returns>The plugin that was unloaded</returns>
    /// <exception cref="KeyNotFoundException">No such plugin is loaded</exception>
    /// <exception cref="InvalidOperationException">It's built into the host</exception>
    public LoadedPlugin Unload(string id, bool disable = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        LoadedPlugin plugin;
        lock (_lock)
        {
            plugin = _plugins.Find(loaded => loaded.Manifest.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"The plugin {id} isn't loaded");
            if (plugin.Directory == null)
            {
                throw new InvalidOperationException($"{id} is built into Naqel");
            }
            _plugins.Remove(plugin);
            if (disable)
            {
                _disabled.Add(id);
                _disabledManifests.RemoveAll(manifest => manifest.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                _disabledManifests.Add(plugin.Manifest);
            }
            ReleaseSettings(plugin.Manifest.Id);
            Publish();
        }
        plugin.Context?.Unload();
        return plugin;
    }

    /// <summary>
    /// Disposes and unloads a plugin that loaded but can't be used, such as one whose engine couldn't start, listing it as failed.
    /// </summary>
    internal async Task RejectAsync(LoadedPlugin plugin, string reason)
    {
        await plugin.Life.ReleaseAsync(_options.TimeProvider).ConfigureAwait(false);
        lock (_lock)
        {
            _plugins.Remove(plugin);
            ReleaseSettings(plugin.Manifest.Id);
            _failures.Add(new PluginFailure(plugin.Directory!, plugin.Manifest, PluginProblem.Of("plugins.didntLoad", ("reason", reason))));
            Publish();
        }
        plugin.Context?.Unload();
    }

    /// <summary>
    /// Turns off an installed plugin that isn't loaded, such as one that failed to load, so it isn't tried again until
    /// turned on. A loaded plugin is turned off by <see cref="Unload"/>.
    /// </summary>
    public void Disable(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        PluginManifest? manifest = null;
        try
        {
            manifest = ReadManifest(Path.Combine(_options.PluginsDirectory, id));
        }
        catch (InvalidDataException)
        {
            // Listed by its id
        }
        lock (_lock)
        {
            _disabled.Add(id);
            _failures.RemoveAll(failure => IsFor(failure, id));
            _disabledManifests.RemoveAll(disabled => disabled.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            _disabledManifests.Add(manifest ?? new PluginManifest { Id = id, Name = id });
            Publish();
        }
    }

    /// <summary>
    /// Forgets that a plugin that isn't installed any more failed to load or was turned off.
    /// </summary>
    public void Forget(string id)
    {
        lock (_lock)
        {
            _failures.RemoveAll(failure => IsFor(failure, id));
            _disabledManifests.RemoveAll(manifest => manifest.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            _disabled.Remove(id);
            Publish();
        }
    }

    /// <summary>
    /// The loaded plugin <paramref name="id"/>, or <c>null</c>.
    /// </summary>
    public LoadedPlugin? Find(string id) =>
        Current.Plugins.FirstOrDefault(plugin => plugin.Manifest.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Changes some of a plugin's settings, each to a value or to its default with <c>null</c>, keeping them in the
    /// settings store, all or none; the plugin hears of each through <see cref="IPluginSettings.Changed"/> once all are kept.
    /// </summary>
    public async Task SetSettingsAsync(string pluginId, IReadOnlyDictionary<string, string?> changes, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginId);
        ArgumentNullException.ThrowIfNull(changes);
        PluginSettings? settings;
        lock (_lock)
        {
            _settings.TryGetValue(pluginId, out settings);
        }
        var definitions = settings?.Definitions ?? [];
        await _options.Settings.SetAsync(pluginId, [.. changes.Select(change => new SettingChange(change.Key, change.Value,
            Secret: definitions.FirstOrDefault(definition => definition.Key == change.Key)?.Kind == SettingKind.Secret))], cancellationToken).ConfigureAwait(false);
        settings?.Set(changes);
    }

    /// <summary>
    /// Keeps an entry of a plugin's list, added or changed, and gives it to the plugin, if it's loaded.
    /// </summary>
    public async Task SaveEntryAsync(string pluginId, StoredPluginEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginId);
        ArgumentNullException.ThrowIfNull(entry);
        await _options.Entries.SaveAsync(pluginId, entry, cancellationToken).ConfigureAwait(false);
        EntriesOf(pluginId)?.Set(entry);
    }

    /// <summary>
    /// Removes an entry from a plugin's list, and from the plugin, if it's loaded.
    /// </summary>
    public async Task RemoveEntryAsync(string pluginId, string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginId);
        ArgumentException.ThrowIfNullOrEmpty(id);
        await _options.Entries.RemoveAsync(pluginId, id, cancellationToken).ConfigureAwait(false);
        EntriesOf(pluginId)?.Remove(id);
    }

    /// <summary>
    /// Disposes the plugins, all at once, as Naqel stops and nothing uses them any more.
    /// </summary>
    public async ValueTask DisposeAsync() =>
        await Task.WhenAll(Current.Plugins.Select(plugin => plugin.Life.ReleaseAsync(_options.TimeProvider))).ConfigureAwait(false);

    internal TimeProvider Time => _options.TimeProvider;

    private PluginEntries? EntriesOf(string pluginId)
    {
        lock (_lock)
        {
            return _entries.GetValueOrDefault(pluginId);
        }
    }

    /// <summary>
    /// Reads the manifest in a plugin's folder.
    /// </summary>
    /// <exception cref="InvalidDataException">There's no manifest, or it isn't one</exception>
    public static PluginManifest ReadManifest(string directory)
    {
        var path = Path.Combine(directory, PluginManifest.FileName);
        if (!File.Exists(path))
        {
            throw new InvalidDataException($"There's no {PluginManifest.FileName}");
        }
        try
        {
            var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(path), ManifestJson);
            if (manifest == null || manifest.Id.Length == 0 || manifest.Assembly.Length == 0)
            {
                throw new InvalidDataException($"{PluginManifest.FileName} needs an id and an assembly");
            }
            if (!PluginCatalog.IsId(manifest.Id))
            {
                throw new InvalidDataException($"{manifest.Id} isn't a plugin's id, such as Company.Plugin");
            }
            return manifest;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{PluginManifest.FileName} isn't valid: {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"{PluginManifest.FileName} can't be read: {ex.Message}", ex);
        }
    }

    // Whatever is wrong with a plugin leaves out that one alone
    private async Task<LoadedPlugin?> LoadPluginAsync(string directory, Func<PluginManifest, bool>? leaveOut, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _failures.RemoveAll(failure => failure.Directory == directory);
        }
        PluginManifest? manifest = null;
        try
        {
            manifest = ReadManifest(directory);
            lock (_lock)
            {
                _disabledManifests.RemoveAll(disabled => disabled.Id.Equals(manifest.Id, StringComparison.OrdinalIgnoreCase));
                if (_disabled.Contains(manifest.Id))
                {
                    _disabledManifests.Add(manifest);
                    Publish();
                    return null;
                }
            }
            CheckPlace(manifest, directory);
            if (leaveOut?.Invoke(manifest) == true)
            {
                throw new PluginProblemException(PluginProblem.Of("plugins.leftOut"));
            }
            PluginFit.Check(manifest);
            var context = new PluginLoadContext(manifest.Id, PluginFit.MainAssemblyOf(manifest, directory), _options.AnswersWithin);
            try
            {
                var loaded = await RegisterAsync(manifest, directory, context, cancellationToken).ConfigureAwait(false);
                Add(loaded);
                return loaded;
            }
            catch
            {
                lock (_lock)
                {
                    ReleaseSettings(manifest.Id);
                }
                context.Unload();
                throw;
            }
        }
#pragma warning disable CA1031 // A plugin can fail in any way, and is listed with why, while the others load
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            Fail(new PluginFailure(directory, manifest, ProblemOf(ex)));
            return null;
        }
    }

    // A plugin's folder is named by its id, by which it's updated, removed and turned on; so there's one of each
    private void CheckPlace(PluginManifest manifest, string directory)
    {
        if (!Path.GetFileName(directory).Equals(manifest.Id, StringComparison.OrdinalIgnoreCase))
        {
            throw new PluginProblemException(PluginProblem.Of("plugins.folderName", ("id", manifest.Id)));
        }
        if (Find(manifest.Id) is { } loaded)
        {
            throw new PluginProblemException(PluginProblem.Of("plugins.taken", ("name", manifest.Id), ("plugin", NameOf(loaded))));
        }
    }

    // Checks that a plugin fits, before any of its code runs, and has it register what it brings
    private async Task<LoadedPlugin> RegisterAsync(PluginManifest manifest, string directory, PluginLoadContext context, CancellationToken cancellationToken)
    {
        var types = PluginFit.Check(context).GetExportedTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(INaqelPlugin).IsAssignableFrom(type))
            .ToList();
        if (types.Count != 1)
        {
            throw new PluginProblemException($"its assembly has {types.Count} public classes that implement {nameof(INaqelPlugin)}, not one");
        }

        var (settings, entries) = await SettingsOfAsync(manifest.Id, cancellationToken).ConfigureAwait(false);
        var registry = new PluginSet.Registry(settings, entries);
        var data = Path.Combine(_options.DataDirectory, manifest.Id);
        Directory.CreateDirectory(data);
        var translations = PluginTranslations.Read(directory);
        var given = new Context(manifest, settings, entries, new Accounts(this, registry.Registrations), new Websites(_options.Websites, manifest), new Transfers(this, manifest.Id), _options.Downloads, data, _options.Environment, new PluginLocalizer(translations.ForLanguage, _options.Environment));

        INaqelPlugin? plugin = null;
        // On a thread of its own, on which one that never ends is left behind
        var registering = Task.Factory.StartNew(() =>
        {
            plugin = (INaqelPlugin)Activator.CreateInstance(types[0])!;
            plugin.Register(registry, given);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            await registering.WaitAsync(_options.LoadsWithin, _options.TimeProvider, cancellationToken).ConfigureAwait(false);
            CheckNotTaken(registry.Registrations);
        }
        catch (TimeoutException) when (!registering.IsCompleted)
        {
            throw new PluginProblemException(PluginProblem.Of("plugins.tooSlow", ("seconds", _options.LoadsWithin.TotalSeconds.ToString("0", CultureInfo.InvariantCulture))));
        }
        catch when (registering.IsCompleted)
        {
            await new PluginLife(plugin, []).ReleaseAsync(_options.TimeProvider).ConfigureAwait(false);
            throw;
        }
        return new LoadedPlugin(manifest, directory, translations, settings, entries, registry.Registrations, context, plugin);
    }

    // What others name or look up by its name is one plugin's: locations their kind of storage, transfers their resolver, accounts
    // their service. A second would decide nothing
    private void CheckNotTaken(PluginRegistrations brings)
    {
        var taken = new Dictionary<string, string>(StringComparer.Ordinal) { [$"resolver {NaqelEngine.EngineName}"] = "Naqel" };
        foreach (var plugin in Current.Plugins)
        {
            foreach (var name in NamesIn(plugin.Registrations))
            {
                taken.TryAdd(name, NameOf(plugin));
            }
        }
        foreach (var name in NamesIn(brings))
        {
            if (!taken.TryAdd(name, "itself"))
            {
                throw new PluginProblemException(PluginProblem.Of("plugins.taken", ("name", name[(name.IndexOf(' ', StringComparison.Ordinal) + 1)..]), ("plugin", taken[name])));
            }
        }
    }

    private static IEnumerable<string> NamesIn(PluginRegistrations registrations) =>
    [
        .. registrations.StorageKinds.Select(kind => $"storage {kind.Kind}"),
        .. registrations.Engines.Select(engine => $"resolver {engine.Name}"),
        .. registrations.AddedResolvers.Select(resolver => $"resolver {resolver.Name}"),
        .. registrations.AccountProviders.Select(provider => $"service {provider.Service}")
    ];

    private static string NameOf(LoadedPlugin plugin) => plugin.Directory == null ? "Naqel" : plugin.Manifest.Name;

    // Why a plugin didn't load, from what was thrown, also while it was created
    private static PluginProblem ProblemOf(Exception exception) => exception switch
    {
        PluginProblemException problem => problem.Problem,
        TargetInvocationException { InnerException: { } inner } => ProblemOf(inner),
        _ => PluginProblem.Of("plugins.didntLoad", ("reason", exception.Message))
    };

    private void Add(LoadedPlugin plugin)
    {
        lock (_lock)
        {
            _plugins.Add(plugin);
            Publish();
        }
    }

    private void Fail(PluginFailure failure)
    {
        lock (_lock)
        {
            _failures.Add(failure);
            Publish();
        }
    }

    // Built in first, then the plugins by their folders' names, so the order doesn't depend on when each loaded
    private void Publish() =>
        _current = new PluginSet(
            [.. _plugins.Where(plugin => plugin.Directory == null), .. _plugins.Where(plugin => plugin.Directory != null).OrderBy(plugin => Path.GetFileName(plugin.Directory), StringComparer.Ordinal)],
            [.. _failures],
            [.. _disabledManifests]);

    private static bool IsFor(PluginFailure failure, string id) =>
        failure.Manifest?.Id.Equals(id, StringComparison.OrdinalIgnoreCase) == true || Path.GetFileName(failure.Directory).Equals(id, StringComparison.OrdinalIgnoreCase);

    private async Task<(PluginSettings Settings, PluginEntries Entries)> SettingsOfAsync(string pluginId, CancellationToken cancellationToken)
    {
        var values = await _options.Settings.GetAllAsync(pluginId, cancellationToken).ConfigureAwait(false);
        var stored = await _options.Entries.GetAllAsync(pluginId, cancellationToken).ConfigureAwait(false);
        var settings = new PluginSettings(values);
        var entries = new PluginEntries(stored);
        lock (_lock)
        {
            _settings[pluginId] = settings;
            _entries[pluginId] = entries;
        }
        return (settings, entries);
    }

    // Under the lock; a plugin that's gone keeps its settings and entries in the stores, for when it's back
    private void ReleaseSettings(string pluginId)
    {
        _settings.Remove(pluginId);
        _entries.Remove(pluginId);
    }

    private sealed record Context(PluginManifest Manifest, IPluginSettings Settings, IPluginEntries Entries, IAccounts Accounts, IWebsites Websites, ITransfers Transfers, IDownloads Downloads, string DataDirectory,
        IAppEnvironment Environment, IPluginLocalizer Localizer) : IPluginContext;

    // The user was told of a plugin that says so in its manifest, before they installed it
    private sealed class Websites(IWebsites all, PluginManifest manifest) : IWebsites
    {
        private IWebsites Allowed => manifest.Uses.Contains(PluginUses.WebsiteAccounts) ? all
            : throw new InvalidOperationException($"{manifest.Id} doesn't say that it uses the user's website accounts. Its project needs <NaqelPluginUses>{PluginUses.WebsiteAccounts}</NaqelPluginUses>");

        public Task<IReadOnlyList<WebsiteSignIn>> GetSignInsAsync(CancellationToken cancellationToken) => Allowed.GetSignInsAsync(cancellationToken);

        public Task RenewAsync(IReadOnlyList<WebsiteSignIn> given, IReadOnlyList<WebsiteCookie> cookies, CancellationToken cancellationToken) => Allowed.RenewAsync(given, cookies, cancellationToken);
    }

    // The transfers and the accounts exist once the manager does, which needs the plugins first
    private sealed class Transfers(PluginHost host, string pluginId) : ITransfers
    {
        public IReadOnlyList<TransferInfo> All => host._allTransfers?.Invoke() ?? [];

        public Task<TransferInfo> AddAsync(NewTransfer transfer, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(transfer);
            return (host._addTransfer ?? throw new InvalidOperationException("Naqel is still starting"))(pluginId, transfer, cancellationToken);
        }
    }

    // A plugin that could ask for any service's account would get the tokens of all the others'
    private sealed class Accounts(PluginHost host, PluginRegistrations brings) : IAccounts
    {
        public IReadOnlyList<AccountInfo> OfService(string service) => SignsInTo(service) ? host._accounts?.OfService(service) ?? [] : [];

        public Task<string> GetTokenAsync(string service, string accountId, bool refresh, CancellationToken cancellationToken) =>
            !SignsInTo(service) ? throw new KeyNotFoundException($"The plugin doesn't sign in to {service}")
            : (host._accounts ?? throw new InvalidOperationException("Naqel is still starting")).GetTokenAsync(service, accountId, refresh, cancellationToken);

        private bool SignsInTo(string service) => brings.AccountProviders.Any(provider => provider.Service == service);
    }
}
