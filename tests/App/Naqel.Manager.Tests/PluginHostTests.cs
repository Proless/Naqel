using System.Runtime.Loader;
using System.Text.Json;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Plugins.Testing;

namespace Naqel.Manager.Tests;

/// <summary>
/// Loading plugins from a folder: each in a load context of its own, with the contracts shared with Naqel, in role
/// order, with settings, and with the plugins that can't load left out and explained.
/// </summary>
public sealed class PluginHostTests : IAsyncDisposable
{
    private static readonly string TestPlugin = Path.Combine(AppContext.BaseDirectory, "test-plugin", "Naqel.TestPlugin.dll");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelPluginTests", Guid.NewGuid().ToString("N"));
    private readonly List<TransferManager> _managers = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Plugins => Path.Combine(_temp, "plugins");

    private string Data => Path.Combine(_temp, "data");

    public async ValueTask DisposeAsync()
    {
        foreach (var manager in _managers)
        {
            await manager.DisposeAsync();
        }
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A loaded plugin's assembly stays open until the process ends
        }
    }

    private string Install(string folder, string? abstractions = null, string id = "Naqel.TestPlugin", string assembly = "Naqel.TestPlugin.dll", params string[] uses)
    {
        var directory = Path.Combine(Plugins, folder);
        Directory.CreateDirectory(directory);
        File.Copy(TestPlugin, Path.Combine(directory, "Naqel.TestPlugin.dll"));
        // A careless plugin brings its own copy of the contracts, which Naqel ignores
        File.Copy(typeof(INaqelPlugin).Assembly.Location, Path.Combine(directory, "Naqel.Plugins.dll"));
        var manifest = new PluginManifest { Id = id, Name = "Test plugin", Version = "1.0.0", ApiVersion = abstractions ?? Fakes.PluginPackages.Current, Assembly = assembly, Uses = uses };
        File.WriteAllText(Path.Combine(directory, PluginManifest.FileName), JsonSerializer.Serialize(manifest));
        return directory;
    }

    private PluginHost Host(ISettingsStore? settings = null, TimeProvider? time = null) =>
        new(new PluginHostOptions { PluginsDirectory = Plugins, DataDirectory = Data, Settings = settings ?? new MemorySettingsStore(), TimeProvider = time ?? TimeProvider.System });

    private async Task<TransferManager> StartAsync(PluginSet set, PluginHost host)
    {
        var engineOptions = new NaqelEngineOptions();
        set.ApplyTo(engineOptions);
        engineOptions.TargetResolvers.Add(new FileTargetResolver());
        var options = new TransferManagerOptions();
        options.Engines.Add(new NaqelEngine(engineOptions));
        set.ApplyTo(options);
        var manager = new TransferManager(options);
        _managers.Add(manager);
        host.Bind(manager.Accounts);
        await manager.StartAsync(Token);
        return manager;
    }

    private static async Task<TransferInfo> CompletedAsync(TransferManager manager, string transferId)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (true)
        {
            var transfer = manager.Find(transferId)!;
            if (transfer.State is TransferStatus.Completed or TransferStatus.Failed)
            {
                Assert.True(transfer.State == TransferStatus.Completed, transfer.Error?.Message);
                return transfer;
            }
            await Task.Delay(5, timeout.Token);
        }
    }

    private Uri Output => new(Path.Combine(_temp, "out") + Path.DirectorySeparatorChar);

    [Fact]
    public async Task A_plugin_gets_the_accounts_of_the_services_it_signs_in_to_and_no_others()
    {
        Install("Naqel.TestPlugin");
        var host = Host();
        var set = await host.LoadAsync(Token);
        var accounts = new FakeAccounts();
        accounts.Add(new AccountInfo("cloud", "alice", "Alice"), "alices");
        accounts.Add(new AccountInfo("elsewhere", "bob", "Bob"), "bobs");
        host.Bind(accounts);
        var greetings = Assert.Single(set.SourceResolvers, resolver => resolver.CanResolve(new Uri("greeting:whoami")));

        var file = Assert.IsType<ResolvedSource>(await greetings.ResolveAsync(new Uri("greeting:whoami"), new ResolveContext(), Token).FirstAsync(Token));

        Assert.Equal("alice.txt", file.Info!.Name);
        var refused = await Assert.ThrowsAsync<KeyNotFoundException>(async () => await greetings.ResolveAsync(new Uri("greeting:nosy"), new ResolveContext(), Token).FirstAsync(Token));
        Assert.Equal("The plugin doesn't sign in to elsewhere", refused.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_a_plugin_that_says_it_uses_the_website_accounts_gets_them(bool says)
    {
        Install("Naqel.TestPlugin", uses: says ? [PluginUses.WebsiteAccounts] : []);
        var websites = new Websites();
        var host = new PluginHost(new PluginHostOptions { PluginsDirectory = Plugins, DataDirectory = Data, Settings = new MemorySettingsStore(), Websites = websites });
        var set = await host.LoadAsync(Token);
        host.Bind(new FakeAccounts());
        var greetings = Assert.Single(set.SourceResolvers, resolver => resolver.CanResolve(new Uri("greeting:websites")));

        var asked = greetings.ResolveAsync(new Uri("greeting:websites"), new ResolveContext(), Token).FirstAsync(Token);

        if (says)
        {
            Assert.Equal("site.test.txt", Assert.IsType<ResolvedSource>(await asked).Info!.Name);
        }
        else
        {
            Assert.Contains("<NaqelPluginUses>", (await Assert.ThrowsAsync<InvalidOperationException>(async () => await asked)).Message, StringComparison.Ordinal);
        }
        Assert.Equal(says ? 1 : 0, websites.Asked);
    }

    private sealed class Websites : IWebsites
    {
        public int Asked { get; private set; }

        public Task<IReadOnlyList<WebsiteSignIn>> GetSignInsAsync(CancellationToken cancellationToken)
        {
            Asked++;
            return Task.FromResult<IReadOnlyList<WebsiteSignIn>>([new WebsiteSignIn("site.test")]);
        }

        public Task RenewAsync(IReadOnlyList<WebsiteSignIn> given, IReadOnlyList<WebsiteCookie> cookies, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [Fact]
    public async Task A_plugin_learns_naqels_version_and_language_and_speaks_it_from_its_catalogs_as_it_changes()
    {
        var directory = Install("Naqel.TestPlugin");
        Directory.CreateDirectory(Path.Combine(directory, "locales"));
        File.WriteAllText(Path.Combine(directory, "locales", "de.json"),
            """{ "messages": { "greeting": "Hallo von Naqel {version}, {count, plural, one {# Datei} other {# Dateien}}" } }""");
        File.WriteAllText(Path.Combine(directory, "locales", "ar.json"),
            """{ "messages": { "greeting": "مرحبًا من Naqel {version}، {count, plural, zero {لا ملفات} one {ملف واحد} two {ملفان} few {# ملفات} many {# ملفًا} other {# ملف}}" } }""");
        var environment = new AppEnvironment("9.8.7-test", "de-AT");
        var host = new PluginHost(new PluginHostOptions { PluginsDirectory = Plugins, DataDirectory = Data, Environment = environment });
        var manager = await StartAsync(await host.LoadAsync(Token), host);
        var changes = 0;
        environment.LanguageChanged += () => changes++;

        async Task<string> GreetingAsync(string name)
        {
            var transfer = await manager.AddAsync(new Uri("greeting:localized"), new Uri(Output, $"{name}/"), cancellationToken: Token);
            await CompletedAsync(manager, transfer.Id);
            return File.ReadAllText(Path.Combine(_temp, "out", name, "localized.txt"));
        }

        // A regional tag gets its language's catalog, with its plurals
        Assert.Equal("de-AT: Hallo von Naqel 9.8.7-test, 2 Dateien", await GreetingAsync("german"));
        // A language it has no catalog for gets its English
        environment.SetLanguage("fr");
        Assert.Equal("fr: Hello from Naqel 9.8.7-test, 2 files", await GreetingAsync("french"));
        // Right to left, a text argument keeps its own direction
        environment.SetLanguage("ar");
        Assert.Equal("ar: مرحبًا من Naqel \u20689.8.7-test\u2069، ملفان", await GreetingAsync("arabic"));
        environment.SetLanguage("ar");
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task Resolvers_without_a_name_are_asked_sites_first_and_only_one_with_a_name_can_be_chosen()
    {
        var (protocol, site, chosen) = (new FileSourceResolver(), new FileSourceResolver(), new FileSourceResolver());
        var targets = new FileTargetResolver();
        var host = Host();
        host.AddBuiltIn("naqel.builtin", registry =>
        {
            registry.AddResolver(new TransferResolver { Sources = protocol, Targets = targets, Role = ResolverRole.Protocol });
            registry.AddResolver(new TransferResolver("courier", "Courier") { Sources = chosen });
            registry.AddResolver(new TransferResolver { Sources = site });
            // What's asked of one can't be of the other
            Assert.Throws<ArgumentException>(() => registry.AddResolver(new TransferResolver()));
            Assert.Throws<ArgumentException>(() => registry.AddResolver(new TransferResolver("nameless") { Sources = chosen }));
            Assert.Throws<ArgumentException>(() => registry.AddResolver(new TransferResolver { Sources = chosen, HandlesAutomatically = _ => false }));
        });

        var set = await host.LoadAsync(Token);

        Assert.Equal([site, protocol], set.SourceResolvers);
        Assert.Equal([targets], set.TargetResolvers);
        Assert.Same(chosen, Assert.Single(set.AddedResolvers).Sources);
    }

    [Fact]
    public async Task A_plugin_loads_in_a_context_of_its_own_and_its_resolver_and_observer_work_in_transfers()
    {
        Install("Naqel.TestPlugin");
        var host = Host();

        var set = await host.LoadAsync(Token);
        var manager = await StartAsync(set, host);
        var transfer = await manager.AddAsync(new Uri("greeting:world"), Output, cancellationToken: Token);
        await CompletedAsync(manager, transfer.Id);

        var plugin = Assert.Single(set.Plugins);
        Assert.Empty(set.Failures);
        Assert.Equal("Naqel.TestPlugin", plugin.Manifest.Id);
        var resolver = Assert.Single(set.SourceResolvers);
        // Its own context, but the contracts are Naqel's: the resolver is the ISourceResolver Naqel knows
        Assert.NotSame(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(resolver.GetType().Assembly));
        Assert.Same(typeof(ISourceResolver).Assembly, resolver.GetType().GetInterface(nameof(ISourceResolver))!.Assembly);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(_temp, "out", "world.txt")));
        var events = Path.Combine(Data, "Naqel.TestPlugin", "events.txt");
        await EventuallyAsync(() => ReadShared(events).Contains("Completed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_sites_resolver_comes_before_a_protocols_whatever_registered_first()
    {
        Install("Naqel.TestPlugin");
        var host = Host();
        var builtIn = new FileSourceResolver();
        host.AddBuiltIn("naqel.builtin", registry => registry.AddResolver(new TransferResolver { Sources = builtIn, Role = ResolverRole.Protocol }));

        var set = await host.LoadAsync(Token);

        Assert.Equal(2, set.SourceResolvers.Count);
        Assert.Equal("GreetingResolver", set.SourceResolvers[0].GetType().Name);
        Assert.Same(builtIn, set.SourceResolvers[1]);
        Assert.Equal(["naqel.builtin", "Naqel.TestPlugin"], set.Plugins.Select(plugin => plugin.Manifest.Id));
    }

    [Fact]
    public async Task A_plugin_reads_its_settings_and_hears_when_they_change()
    {
        Install("Naqel.TestPlugin");
        var settings = new RecordingSettingsStore();
        await settings.SetAsync("Naqel.TestPlugin", [new("greeting", "hi")], Token);
        var host = Host(settings);

        var set = await host.LoadAsync(Token);
        var plugin = Assert.Single(set.Plugins);
        var changed = new List<string>();
        plugin.Settings.Changed += changed.Add;
        var manager = await StartAsync(set, host);
        var first = await manager.AddAsync(new Uri("greeting:first"), Output, cancellationToken: Token);
        await CompletedAsync(manager, first.Id);
        await host.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = "hey" }, Token);
        var second = await manager.AddAsync(new Uri("greeting:second"), Output, cancellationToken: Token);
        await CompletedAsync(manager, second.Id);

        // Changed together, it hears of each once all are kept
        var seen = new List<string?>();
        plugin.Settings.Changed += _ => seen.Add(plugin.Settings.GetValue("fail"));
        await host.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["token"] = "t0ken", ["fail"] = "true" }, Token);

        Assert.Equal(["greeting", "fail", "token"], plugin.SettingDefinitions.Select(definition => definition.Key));
        Assert.Equal("hi", File.ReadAllText(Path.Combine(_temp, "out", "first.txt")));
        Assert.Equal("hey", File.ReadAllText(Path.Combine(_temp, "out", "second.txt")));
        Assert.Equal(["greeting", "token", "fail"], changed);
        Assert.Equal(["true", "true"], seen);
        Assert.Equal("hey", (await settings.GetAllAsync("Naqel.TestPlugin", Token))["greeting"]);
        // The store hears which values are secret, so it can keep them encrypted
        Assert.Equal([("greeting", false), ("greeting", false), ("token", true), ("fail", false)], settings.Kept);
    }

    [Fact]
    public async Task A_plugins_groups_and_actions_are_its_own_and_an_entrys_action_needs_its_kind()
    {
        var host = Host();
        host.AddBuiltIn("naqel.grouped", registry =>
        {
            registry.AddSettingGroup(new SettingGroup("network", "Network"));
            registry.AddAction(new PluginAction("test", "Test"), (_, _) => Task.FromResult("Tested"));
        });
        var set = await host.LoadAsync(Token);
        var plugin = Assert.Single(set.Plugins);
        Assert.Equal(["network"], plugin.SettingGroups.Select(group => group.Key));
        Assert.Equal("Tested", await plugin.RunActionAsync(Assert.Single(plugin.Actions), new Dictionary<string, string>(), Token));

        foreach (var register in new Action<IPluginRegistry>[]
        {
            registry => registry.AddAction(new PluginAction("test", "Test") { EntryKind = "webhook" }, (_, _) => Task.FromResult("")),
            registry =>
            {
                registry.AddSettingGroup(new SettingGroup("network", "Network"));
                registry.AddSettingGroup(new SettingGroup("network", "Again"));
            },
            registry =>
            {
                registry.AddAction(new PluginAction("test", "Test"), (_, _) => Task.FromResult(""));
                registry.AddAction(new PluginAction("test", "Again"), (_, _) => Task.FromResult(""));
            },
        })
        {
            var refusing = Host();
            refusing.AddBuiltIn("naqel.refused", register);
            await Assert.ThrowsAsync<ArgumentException>(() => refusing.LoadAsync(Token));
        }
    }

    [Fact]
    public async Task A_resolver_to_choose_resolves_links_or_destinations()
    {
        var host = Host();
        host.AddBuiltIn("naqel.added", registry => registry.AddResolver(new TransferResolver("files", "Files") { Sources = new Naqel.Files.FileSourceResolver() }));
        var set = await host.LoadAsync(Token);
        Assert.Equal("files", Assert.Single(set.AddedResolvers).Name);
        // It's only for those it's chosen for
        Assert.Empty(set.SourceResolvers);

        var refusing = Host();
        refusing.AddBuiltIn("naqel.refused", registry => registry.AddResolver(new TransferResolver("nothing", "Nothing")));
        await Assert.ThrowsAsync<ArgumentException>(() => refusing.LoadAsync(Token));
    }

    [Fact]
    public async Task A_plugins_pages_are_its_own_each_of_a_key_and_a_title_of_its_own()
    {
        var host = Host();
        host.AddBuiltIn("naqel.paged", registry =>
        {
            registry.AddPage(new PluginPage("search", "Search", PageIcon.Search), (request, _) =>
                Task.FromResult(new PageResponse { Message = $"{request.Action}:{request.Values.GetValueOrDefault("query")}" }));
            registry.AddPage(new PluginPage("feeds", "Feeds", PageIcon.Feed) { Live = true }, (_, _) => Task.FromResult(new PageResponse()));
        });
        var plugin = Assert.Single((await host.LoadAsync(Token)).Plugins);
        Assert.Equal([("search", false), ("feeds", true)], plugin.Pages.Select(page => (page.Key, page.Live)));
        var response = await plugin.ShowPageAsync("search", new PageRequest { Action = "find", Values = new Dictionary<string, string> { ["query"] = "cats" } }, Token);
        Assert.Equal("find:cats", response.Message);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => plugin.ShowPageAsync("nothing", new PageRequest(), Token));

        foreach (var register in new Action<IPluginRegistry>[]
        {
            registry => registry.AddPage(new PluginPage("", "Untitled key", PageIcon.Page), (_, _) => Task.FromResult(new PageResponse())),
            registry => registry.AddPage(new PluginPage("blank", "", PageIcon.Page), (_, _) => Task.FromResult(new PageResponse())),
            registry =>
            {
                registry.AddPage(new PluginPage("search", "Search", PageIcon.Search), (_, _) => Task.FromResult(new PageResponse()));
                registry.AddPage(new PluginPage("search", "Again", PageIcon.Search), (_, _) => Task.FromResult(new PageResponse()));
            },
        })
        {
            var refusing = Host();
            refusing.AddBuiltIn("naqel.refused", register);
            await Assert.ThrowsAsync<ArgumentException>(() => refusing.LoadAsync(Token));
        }
    }

    private sealed class RecordingSettingsStore : ISettingsStore
    {
        private readonly MemorySettingsStore _inner = new();

        public List<(string Key, bool Secret)> Kept { get; } = [];

        public Task<IReadOnlyDictionary<string, string>> GetAllAsync(string scope, CancellationToken cancellationToken) => _inner.GetAllAsync(scope, cancellationToken);

        public Task SetAsync(string scope, IReadOnlyCollection<SettingChange> changes, CancellationToken cancellationToken)
        {
            Kept.AddRange(changes.Select(change => (change.Key, change.Secret)));
            return _inner.SetAsync(scope, changes, cancellationToken);
        }
    }

    [Fact]
    public async Task Plugins_that_cant_load_are_left_out_with_a_reason_and_the_others_load()
    {
        Install("Naqel.TestPlugin");
        Install("Newer", abstractions: Fakes.PluginPackages.NextMinor, id: "Newer");
        Install("Missing", id: "Missing", assembly: "Nothing.dll");
        Install("Outside", id: "Outside", assembly: "../Naqel.TestPlugin/Naqel.TestPlugin.dll");
        // Beside it, in a folder whose name starts as its own does
        Install("Naqel.Test", id: "Naqel.Test", assembly: "../Naqel.TestPlugin/Naqel.TestPlugin.dll");
        // Its data folder would be anywhere
        Install("Path", id: "../../Path");
        // The one with this id is in its folder already
        Install("copy", id: "Naqel.TestPlugin");
        Directory.CreateDirectory(Path.Combine(Plugins, "NoManifest"));
        File.WriteAllText(Path.Combine(Install("Broken", id: "Broken"), PluginManifest.FileName), "{ not json");
        Install("Failing", id: "Failing");
        // As a virus scanner may hold it for a moment
        using var held = new FileStream(Path.Combine(Install("Held", id: "Held"), "Naqel.TestPlugin.dll"), FileMode.Open, FileAccess.Read, FileShare.None);
        var settings = new MemorySettingsStore();
        await settings.SetAsync("Failing", [new("fail", "true")], Token);
        Directory.CreateDirectory(Path.Combine(Plugins, ".pending"));

        var set = await Host(settings).LoadAsync(Token);

        Assert.Equal(["Naqel.TestPlugin"], set.Plugins.Select(plugin => plugin.Manifest.Id));
        Assert.Single(set.SourceResolvers);
        var reasons = set.Failures.ToDictionary(failure => Path.GetFileName(failure.Directory), failure => failure.Problem.Message);
        Assert.Equal(["Broken", "Failing", "Held", "Missing", "Naqel.Test", "Newer", "NoManifest", "Outside", "Path", "copy"], reasons.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("isn't in its folder", reasons["Naqel.Test"], StringComparison.Ordinal);
        Assert.Contains("isn't in its folder", reasons["Outside"], StringComparison.Ordinal);
        Assert.Contains("version", reasons["Newer"], StringComparison.Ordinal);
        Assert.Contains("Nothing.dll", reasons["Missing"], StringComparison.Ordinal);
        Assert.Contains(PluginManifest.FileName, reasons["NoManifest"], StringComparison.Ordinal);
        Assert.Equal("Couldn't be loaded: Told to fail", reasons["Failing"]);
        Assert.Contains("../../Path", reasons["Path"], StringComparison.Ordinal);
        Assert.Equal("Its folder must be named Naqel.TestPlugin", reasons["copy"]);
    }

    [Fact]
    public async Task A_plugin_that_never_ends_registering_is_left_out_and_the_others_load()
    {
        Install("Endless", id: "Endless");
        Install("Naqel.TestPlugin");
        var settings = new MemorySettingsStore();
        await settings.SetAsync("Endless", [new("greeting", "endless")], Token);
        var time = new Fakes.ManualTime();

        var loading = Host(settings, time).LoadAsync(Token);
        await EventuallyAsync(() => ReadShared(Path.Combine(Data, "Endless", "life.txt")).Contains("registering", StringComparison.Ordinal));
        Assert.False(loading.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(30));
        var set = await loading.WaitAsync(TimeSpan.FromSeconds(30), Token);

        Assert.Equal(["Naqel.TestPlugin"], set.Plugins.Select(plugin => plugin.Manifest.Id));
        Assert.Equal("Didn't finish loading within 30 seconds", Assert.Single(set.Failures).Problem.Message);
    }

    [Fact]
    public async Task A_plugin_that_brings_what_another_did_is_left_out()
    {
        Install("Naqel.TestPlugin");
        var host = Host();
        host.AddBuiltIn("naqel.builtin", registry => registry.AddResolver(new TransferResolver("courier", "Courier") { Sources = new FileSourceResolver() }));

        var set = await host.LoadAsync(Token);

        Assert.Equal("courier is already provided by Naqel", Assert.Single(set.Failures).Problem.Message);
    }

    [Fact]
    public async Task Without_a_plugins_folder_only_what_the_host_built_in_loads()
    {
        var host = Host();
        host.AddBuiltIn("naqel.builtin", registry => registry.AddResolver(new TransferResolver { Sources = new FileSourceResolver(), Role = ResolverRole.Protocol }));

        var set = await host.LoadAsync(Token);

        Assert.Single(set.Plugins);
        Assert.Empty(set.Failures);
    }

    // Reads a file the plugin may be writing to meanwhile, or nothing while it can't be read
    private static string ReadShared(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return "";
        }
    }

    private static async Task EventuallyAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(5, timeout.Token);
        }
    }
}
