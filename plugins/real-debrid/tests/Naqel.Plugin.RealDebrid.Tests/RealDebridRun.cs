using System.Globalization;
using Naqel.Files;
using Naqel.Http;
using Naqel.Manager;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Plugins.Testing;

namespace Naqel.Plugin.RealDebrid.Tests;

/// <summary>
/// The plugin in a real manager with Naqel's own engine, as the app runs it, against a fake Real-Debrid, with a clock the
/// test moves on and a folder of its own to save into.
/// </summary>
internal sealed class RealDebridRun : IAsyncDisposable
{
    // English as it writes dates in Britain
    private readonly FakeNaqel _naqel = new() { Environment = { Language = "en-GB" } };
    private readonly MemoryTransferStore _transfers = new();
    private readonly MemorySecretStore _secrets = new();
    private TransferManager? _manager;
    private LoadedPlugin? _plugin;

    private RealDebridRun()
    {
        Directory.CreateDirectory(Data);
        Client = new HttpClient(Service, disposeHandler: false);
    }

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "NaqelRealDebridTests", Guid.NewGuid().ToString("N"));

    public string Data => Path.Combine(Folder, "data");

    public string Output => Path.Combine(Folder, "out");

    public FakeRealDebrid Service { get; } = new();

    public ManualTime Time { get; } = new();

    public HttpClient Client { get; }

    public FakeSettings Settings => _naqel.Settings;

    public PluginRegistrations Plugin => _plugin!.Registrations;

    public NaqelEngine Engine { get; private set; } = null!;

    public TransferManager Manager => _manager!;

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Starts it, signed in as <paramref name="accounts"/>, whose tokens are good.</summary>
    public static async Task<RealDebridRun> StartAsync(params string[] accounts)
    {
        var run = new RealDebridRun();
        await run.StartManagerAsync();
        foreach (var account in accounts)
        {
            await run.SignInAsync(account);
        }
        return run;
    }

    /// <summary>Starts the manager anew on what the last one kept, as after a restart.</summary>
    public async Task RestartAsync()
    {
        await Manager.DisposeAsync();
        await StartManagerAsync();
    }

    public async Task<AccountInfo> SignInAsync(string name)
    {
        Service.User = name;
        Service.Allowed = true;
        var signingIn = Manager.Accounts.SignInAsync("real-debrid", cancellationToken: Token);
        await AdvanceUntilAsync(() => signingIn.IsCompleted, "signed in");
        Service.Allowed = false;
        return await signingIn;
    }

    private async Task StartManagerAsync()
    {
        var accounts = new LateAccounts();
        var host = new PluginHost(new PluginHostOptions { PluginsDirectory = Path.Combine(Folder, "plugins"), DataDirectory = Path.Combine(Folder, "plugin-data") });
        var transport = new HttpTransport(Client);
        host.AddBuiltIn("real-debrid", registry => RealDebridPlugin.Register(registry, new Context(this, accounts, new HttpDownloads(transport)), Client, Time));
        // What takes the links where the plugin doesn't
        host.AddBuiltIn("http", registry => registry.AddResolver(new TransferResolver { Sources = new HttpSourceResolver(transport, describe: false), Role = ResolverRole.Protocol }));
        var set = await host.LoadAsync(Token);
        _plugin = set.Plugins[0];
        var engineOptions = new NaqelEngineOptions();
        engineOptions.TransferOptions = engineOptions.TransferOptions with
        {
            BufferSize = 1_000,
            MinSplitPartSize = 1_000,
            ProgressInterval = TimeSpan.FromMilliseconds(10),
            Retry = engineOptions.TransferOptions.Retry with { InitialDelay = TimeSpan.Zero }
        };
        set.ApplyTo(engineOptions);
        engineOptions.SourceResolvers.Add(new FileSourceResolver());
        engineOptions.TargetResolvers.Add(new FileTargetResolver());
        Engine = new NaqelEngine(engineOptions);
        var options = new TransferManagerOptions { Store = _transfers, Secrets = _secrets, TimeProvider = Time };
        options.Engines.Add(Engine);
        set.ApplyTo(options);
        _manager = new TransferManager(options);
        accounts.Accounts = _manager.Accounts;
        await _manager.StartAsync(Token);
    }

    /// <summary>Whether the links of a transfer are kept.</summary>
    public bool KeepsLinksOf(string transferId) => _secrets.GetAsync($"naqel.transfer:{transferId}", "links", Token).GetAwaiter().GetResult() != null;

    /// <summary>What it registered to be chosen.</summary>
    public TransferResolver Resolver => Plugin.AddedResolvers.Single();

    public Task<TransferInfo> AddAsync(string link, int connections = 1, string? resolver = null, string? files = null) =>
        Manager.AddAsync(new Uri(link), new Uri(Output + Path.DirectorySeparatorChar), limits: new TransferLimits { MaxConnections = connections }, resolver: resolver,
            resolverSettings: files == null ? null : new Dictionary<string, IReadOnlyDictionary<string, string>> { ["real-debrid"] = new Dictionary<string, string> { ["files"] = files } }, cancellationToken: Token);

    /// <summary>What the page of the account answers: as it opens, or with a button pressed for rows.</summary>
    public Task<PageResponse> ShowPageAsync(string? action = null, string[]? rows = null, string filter = "all", string name = "") =>
        _plugin!.ShowPageAsync(AccountPage.Key, new PageRequest { Action = action, Rows = rows ?? [], Values = new Dictionary<string, string> { [AccountPage.FilterField] = filter, [AccountPage.NameField] = name } }, Token);

    /// <summary>What the plugin's action answers.</summary>
    public Task<string> CheckAccountAsync() => _plugin!.RunActionAsync(_plugin.Actions.Single(action => action.Key == "check"), new Dictionary<string, string>(), Token);

    public Task<PluginView?> InspectAsync(string link, string? resolver = null) => Manager.Resolvers.Match(new Uri(link), name: resolver).InspectAsync(new Uri(link), new Dictionary<string, string>(), Token);

    public async Task<TransferInfo> StateAsync(string transferId, TransferStatus state)
    {
        await UntilAsync(() => Manager.Find(transferId)!.State == state, $"the transfer is {state}", () => $"{Manager.Find(transferId)!.State}, {Manager.Find(transferId)!.Error?.Message}");
        return Manager.Find(transferId)!;
    }

    public static async Task UntilAsync(Func<bool> condition, string because, Func<string>? now = null)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.True(i < 3_000, $"Timed out waiting until {because}; it's {now?.Invoke()}");
            await Task.Delay(5, Token);
        }
    }

    /// <summary>Moves the clock on in seconds until something came of it.</summary>
    public Task AdvanceUntilAsync(Func<bool> condition, string because) => UntilAsync(() =>
    {
        if (condition())
        {
            return true;
        }
        Time.Advance(TimeSpan.FromSeconds(1));
        return false;
    }, because);

    /// <summary>The files saved, by their paths, with what they hold.</summary>
    public Dictionary<string, byte[]> Saved => !Directory.Exists(Output) ? [] :
        Directory.GetFiles(Output, "*", SearchOption.AllDirectories).ToDictionary(file => Path.GetRelativePath(Output, file).Replace(Path.DirectorySeparatorChar, '/'), File.ReadAllBytes);

    public static byte[] Content(int length, int seed = 1)
    {
        var content = new byte[length];
        new Random(seed).NextBytes(content);
        return content;
    }

    public async ValueTask DisposeAsync()
    {
        await Manager.DisposeAsync();
        Client.Dispose();
        Service.Dispose();
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // A file may still be open on a failing test
        }
    }

    // The plugin registers before the manager with the accounts exists, as in the app
    private sealed class LateAccounts : IAccounts
    {
        public IAccounts? Accounts { get; set; }

        public IReadOnlyList<AccountInfo> OfService(string service) => Accounts?.OfService(service) ?? [];

        public Task<string> GetTokenAsync(string service, string accountId, bool refresh, CancellationToken cancellationToken) =>
            Accounts!.GetTokenAsync(service, accountId, refresh, cancellationToken);
    }

    // The manager's, which exists after the plugin registered
    private sealed class TransferList(RealDebridRun run) : ITransfers
    {
        public IReadOnlyList<TransferInfo> All => run._manager?.Transfers ?? [];

        public Task<TransferInfo> AddAsync(NewTransfer transfer, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    // Naqel as a test has it, but for what's the manager's
    private sealed class Context(RealDebridRun run, IAccounts accounts, IDownloads downloads) : IPluginContext
    {
        public PluginManifest Manifest { get; } = new() { Id = "Naqel.Plugin.RealDebrid" };
        public IPluginSettings Settings => run.Settings;
        public IPluginEntries Entries => run._naqel.Entries;
        public IAccounts Accounts => accounts;
        public IWebsites Websites => run._naqel.Websites;
        public ITransfers Transfers => new TransferList(run);
        public IDownloads Downloads => downloads;
        public string DataDirectory => run.Data;
        public IAppEnvironment Environment => run._naqel.Environment;
        public IPluginLocalizer Localizer => run._naqel.Localizer;
    }
}
