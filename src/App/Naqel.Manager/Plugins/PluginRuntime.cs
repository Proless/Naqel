using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// Loads and unloads plugins while Naqel runs: what a plugin registered joins or leaves Naqel's engine, the manager and
/// the accounts, and a plugin a running transfer uses isn't taken away.
/// </summary>
/// <remarks>
/// The host loads the plugins Naqel starts with, and <see cref="PluginSet.ApplyTo(NaqelEngineOptions)"/> and
/// <see cref="PluginSet.ApplyTo(TransferManagerOptions)"/> hand them over; from then on, changes go through here, one at a
/// time. Storage kinds are read from <see cref="PluginHost.Current"/>, so locations follow them as their owner sees fit.
/// </remarks>
public sealed class PluginRuntime
{
    private readonly PluginHost _host;
    private readonly TransferManager _manager;
    private readonly NaqelEngine _engine;
    private readonly ISourceResolver[] _ownSources;
    private readonly ITargetResolver[] _ownTargets;

    /// <summary>
    /// Changes plugins for <paramref name="manager"/> and Naqel's own <paramref name="engine"/>, both started with what
    /// <paramref name="host"/> loaded.
    /// </summary>
    public PluginRuntime(PluginHost host, TransferManager manager, NaqelEngine engine)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _manager = manager ?? throw new ArgumentNullException(nameof(manager));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        // Resolvers the engine was given besides the host's stay, after them
        _ownSources = [.. engine.SourceResolvers.Except(host.Current.SourceResolvers)];
        _ownTargets = [.. engine.TargetResolvers.Except(host.Current.TargetResolvers)];
    }

    /// <summary>
    /// The running transfers that use plugin <paramref name="id"/>: those its engines run, and those of Naqel's own engine
    /// whose run used its resolvers, sources, targets or storages.
    /// </summary>
    public IReadOnlyList<TransferInfo> TransfersUsing(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        var engines = _host.Find(id)?.Registrations.Engines.Select(engine => engine.Name).ToHashSet(StringComparer.Ordinal) ?? [];
        return [.. _manager.Transfers.Where(transfer => transfer.State.IsRunning() &&
            (engines.Contains(transfer.Engine) ||
             transfer.Engine == NaqelEngine.EngineName && _engine.PluginsUsedBy(transfer.Id).Contains(id, StringComparer.OrdinalIgnoreCase)))];
    }

    /// <summary>
    /// Starts the work the plugins do by themselves, once Naqel is ready for them; that of one loaded later starts as it's loaded.
    /// </summary>
    public void StartWork()
    {
        foreach (var plugin in _host.Current.Plugins)
        {
            plugin.Life.Start();
        }
    }

    /// <summary>
    /// Has the work the plugins do by themselves end, all at once, as Naqel stops.
    /// </summary>
    public Task StopWorkAsync() => Task.WhenAll(_host.Current.Plugins.Select(plugin => plugin.Life.StopAsync(_host.Time)));

    /// <summary>
    /// Loads an installed plugin, or turns one on, and hands what it registered over: transfers that start from now on use it,
    /// and transfers of its engines work again.
    /// </summary>
    /// <returns>The plugin, or <c>null</c> when it didn't load; <see cref="PluginHost.Current"/> then says why</returns>
    public async Task<LoadedPlugin?> LoadAsync(string id, CancellationToken cancellationToken = default)
    {
        var plugin = await _host.LoadAsync(id, cancellationToken).ConfigureAwait(false);
        if (plugin == null)
        {
            return null;
        }
        var registrations = plugin.Registrations;

        // All of it or none: the caller may stop waiting, but the plugin isn't left with half of what it brings
        foreach (var provider in registrations.AccountProviders)
        {
            _manager.Accounts.AddProvider(provider);
        }
        foreach (var observer in registrations.Observers)
        {
            await _manager.AddObserverAsync(observer, CancellationToken.None).ConfigureAwait(false);
        }
        UseCurrentResolvers();
        foreach (var engine in registrations.Engines.Reverse())
        {
            try
            {
                await _manager.AddEngineAsync(engine, CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // A plugin's engine can fail in any way; the plugin is listed with why
            catch (Exception ex)
#pragma warning restore CA1031
            {
                await RejectAsync(plugin, engine, ex).ConfigureAwait(false);
                return null;
            }
        }
        plugin.Life.Start();
        return plugin;
    }

    /// <summary>
    /// Takes back what the plugins registered whose engines couldn't start with the manager
    /// (<see cref="TransferManager.FailedEngines"/>), and lists them as failed: once, after Naqel started. They're tried again when
    /// it starts next.
    /// </summary>
    /// <returns>Whether there were any</returns>
    /// <exception cref="InvalidOperationException">One is built into the host, which can't do without it</exception>
    public async Task<bool> RejectFailedAsync()
    {
        foreach (var (engine, reason) in _manager.FailedEngines)
        {
            var plugin = _host.Current.Plugins.FirstOrDefault(plugin => plugin.Registrations.Engines.Contains(engine));
            if (plugin is { Directory: null })
            {
                throw new InvalidOperationException($"The engine {engine.Name} couldn't start: {reason.Message}", reason);
            }
            if (plugin != null)
            {
                await RejectAsync(plugin, engine, reason).ConfigureAwait(false);
            }
        }
        return _manager.FailedEngines.Count > 0;
    }

    // Takes back all a plugin registered, as its engine can't start, and lists it with why
    private async Task RejectAsync(LoadedPlugin plugin, ITransferEngine failed, Exception reason)
    {
        foreach (var engine in plugin.Registrations.Engines)
        {
            if (_manager.Engines.Contains(engine))
            {
                await _manager.RemoveEngineAsync(engine.Name).ConfigureAwait(false);
            }
            else
            {
                await _manager.StopEngineAsync(engine, TransferManager.UnloadsWithin).ConfigureAwait(false);
            }
        }
        await TakeBackAsync(plugin.Registrations, CancellationToken.None).ConfigureAwait(false);
        await _host.RejectAsync(plugin, $"its engine {failed.Name} couldn't start: {reason.Message}").ConfigureAwait(false);
        UseCurrentResolvers();
    }

    // What a plugin registered with the manager, but for its engines
    private async Task TakeBackAsync(PluginRegistrations registrations, CancellationToken cancellationToken)
    {
        foreach (var provider in registrations.AccountProviders)
        {
            _manager.Accounts.RemoveProvider(provider);
        }
        foreach (var observer in registrations.Observers)
        {
            await _manager.RemoveObserverAsync(observer, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Unloads a plugin, or turns it off, unless a running transfer uses it: what it registered leaves Naqel first, so no transfer
    /// starts using it meanwhile, and comes back if a transfer does.
    /// </summary>
    /// <param name="id">The plugin's id</param>
    /// <param name="disable">Whether the user turned it off, so it doesn't load again until turned on</param>
    /// <param name="cancellationToken">Stops waiting for its observers</param>
    /// <returns>The plugin that was unloaded</returns>
    /// <exception cref="KeyNotFoundException">No such plugin is loaded</exception>
    /// <exception cref="InvalidOperationException">It's built into the host</exception>
    /// <exception cref="PluginInUseException">Running transfers use it</exception>
    public async Task<LoadedPlugin> UnloadAsync(string id, bool disable = false, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        var plugin = _host.Find(id) ?? throw new KeyNotFoundException($"The plugin {id} isn't loaded");
        if (plugin.Directory == null)
        {
            throw new InvalidOperationException($"{id} is built into Naqel");
        }
        var registrations = plugin.Registrations;

        // Its resolvers go first, so no transfer starts with them while the transfers that use it are counted
        _engine.SetResolvers(
            [.. _host.Current.SourceResolvers.Except(registrations.SourceResolvers), .. _ownSources],
            [.. _host.Current.TargetResolvers.Except(registrations.TargetResolvers), .. _ownTargets],
            _host.Current.ShownResolvers.Except(registrations.SourceResolvers),
            _host.Current.AddedResolvers.Except(registrations.AddedResolvers));
        var removed = new List<ITransferEngine>();
        try
        {
            var running = TransfersUsing(id);
            if (running.Count > 0)
            {
                throw new PluginInUseException($"{plugin.Manifest.Name} is used by {running.Count} running transfer(s)", running);
            }
            // Its work ends while what it uses is still there
            await plugin.Life.StopAsync(_host.Time).ConfigureAwait(false);
            foreach (var engine in registrations.Engines)
            {
                await _manager.RemoveEngineAsync(engine.Name, cancellationToken).ConfigureAwait(false);
                removed.Add(engine);
            }
        }
        catch
        {
            foreach (var engine in removed)
            {
                await _manager.AddEngineAsync(engine, CancellationToken.None).ConfigureAwait(false);
            }
            UseCurrentResolvers();
            plugin.Life.Start();
            throw;
        }

        await TakeBackAsync(registrations, cancellationToken).ConfigureAwait(false);
        await plugin.Life.ReleaseAsync(_host.Time).ConfigureAwait(false);
        _host.Unload(id, disable);
        UseCurrentResolvers();
        return plugin;
    }

    private void UseCurrentResolvers()
    {
        var current = _host.Current;
        _engine.SetResolvers([.. current.SourceResolvers, .. _ownSources], [.. current.TargetResolvers, .. _ownTargets], current.ShownResolvers, current.AddedResolvers);
    }
}
