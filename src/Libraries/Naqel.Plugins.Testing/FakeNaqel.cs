using System.Text.Json;

namespace Naqel.Plugins.Testing;

/// <summary>
/// Naqel as a plugin sees it, for the plugin's tests: a plugin registers with it, a test sets what the user would, such as
/// settings, entries and accounts, and then uses what the plugin registered.
/// </summary>
/// <remarks>
/// It runs no transfers and shows nothing. The plugin's manifest and translations are read from its build output, which a test
/// project that references the plugin has in its own.
/// </remarks>
public sealed class FakeNaqel : IPluginContext, IAsyncDisposable
{
    private readonly PluginCatalogs _catalogs;
    private readonly Registry _registry;
    private readonly List<IAsyncDisposable> _plugins = [];
    private readonly FakeWebsites _websites;
    private string? _data;

    /// <summary>
    /// Naqel in English, with no settings, entries, accounts or transfers.
    /// </summary>
    /// <param name="pluginDirectory">The plugin's build output, with its <c>plugin.json</c> and <c>locales</c>, or
    /// <c>null</c> for the folder the tests run from</param>
    /// <exception cref="InvalidDataException">The manifest or a catalog there isn't valid</exception>
    public FakeNaqel(string? pluginDirectory = null)
    {
        var directory = pluginDirectory ?? AppContext.BaseDirectory;
        Manifest = ReadManifest(Path.Combine(directory, PluginManifest.FileName));
        _websites = new FakeWebsites(Manifest);
        _catalogs = PluginCatalogs.Read(Path.Combine(directory, "locales"));
        _registry = new Registry(this);
        Localizer = new Naqel.Manager.PluginLocalizer(_catalogs.ForLanguage, Environment);
    }

    /// <summary>The plugin's manifest, as its build wrote it; empty where there's none.</summary>
    public PluginManifest Manifest { get; }

    /// <summary>The plugin's settings, for a test to set as the user would.</summary>
    public FakeSettings Settings { get; } = new();

    /// <summary>The entries of the plugin's lists, for a test to add as the user would.</summary>
    public FakeEntries Entries { get; } = new();

    /// <summary>The user's accounts, for a test to sign in to.</summary>
    public FakeAccounts Accounts { get; } = new();

    /// <summary>The websites the user is signed in to, for a test to sign in to more.</summary>
    public FakeWebsites Websites => _websites;

    /// <summary>The transfers, with those the plugin added.</summary>
    public FakeTransfers Transfers { get; } = new();

    /// <summary>The downloads over HTTP, for a test to say what links lead to.</summary>
    public FakeDownloads Downloads { get; } = new();

    /// <summary>Naqel's version and language, for a test to change.</summary>
    public FakeEnvironment Environment { get; } = new();

    /// <summary>The plugin's messages, from its catalogs, worded as the app words them.</summary>
    public IPluginLocalizer Localizer { get; }

    /// <summary>An empty folder for the plugin's data, deleted with this.</summary>
    public string DataDirectory => _data ??= Directory.CreateTempSubdirectory("naqel-plugin-").FullName;

    IPluginSettings IPluginContext.Settings => Settings;

    IPluginEntries IPluginContext.Entries => Entries;

    IAccounts IPluginContext.Accounts => Accounts;

    IWebsites IPluginContext.Websites => Websites;

    ITransfers IPluginContext.Transfers => Transfers;

    IDownloads IPluginContext.Downloads => Downloads;

    IAppEnvironment IPluginContext.Environment => Environment;

    /// <summary>The resolvers the plugin registered, in order, as are all the others.</summary>
    public IReadOnlyList<TransferResolver> Resolvers => _registry.Resolvers;

    /// <summary>The kinds of storage it registered.</summary>
    public IReadOnlyList<StorageKind> StorageKinds => _registry.StorageKinds;

    /// <summary>The engines it registered.</summary>
    public IReadOnlyList<ITransferEngine> Engines => _registry.Engines;

    /// <summary>The observers it registered.</summary>
    public IReadOnlyList<ITransferObserver> Observers => _registry.Observers;

    /// <summary>The account providers it registered.</summary>
    public IReadOnlyList<IAccountProvider> AccountProviders => _registry.AccountProviders;

    /// <summary>What it lets the user do from its settings and its entries'.</summary>
    public IReadOnlyList<PluginAction> Actions => [.. _registry.Actions.Select(known => known.Action)];

    /// <summary>The kinds of entry it registered.</summary>
    public IReadOnlyList<EntryKind> EntryKinds => Entries.Kinds;

    /// <summary>Its pages.</summary>
    public IReadOnlyList<PluginPage> Pages => [.. _registry.Pages.Select(known => known.Page)];

