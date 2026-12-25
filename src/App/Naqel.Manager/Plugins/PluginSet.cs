using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager;

/// <summary>
/// What the host built in and the plugins brought, as it is at one moment, in the order Naqel uses them: resolvers by
/// role, site ones first, then format ones, then protocol ones, and within a role in the order the plugins loaded and
/// registered them. A set doesn't change; the host makes a new one whenever a plugin loads or unloads.
/// </summary>
public sealed class PluginSet
{
    internal PluginSet(IReadOnlyList<LoadedPlugin> plugins, IReadOnlyList<PluginFailure> failures, IReadOnlyList<PluginManifest> disabled)
    {
        Plugins = plugins;
        Failures = failures;
        Disabled = disabled;
        SourceResolvers = [.. plugins.SelectMany((plugin, index) => plugin.Registrations.Sources.Select((entry, order) => (entry.Role, index, order, entry.Resolver)))
            .OrderBy(entry => entry.Role).ThenBy(entry => entry.index).ThenBy(entry => entry.order).Select(entry => entry.Resolver)];
        TargetResolvers = [.. plugins.SelectMany((plugin, index) => plugin.Registrations.Targets.Select((entry, order) => (entry.Role, index, order, entry.Resolver)))
            .OrderBy(entry => entry.Role).ThenBy(entry => entry.index).ThenBy(entry => entry.order).Select(entry => entry.Resolver)];
        ShownResolvers = [.. plugins.SelectMany(plugin => plugin.Registrations.Sources)
            .Where(entry => entry.Role != ResolverRole.Protocol && entry.Resolver is not StorageLocations).Select(entry => entry.Resolver)];
        AddedResolvers = [.. plugins.SelectMany(plugin => plugin.Registrations.AddedResolvers)];
        Engines = [.. plugins.SelectMany(plugin => plugin.Registrations.Engines)];
        Observers = [.. plugins.SelectMany(plugin => plugin.Registrations.Observers)];
        CompletionSteps = [.. plugins.SelectMany(plugin => plugin.Registrations.CompletionSteps)];
        AccountProviders = [.. plugins.SelectMany(plugin => plugin.Registrations.AccountProviders)];
        StorageKinds = [.. plugins.SelectMany(plugin => plugin.Registrations.StorageKinds)];
    }

    internal static PluginSet Empty { get; } = new([], [], []);

    /// <summary>
    /// The plugins that loaded, and the host's own built-in registrations, in the order they loaded.
    /// </summary>
    public IReadOnlyList<LoadedPlugin> Plugins { get; }

    /// <summary>
    /// The installed plugins that didn't load, and why.
    /// </summary>
    public IReadOnlyList<PluginFailure> Failures { get; }

    /// <summary>
    /// The installed plugins the user turned off, which don't load until turned on.
    /// </summary>
    public IReadOnlyList<PluginManifest> Disabled { get; }

    /// <summary>
    /// The source resolvers, in the order to ask them.
    /// </summary>
    public IReadOnlyList<ISourceResolver> SourceResolvers { get; }

    /// <summary>
    /// The target resolvers, in the order to ask them.
    /// </summary>
    public IReadOnlyList<ITargetResolver> TargetResolvers { get; }

    /// <summary>
    /// The source resolvers whose links are shown before they're added: sites' and formats', but Naqel's own
    /// locations', whose files the UIs list themselves.
    /// </summary>
    public IReadOnlyList<ISourceResolver> ShownResolvers { get; }

    /// <summary>The resolvers plugins brought that the user can choose by name.</summary>
    public IReadOnlyList<TransferResolver> AddedResolvers { get; }

    /// <summary>The engines plugins brought, which go before Naqel's own.</summary>
    public IReadOnlyList<ITransferEngine> Engines { get; }

    /// <summary>The observers of the jobs' events.</summary>
    public IReadOnlyList<IJobObserver> Observers { get; }

    /// <summary>The completion steps, in order.</summary>
    public IReadOnlyList<ICompletionStep> CompletionSteps { get; }

    /// <summary>The ways to sign in to services.</summary>
    public IReadOnlyList<IAccountProvider> AccountProviders { get; }

    /// <summary>The kinds of storage locations can use.</summary>
    public IReadOnlyList<StorageKind> StorageKinds { get; }

    /// <summary>
    /// Gives Naqel's own engine the resolvers, in order.
    /// </summary>
    public void ApplyTo(NaqelEngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        foreach (var resolver in SourceResolvers)
        {
            options.SourceResolvers.Add(resolver);
        }
        foreach (var resolver in ShownResolvers)
        {
            options.ShownResolvers.Add(resolver);
        }
        foreach (var resolver in TargetResolvers)
        {
            options.TargetResolvers.Add(resolver);
        }
        foreach (var resolver in AddedResolvers)
        {
            options.AddedResolvers.Add(resolver);
        }
    }

    /// <summary>
    /// Gives the manager the plugins' engines, observers, completion steps and account providers. The engines go before
    /// the ones the options have, such as Naqel's own, so they're offered new jobs first.
    /// </summary>
    public void ApplyTo(JobManagerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        for (var i = Engines.Count - 1; i >= 0; i--)
        {
            options.Engines.Insert(0, Engines[i]);
        }
        foreach (var observer in Observers)
        {
            options.Observers.Add(observer);
        }
        foreach (var step in CompletionSteps)
        {
            options.CompletionSteps.Add(step);
        }
        foreach (var provider in AccountProviders)
        {
            options.AccountProviders.Add(provider);
        }
    }

    /// <summary>
    /// Collects one plugin's registrations, which count only if it registers without failing.
    /// </summary>
    internal sealed class Registry(PluginSettings pluginSettings, PluginEntries pluginEntries) : IPluginRegistry
    {
        public PluginRegistrations Registrations { get; } = new();

        public void AddSourceResolver(ISourceResolver resolver, ResolverRole role)
        {
            ArgumentNullException.ThrowIfNull(resolver);
            Registrations.Sources.Add((role, resolver));
        }

        public void AddTargetResolver(ITargetResolver resolver, ResolverRole role)
        {
            ArgumentNullException.ThrowIfNull(resolver);
            Registrations.Targets.Add((role, resolver));
        }

        public void AddResolver(TransferResolver resolver)
        {
            ArgumentNullException.ThrowIfNull(resolver);
            ArgumentException.ThrowIfNullOrEmpty(resolver.Name);
            ArgumentException.ThrowIfNullOrEmpty(resolver.Title);
            if (resolver.Sources == null && resolver.Targets == null)
            {
                throw new ArgumentException($"The resolver {resolver.Name} resolves neither links nor destinations", nameof(resolver));
            }
            Registrations.ResolverList.Add(resolver);
        }

        public void AddStorageKind(string kind, string title, IReadOnlyList<SettingDefinition> settings, Func<IReadOnlyDictionary<string, string>, IStorage> create)
        {
            ArgumentException.ThrowIfNullOrEmpty(kind);
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(create);
            Registrations.Kinds.Add(new StorageKind(kind, title, settings, create));
        }

        public void AddStorageKind(string kind, string title, IReadOnlyList<SettingDefinition> settings, Func<IReadOnlyDictionary<string, string>, IStorage> create,
            Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<IReadOnlyDictionary<string, string>>> prepare)
        {
            ArgumentNullException.ThrowIfNull(prepare);
            AddStorageKind(kind, title, settings, create);
            Registrations.Kinds[^1] = Registrations.Kinds[^1] with { Prepare = prepare };
        }

        public void AddEngine(ITransferEngine engine)
        {
            ArgumentNullException.ThrowIfNull(engine);
            Registrations.EngineList.Add(engine);
        }

        public void AddObserver(IJobObserver observer)
        {
            ArgumentNullException.ThrowIfNull(observer);
            Registrations.ObserverList.Add(observer);
        }

        public void AddCompletionStep(ICompletionStep completionStep)
        {
            ArgumentNullException.ThrowIfNull(completionStep);
            Registrations.StepList.Add(completionStep);
        }

        public void AddAccountProvider(IAccountProvider provider)
        {
            ArgumentNullException.ThrowIfNull(provider);
            Registrations.ProviderList.Add(provider);
        }

        public void AddSettings(IReadOnlyList<SettingDefinition> settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            pluginSettings.Define(settings);
        }

        public void AddSettings(IReadOnlyList<SettingDefinition> settings, Action<IReadOnlyDictionary<string, string>> check)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(check);
            pluginSettings.Define(settings);
            pluginSettings.DefineCheck(check);
        }