    /// <summary>Its background work, which a test runs itself.</summary>
    public IReadOnlyList<Func<CancellationToken, Task>> BackgroundWork => _registry.Work;

    /// <summary>
    /// Has the plugin register, as Naqel does when it loads it. It's disposed with this, if it can be.
    /// </summary>
    /// <exception cref="ArgumentException">It registered something Naqel refuses</exception>
    public void Register(INaqelPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        if (plugin is IAsyncDisposable disposable)
        {
            _plugins.Add(disposable);
        }
        plugin.Register(_registry, this);
    }

    /// <summary>
    /// Has the plugin check its settings as they'd be with <paramref name="changes"/>, as when the user saves them.
    /// </summary>
    /// <exception cref="ArgumentException">It refuses them, and says why</exception>
    public void CheckSettings(IReadOnlyDictionary<string, string> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var values = Settings.With(changes);
        foreach (var check in _registry.SettingChecks)
        {
            check(values);
        }
    }

    /// <summary>
    /// Has the plugin check an entry's values, as when the user saves it.
    /// </summary>
    /// <exception cref="ArgumentException">It refuses them, and says why, or it has no such kind</exception>
    public void CheckEntry(string kind, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var resolved = Entries.Resolve(kind, values);
        _registry.EntryChecks.GetValueOrDefault(kind)?.Invoke(resolved);
    }

    /// <summary>
    /// Runs one of the plugin's <see cref="Actions"/>, as when the user presses its button, and answers what it says.
    /// </summary>
    /// <param name="key">The action's key</param>
    /// <param name="values">The values typed, over those there are and the defaults, or <c>null</c> for none</param>
    /// <param name="entryKind">The kind of entry it's for, or <c>null</c> for one on the plugin's settings</param>
    /// <param name="cancellationToken">Stops it</param>
    /// <exception cref="ArgumentException">There's no such action, or it refuses the values</exception>
    public Task<string> RunActionAsync(string key, IReadOnlyDictionary<string, string>? values = null, string? entryKind = null, CancellationToken cancellationToken = default)
    {
        var run = _registry.Actions.Find(known => known.Action.Key == key && known.Action.EntryKind == entryKind).Run
            ?? throw new ArgumentException($"The plugin has no action {key}", nameof(key));
        values ??= new Dictionary<string, string>();
        return run(entryKind == null ? Settings.With(values) : Entries.Resolve(entryKind, values), cancellationToken);
    }

    /// <summary>
    /// Asks one of the plugin's <see cref="Pages"/>, as when the user opens it or presses one of its buttons.
    /// </summary>
    /// <param name="key">The page's key</param>
    /// <param name="request">What it's asked, or <c>null</c> to show itself for the first time</param>
    /// <param name="cancellationToken">Stops it</param>
    /// <exception cref="ArgumentException">There's no such page, or it refuses what's typed</exception>
    public Task<PageResponse> ShowPageAsync(string key, PageRequest? request = null, CancellationToken cancellationToken = default)
    {
        var show = _registry.Pages.Find(known => known.Page.Key == key).Show
            ?? throw new ArgumentException($"The plugin has no page {key}", nameof(key));
        return show(request ?? new PageRequest(), cancellationToken);
    }

    /// <summary>
    /// What's wrong with the plugin's translations, a line for each: a language that's missing or not expected, a text of what
    /// it registered that a language doesn't have, one it has that the plugin doesn't, and one with other arguments than its
    /// English. Empty when nothing is, for a test to assert.
    /// </summary>
    /// <param name="languages">The languages the plugin is to have, besides English, such as <c>de</c></param>
    /// <param name="texts">The texts that aren't registered, or <c>null</c> for none</param>
    public IReadOnlyList<string> FindTranslationProblems(IEnumerable<string> languages, PluginTexts? texts = null)
    {
        ArgumentNullException.ThrowIfNull(languages);
        return TranslationCheck.Run(this, _catalogs, [.. languages], texts ?? new PluginTexts());
    }