        public void AddSettingGroup(SettingGroup group)
        {
            ArgumentNullException.ThrowIfNull(group);
            ArgumentException.ThrowIfNullOrEmpty(group.Key);
            pluginSettings.DefineGroup(group);
        }

        public void AddAction(PluginAction action, Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<string>> run)
        {
            ArgumentNullException.ThrowIfNull(action);
            ArgumentException.ThrowIfNullOrEmpty(action.Key);
            ArgumentNullException.ThrowIfNull(run);
            if (action.EntryKind != null && !pluginEntries.Kinds.Any(kind => kind.Kind == action.EntryKind))
            {
                throw new ArgumentException($"The action {action.Key} is for the kind of entry {action.EntryKind}, which isn't added", nameof(action));
            }
            if (Registrations.ActionList.Exists(known => known.Action.Key == action.Key && known.Action.EntryKind == action.EntryKind))
            {
                throw new ArgumentException($"The action {action.Key} is added already", nameof(action));
            }
            Registrations.ActionList.Add((action, run));
        }

        public void AddEntryKind(EntryKind kind, Action<IReadOnlyDictionary<string, string>>? check = null)
        {
            ArgumentNullException.ThrowIfNull(kind);
            ArgumentException.ThrowIfNullOrEmpty(kind.Kind);
            ArgumentNullException.ThrowIfNull(kind.Settings);
            pluginEntries.Define(kind, check);
        }

        public void AddPage(PluginPage page, Func<PageRequest, CancellationToken, Task<PageResponse>> show)
        {
            ArgumentNullException.ThrowIfNull(page);
            ArgumentException.ThrowIfNullOrEmpty(page.Key);
            ArgumentException.ThrowIfNullOrEmpty(page.Title);
            ArgumentNullException.ThrowIfNull(show);
            if (Registrations.PageList.Exists(known => known.Page.Key == page.Key))
            {
                throw new ArgumentException($"The page {page.Key} is added already", nameof(page));
            }
            Registrations.PageList.Add((page, show));
        }
    }
}

/// <summary>
/// What one plugin registered.
/// </summary>
public sealed class PluginRegistrations
{
    internal List<(ResolverRole Role, ISourceResolver Resolver)> Sources { get; } = [];

    internal List<(ResolverRole Role, ITargetResolver Resolver)> Targets { get; } = [];

    internal List<StorageKind> Kinds { get; } = [];

    internal List<TransferResolver> ResolverList { get; } = [];

    internal List<ITransferEngine> EngineList { get; } = [];

    internal List<IJobObserver> ObserverList { get; } = [];

    internal List<ICompletionStep> StepList { get; } = [];

    internal List<IAccountProvider> ProviderList { get; } = [];

    internal List<(PluginAction Action, Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<string>> Run)> ActionList { get; } = [];

    internal List<(PluginPage Page, Func<PageRequest, CancellationToken, Task<PageResponse>> Show)> PageList { get; } = [];

    /// <summary>Its source resolvers, in the order it registered them.</summary>
    public IReadOnlyList<ISourceResolver> SourceResolvers => [.. Sources.Select(entry => entry.Resolver)];

    /// <summary>Its target resolvers, in the order it registered them.</summary>
    public IReadOnlyList<ITargetResolver> TargetResolvers => [.. Targets.Select(entry => entry.Resolver)];

    /// <summary>Its kinds of storage.</summary>
    public IReadOnlyList<StorageKind> StorageKinds => Kinds;

    /// <summary>Its resolvers the user can choose by name.</summary>
    public IReadOnlyList<TransferResolver> AddedResolvers => ResolverList;

    /// <summary>Its engines.</summary>
    public IReadOnlyList<ITransferEngine> Engines => EngineList;

    /// <summary>Its observers.</summary>
    public IReadOnlyList<IJobObserver> Observers => ObserverList;

    /// <summary>Its completion steps.</summary>
    public IReadOnlyList<ICompletionStep> CompletionSteps => StepList;

    /// <summary>Its account providers.</summary>
    public IReadOnlyList<IAccountProvider> AccountProviders => ProviderList;

    /// <summary>What the user can have it do from its settings and its entries', in the order it added them.</summary>
    public IReadOnlyList<PluginAction> Actions => [.. ActionList.Select(entry => entry.Action)];

    /// <summary>Its pages, in the order it added them.</summary>
    public IReadOnlyList<PluginPage> Pages => [.. PageList.Select(entry => entry.Page)];
}