    /// <summary>
    /// Disposes the plugin's engines, and the plugin where it can be, and deletes <see cref="DataDirectory"/>.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var engine in Engines)
        {
            await engine.DisposeAsync().ConfigureAwait(false);
        }
        foreach (var plugin in _plugins)
        {
            await plugin.DisposeAsync().ConfigureAwait(false);
        }
        _plugins.Clear();
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    private static PluginManifest ReadManifest(string path)
    {
        if (!File.Exists(path))
        {
            return new PluginManifest();
        }
        try
        {
            return JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(path), JsonSerializerOptions.Web) ?? new PluginManifest();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path} isn't a manifest: {ex.Message}", ex);
        }
    }

    // Refuses what the app refuses, so a plugin that wouldn't load there doesn't pass its tests
    private sealed class Registry(FakeNaqel naqel) : IPluginRegistry
    {
        public List<TransferResolver> Resolvers { get; } = [];

        public List<StorageKind> StorageKinds { get; } = [];

        public List<ITransferEngine> Engines { get; } = [];

        public List<ITransferObserver> Observers { get; } = [];

        public List<IAccountProvider> AccountProviders { get; } = [];

        public List<Action<IReadOnlyDictionary<string, string>>> SettingChecks { get; } = [];

        public Dictionary<string, Action<IReadOnlyDictionary<string, string>>> EntryChecks { get; } = new(StringComparer.Ordinal);

        public List<(PluginAction Action, Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<string>> Run)> Actions { get; } = [];

        public List<(PluginPage Page, Func<PageRequest, CancellationToken, Task<PageResponse>> Show)> Pages { get; } = [];

        public List<Func<CancellationToken, Task>> Work { get; } = [];

        public void AddResolver(TransferResolver resolver)
        {
            ArgumentNullException.ThrowIfNull(resolver);
            if (resolver.Sources == null && resolver.Targets == null)
            {
                throw new ArgumentException($"The resolver {resolver.Name} resolves neither links nor destinations", nameof(resolver));
            }
            if (resolver.Name.Length > 0)
            {
                ArgumentException.ThrowIfNullOrEmpty(resolver.Title);
            }
            else if (resolver.HandlesAutomatically != null)
            {
                throw new ArgumentException("A resolver without a name takes its links by itself, always", nameof(resolver));
            }
            Resolvers.Add(resolver);
        }

        public void AddStorageKind(StorageKind kind)
        {
            ArgumentNullException.ThrowIfNull(kind);
            ArgumentException.ThrowIfNullOrEmpty(kind.Kind);
            StorageKinds.Add(kind);
        }

        public void AddEngine(ITransferEngine engine)
        {
            ArgumentNullException.ThrowIfNull(engine);
            Engines.Add(engine);
        }

        public void AddObserver(ITransferObserver observer)
        {
            ArgumentNullException.ThrowIfNull(observer);
            Observers.Add(observer);
        }

        public void AddAccountProvider(IAccountProvider provider)
        {
            ArgumentNullException.ThrowIfNull(provider);
            AccountProviders.Add(provider);
        }

        public void AddSettings(SettingSet settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            naqel.Settings.Define(settings.Settings);
            if (settings.Check is { } check)
            {
                SettingChecks.Add(check);
            }
        }

        public void AddSettingGroup(SettingGroup group)
        {
            ArgumentNullException.ThrowIfNull(group);
            ArgumentException.ThrowIfNullOrEmpty(group.Key);
            naqel.Settings.DefineGroup(group);
        }

        public void AddAction(PluginAction action, Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<string>> run)
        {
            ArgumentNullException.ThrowIfNull(action);
            ArgumentException.ThrowIfNullOrEmpty(action.Key);
            ArgumentNullException.ThrowIfNull(run);
            if (action.EntryKind != null && !naqel.EntryKinds.Any(kind => kind.Kind == action.EntryKind))
            {
                throw new ArgumentException($"The action {action.Key} is for the kind of entry {action.EntryKind}, which isn't added", nameof(action));
            }
            if (Actions.Exists(known => known.Action.Key == action.Key && known.Action.EntryKind == action.EntryKind))
            {
                throw new ArgumentException($"The action {action.Key} is added already", nameof(action));
            }
            Actions.Add((action, run));
        }

        public void AddEntryKind(EntryKind kind, Action<IReadOnlyDictionary<string, string>>? check = null)
        {
            ArgumentNullException.ThrowIfNull(kind);
            ArgumentException.ThrowIfNullOrEmpty(kind.Kind);
            naqel.Entries.Define(kind);
            if (check != null)
            {
                EntryChecks[kind.Kind] = check;
            }
        }

        public void AddPage(PluginPage page, Func<PageRequest, CancellationToken, Task<PageResponse>> show)
        {
            ArgumentNullException.ThrowIfNull(page);
            ArgumentException.ThrowIfNullOrEmpty(page.Key);
            ArgumentException.ThrowIfNullOrEmpty(page.Title);
            ArgumentNullException.ThrowIfNull(show);
            if (Pages.Exists(known => known.Page.Key == page.Key))
            {
                throw new ArgumentException($"The page {page.Key} is added already", nameof(page));
            }
            Pages.Add((page, show));
        }

        public void AddBackgroundWork(Func<CancellationToken, Task> run)
        {
            ArgumentNullException.ThrowIfNull(run);
            Work.Add(run);
        }
    }
}
