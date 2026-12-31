using System.Text.Json;
using Microsoft.Data.Sqlite;
using Naqel.Application;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Server.Tests;

// The contracts: installing, turning off and updating plugins, their settings, entries, actions and pages
public sealed partial class NaqelContractTests
{
    [Fact]
    public async Task A_plugins_own_work_starts_with_naqel_and_ends_before_its_disposed_as_naqel_stops()
    {
        InstallTestPlugin();
        var life = Path.Combine(Data, "plugin-data", "Naqel.TestPlugin", "life.txt");
        var naqel = await StartAsync();
        await Eventually.Async(() => File.Exists(life), "its work started");

        await StopAsync(naqel);

        Assert.Equal(["started with 0 transfers", "stopped", "disposed"], await File.ReadAllLinesAsync(life, Token));
    }

    [Theory]
    [InlineData("https://example.test/plugin", "https://example.test/plugin")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("not a link", null)]
    public async Task A_plugin_says_its_licence_and_its_home_page_only_where_thats_on_the_web(string? address, string? shown)
    {
        InstallTestPlugin(homePage: address);
        var naqel = await StartAsync();

        var plugin = (await naqel.Plugins.ListAsync(Token)).Single(plugin => plugin.Id == "Naqel.TestPlugin");

        Assert.Equal(("MIT", shown), (plugin.License, plugin.HomePage?.OriginalString));
    }

    [Fact]
    public async Task A_plugin_that_fails_when_asked_about_a_link_leaves_it_to_the_others_and_is_listed_with_why()
    {
        InstallTestPlugin();
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.faulty", registry => registry.AddResolver(new TransferResolver { Sources = new FaultySchemeResolver() })));
        await FolderAsync(naqel, "downloads", Downloads);
        Assert.Null((await naqel.Plugins.ListAsync(Token)).Single(plugin => plugin.Id == "Naqel.TestPlugin").LastFault);

        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("faulty:file")) { Destination = ToDownloads }, Token);

        Assert.Equal("naqel", transfer.Engine);
        var fault = (await naqel.Plugins.ListAsync(Token)).Single(plugin => plugin.Id == "Naqel.TestPlugin").LastFault;
        Assert.Equal(("CanHandle", "It can't say"), (fault?.Doing, fault?.Reason));
    }

    [Fact]
    public async Task Plugins_speak_the_language_naqels_settings_choose_from_when_it_starts_and_as_it_changes()
    {
        InstallTestPlugin();
        var locales = Path.Combine(Data, "plugins", "Naqel.TestPlugin", "locales");
        Directory.CreateDirectory(locales);
        File.WriteAllText(Path.Combine(locales, "de.json"), """{ "messages": { "greeting": "Hallo von Naqel {version}" } }""");
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);

        async Task<string> GreetingAsync(INaqel running, string folder)
        {
            var transfer = await running.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:localized")) { Destination = new Uri($"location://downloads/{folder}/") }, Token);
            await CompletedAsync(running, transfer.Id);
            return File.ReadAllText(Path.Combine(Downloads, folder, "localized.txt"));
        }

        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { Language = "de" }, Token);
        Assert.Equal("de: Hallo von Naqel 1.2.3-test", await GreetingAsync(naqel, "changed"));
        await StopAsync(naqel);

        var again = await StartAsync();
        Assert.Equal("de: Hallo von Naqel 1.2.3-test", await GreetingAsync(again, "started"));
        await again.Settings.SetAsync((await again.Settings.GetAsync(Token)) with { Language = "en-GB" }, Token);
        Assert.Equal("en-GB: Hello from Naqel 1.2.3-test, 2 files", await GreetingAsync(again, "english"));
    }

    [Fact]
    public async Task An_observer_that_fails_is_a_warning_and_fails_nothing_else()
    {
        using var warnings = new TraceWarnings();
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.failing", registry => registry.AddObserver(new FailingObserver())));
        await FolderAsync(naqel, "downloads", Downloads);

        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = ToDownloads }, Token);

        await CompletedAsync(naqel, transfer.Id);
        await Eventually.Async(
            () => warnings.Messages.Contains($"{typeof(FailingObserver).FullName} failed (OnEventAsync, Completed of transfer {transfer.Id}), which Naqel goes on without: The service couldn't be reached"),
            "the observer's failure was a warning");
    }

    private sealed class FailingObserver : ITransferObserver
    {
        public Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken) =>
            transferEvent.Kind == TransferEventKind.Completed ? throw new HttpRequestException("The service couldn't be reached") : Task.CompletedTask;
    }

    // The warnings traced while it lives, from anywhere in the process
    private sealed class TraceWarnings : System.Diagnostics.TraceListener
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _messages = new();

        public TraceWarnings() => System.Diagnostics.Trace.Listeners.Add(this);

        public IReadOnlyCollection<string> Messages => _messages;

        public override void TraceEvent(System.Diagnostics.TraceEventCache? eventCache, string source, System.Diagnostics.TraceEventType eventType, int id, string? message)
        {
            if (eventType == System.Diagnostics.TraceEventType.Warning && message != null)
            {
                _messages.Enqueue(message);
            }
        }

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
        }

        protected override void Dispose(bool disposing)
        {
            System.Diagnostics.Trace.Listeners.Remove(this);
            base.Dispose(disposing);
        }
    }

    [Fact]
    public async Task A_plugin_whose_engine_cant_start_doesnt_keep_naqel_from_starting()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        const string plugin = "Naqel.TestPlugin";
        await naqel.Plugins.SetSettingsAsync(plugin, new Dictionary<string, string?> { ["greeting"] = "no engine" }, Token);
        await StopAsync(naqel);

        naqel = await StartAsync();

        var listed = Assert.Single(await naqel.Plugins.ListAsync(Token), listed => listed.Id == plugin);
        Assert.Equal((PluginStatus.Failed, "Couldn't be loaded: its engine idle-naqel.testplugin couldn't start: Told not to start"), (listed.Status, listed.Problem));
        Assert.Equal(["naqel"], (await naqel.Engines.ListAsync(Token)).Select(engine => engine.Name));
    }

    [Fact]
    public async Task A_plugins_settings_that_cant_be_saved_change_none_of_them()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        const string plugin = "Naqel.TestPlugin";
        await RefuseAsync("fail");

        await Assert.ThrowsAnyAsync<Exception>(() => naqel.Plugins.SetSettingsAsync(plugin, new Dictionary<string, string?> { ["greeting"] = "hi", ["fail"] = "false" }, Token));

        Assert.Empty(await DatabaseColumnAsync($"SELECT Value FROM Settings WHERE Scope = '{plugin}'"));
    }

    [Fact]
    public async Task The_plugins_translations_are_served_for_a_language_from_their_catalogs_by_plugin_id()
    {
        InstallTestPlugin();
        var locales = Path.Combine(Data, "plugins", "Naqel.TestPlugin", "locales");
        Directory.CreateDirectory(locales);
        File.WriteAllText(Path.Combine(locales, "de.json"), """{ "settings": { "greeting": { "title": "Gruß", "description": "Was {name} sagt" } } }""");
        // A catalog that isn't one is left out, and the plugin shows in its English there
        File.WriteAllText(Path.Combine(locales, "fr.json"), "[\"not a catalog\"]");
        var naqel = await StartAsync();

        var german = await naqel.Plugins.GetTranslationsAsync("de-AT", Token);

        var translations = Assert.Single(german);
        Assert.Equal("Naqel.TestPlugin", translations.Key);
        Assert.Equal(new Dictionary<string, string> { ["settings.greeting.title"] = "Gruß", ["settings.greeting.description"] = "Was {name} sagt" }, translations.Value);
        Assert.Empty(await naqel.Plugins.GetTranslationsAsync("fr", Token));
        Assert.Empty(await naqel.Plugins.GetTranslationsAsync("ar", Token));
    }

    [Fact]
    public async Task After_two_starts_it_didnt_get_through_naqel_starts_without_the_plugins_that_arent_its_own()
    {
        InstallTestPlugin();
        InstallTestPlugin("Naqel.Plugin.Test");
        // As the catalog leaves one from Naqel's own account on nuget.org
        await File.WriteAllTextAsync(Path.Combine(Data, "plugins", "Naqel.Plugin.Test", ".origin.json"), """{"Official":true}""", Token);
        // As two starts left it that a plugin ended before Naqel could do anything about it
        await File.WriteAllTextAsync(Path.Combine(Data, "starting"), "2", Token);

        var naqel = await StartAsync();
        var plugins = await naqel.Plugins.ListAsync(Token);
        // As it says to load it
        await naqel.Plugins.DisableAsync("Naqel.TestPlugin", Token);
        await naqel.Plugins.EnableAsync("Naqel.TestPlugin", Token);
        var turnedOn = (await naqel.Plugins.ListAsync(Token)).Single(plugin => plugin.Id == "Naqel.TestPlugin");
        await StopAsync(naqel);

        Assert.Equal(PluginStatus.Loaded, plugins.Single(plugin => plugin.Id == "Naqel.Plugin.Test").Status);
        var left = plugins.Single(plugin => plugin.Id == "Naqel.TestPlugin");
        Assert.Equal((PluginStatus.Failed, "plugins.leftOut"), (left.Status, left.ProblemKey));
        Assert.Equal(PluginStatus.Loaded, turnedOn.Status);
        // It stopped in order, so the next start has everything again
        naqel = await StartAsync();
        Assert.Equal(PluginStatus.Loaded, (await naqel.Plugins.ListAsync(Token)).Single(plugin => plugin.Id == "Naqel.TestPlugin").Status);
    }

    [Fact]
    public async Task Plugins_are_listed_installed_and_removed_at_once_and_built_in_ones_cant_be_removed()
    {
        InstallTestPlugin();
        Directory.CreateDirectory(Path.Combine(Data, "plugins", "Broken"));
        InstallTestPlugin("Old.Plugin", PluginPackages.NextMajor);
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Other.Plugin", "2.0.0", category: PluginCategories.Storage);
        var naqel = await StartAsync();
        await using var events = new EventRecorder(naqel);
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);

        var plugins = await naqel.Plugins.ListAsync(Token);
        var builtIn = Assert.Single(plugins, plugin => plugin.Id == NaqelApp.BuiltInId);
        Assert.True(builtIn.BuiltIn);
        var test = Assert.Single(plugins, plugin => plugin.Id == "Naqel.TestPlugin");
        Assert.Equal((PluginStatus.Loaded, "1.0.0", false, null), (test.Status, test.Version, test.BuiltIn, test.Category));
        // Its settings and lists have a page of their own in the UIs; the built-in registrations have none
        Assert.True(test.HasSettings);
        Assert.False(builtIn.HasSettings);
        var broken = Assert.Single(plugins, plugin => plugin.Id == "Broken");
        Assert.Equal(PluginStatus.Failed, broken.Status);
        Assert.NotNull(broken.Problem);
        Assert.Equal(("plugins.didntLoad", broken.Problem), (broken.ProblemKey, $"Couldn't be loaded: {broken.ProblemArguments!["reason"]}"));
        // Built for other contracts, it's said in words the UIs translate
        var old = Assert.Single(plugins, plugin => plugin.Id == "Old.Plugin");
        Assert.Equal((PluginStatus.Failed, "plugins.otherContract"), (old.Status, old.ProblemKey));
        Assert.Equal((PluginPackages.NextMajor, PluginPackages.Current), (old.ProblemArguments!["built"], old.ProblemArguments["current"]));
        Assert.Equal($"Incompatible with this version of Naqel (needs plugin API {PluginPackages.NextMajor}, supported {PluginPackages.Current})", old.Problem);

        var found = Assert.Single((await naqel.Plugins.SearchAsync("", Token)).Packages);
        Assert.Equal(("Other.Plugin", "2.0.0", "storage", true), (found.Id, found.Version, found.Category, found.Compatible));
        await naqel.Plugins.InstallAsync("Other.Plugin", cancellationToken: Token);
        await naqel.Plugins.RemoveAsync("Naqel.TestPlugin", Token);

        plugins = await naqel.Plugins.ListAsync(Token);
        Assert.DoesNotContain(plugins, plugin => plugin.Id == "Naqel.TestPlugin");
        Assert.False(Directory.Exists(Path.Combine(Data, "plugins", "Naqel.TestPlugin")));
        var other = Assert.Single(plugins, plugin => plugin.Id == "Other.Plugin");
        Assert.Equal((PluginStatus.Loaded, "2.0.0", "storage", null), (other.Status, other.Version, other.Category, other.PendingVersion));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Plugins.RemoveAsync(NaqelApp.BuiltInId, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Plugins.DisableAsync(NaqelApp.BuiltInId, Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Plugins.RemoveAsync("Never.Installed", Token)));
        // Naqel's own folders beside the plugins' aren't plugins
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Plugins.RemoveAsync(".pending", Token)));
        await events.WaitForAsync<PluginsChanged>(_ => true, "the plugins changed");
    }

    [Fact]
    public async Task An_installed_plugins_update_is_its_newest_version_built_for_this_naqel_until_it_is_installed()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "1.0.0");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "2.0.0");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "3.0.0", abstractions: PluginPackages.NextMinor);
        PluginPackages.Write(feed, "Other.Plugin", "5.0.0");
        var naqel = await StartAsync();
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);
        await naqel.Plugins.InstallAsync("Naqel.TestPlugin", "1.0.0", feed, Token);

        var update = Assert.Single(await naqel.Plugins.GetUpdatesAsync(Token));

        Assert.Equal(("Naqel.TestPlugin", "2.0.0", true, feed), (update.Id, update.Version, update.Compatible, update.Source));
        await naqel.Plugins.InstallAsync("Naqel.TestPlugin", "2.0.0", cancellationToken: Token);
        Assert.Empty(await naqel.Plugins.GetUpdatesAsync(Token));
    }

    [Fact]
    public async Task A_source_nothing_was_installed_from_is_a_new_publisher_until_something_is()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Other.Plugin", "1.0.0", homePage: "https://example.test/", license: "MIT");
        PluginPackages.Write(feed, "Another.Plugin", "1.0.0");
        var naqel = await StartAsync();
        var gone = Path.Combine(_temp, "gone");
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed), new PluginSource("Gone", gone)] }, Token);

        var before = await naqel.Plugins.SearchAsync("", Token);
        await naqel.Plugins.InstallAsync("Other.Plugin", cancellationToken: Token);
        var after = await naqel.Plugins.SearchAsync("", Token);

        Assert.Equal([("Another.Plugin", false, true), ("Other.Plugin", false, true)],
            before.Packages.OrderBy(package => package.Id).Select(package => (package.Id, package.Official, package.NewPublisher)));
        Assert.All(after.Packages, package => Assert.False(package.NewPublisher));
        Assert.Equal([gone], before.UnreachableSources);
        var other = before.Packages.Single(package => package.Id == "Other.Plugin");
        Assert.Equal(("https://example.test/", "MIT"), (other.HomePage?.OriginalString, other.License));
        Assert.False((await naqel.Plugins.ListAsync(Token)).Single(plugin => plugin.Id == "Other.Plugin").Official);
    }

    [Fact]
    public async Task A_plugin_of_the_users_own_is_installed_from_a_file_again_and_again_and_updated_by_no_source()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "My.Plugin", "2.0.0");
        var naqel = await StartAsync();
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);
        await using var events = new EventRecorder(naqel);

        // As its project is built, in its folder; and once more after it was built anew in the same version
        var installed = await naqel.Plugins.InstallFileAsync(PluginPackages.Zip("My.Plugin", folder: "net10.0/"), Token);
        await events.WaitForAsync<PluginsChanged>(_ => true, "the plugins changed");
        var again = await naqel.Plugins.InstallFileAsync(PluginPackages.Zip("My.Plugin", extraFiles: new Dictionary<string, byte[]> { ["readme.txt"] = [1] }), Token);

        Assert.Equal(("My.Plugin", "1.0.0", PluginStatus.Loaded, true, false), (installed.Id, installed.Version, installed.Status, installed.Local, installed.Official));
        Assert.Equal((PluginStatus.Loaded, null, true), (again.Status, again.PendingVersion, File.Exists(Path.Combine(Data, "plugins", "My.Plugin", "readme.txt"))));
        Assert.Empty(await naqel.Plugins.GetUpdatesAsync(Token));
        // The catalog says that another's would take its place, and does it when it's chosen
        var found = Assert.Single((await naqel.Plugins.SearchAsync("", Token)).Packages);
        Assert.True(found.ReplacesAnother);
        await naqel.Plugins.InstallAsync(found.Id, found.Version, found.Source, Token);
        Assert.False(Assert.Single((await naqel.Plugins.SearchAsync("", Token)).Packages).ReplacesAnother);
        var replaced = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "My.Plugin");
        Assert.Equal(("2.0.0", false), (replaced.Version, replaced.Local));
    }

    [Fact]
    public async Task A_file_that_isnt_a_plugin_is_refused_with_why()
    {
        var naqel = await StartAsync();

        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.InstallFileAsync(new MemoryStream([1, 2, 3]), Token));
        var builtIn = await CodeOfAsync(() => naqel.Plugins.InstallFileAsync(PluginPackages.Zip(NaqelApp.BuiltInId), Token));

        Assert.Equal((NaqelErrorCode.InvalidArgument, "Can't install this plugin: it's neither a NuGet package nor a ZIP file"), (refused.Code, refused.Message));
        Assert.Equal(NaqelErrorCode.InvalidArgument, builtIn);
    }

    [Fact]
    public async Task A_plugin_source_turned_off_isnt_searched()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Other.Plugin", "2.0.0");
        var naqel = await StartAsync();
        var off = new PluginSource("Feed", feed) { Enabled = false };

        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [off] }, Token);

        Assert.Empty((await naqel.Plugins.SearchAsync("", Token)).Packages);
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [off with { Enabled = true }] }, Token);
        Assert.Equal("Other.Plugin", Assert.Single((await naqel.Plugins.SearchAsync("", Token)).Packages).Id);
    }

    [Fact]
    public async Task The_engines_are_naqels_own_and_those_of_plugins_listed_again_as_plugins_come_and_go()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "1.0.0");
        var naqel = await StartAsync();
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);
        await using var events = new EventRecorder(naqel);

        var own = Assert.Single(await naqel.Engines.ListAsync(Token));
        Assert.Equal(("naqel", "Direct", null), (own.Name, own.Title, own.PluginId));
        Assert.Empty(own.Facts);
        Assert.True(own.Capabilities.Pause);
        Assert.False(own.Capabilities.Seeding);

        await naqel.Plugins.InstallAsync("Naqel.TestPlugin", cancellationToken: Token);
        await events.WaitForAsync<EnginesChanged>(_ => true, "the engines changed as the plugin came");
        // A plugin's engine is offered new transfers before Naqel's own
        var engines = await naqel.Engines.ListAsync(Token);
        Assert.Equal(
            [("idle-naqel.testplugin", "Idle", "Naqel.TestPlugin"), ("naqel", "Direct", null)],
            engines.Select(engine => (engine.Name, engine.Title, engine.PluginId)));
        // Its facts come with it, and as they change, next to the transfers' progress
        Assert.Equal(["Idle", null], engines[0].Facts.Select(fact => fact.Text));
        var facts = await events.WaitForAsync<EnginesProgressed>(e => e.Engines.Any(engine => engine.Name == "idle-naqel.testplugin"), "the engine's facts were told");
        Assert.Equal(engines[0].Facts, Assert.Single(facts.Engines).Facts);

        var before = events.Events.OfType<EnginesChanged>().Count();
        await naqel.Plugins.DisableAsync("Naqel.TestPlugin", Token);
        await events.WaitForAsync<EnginesChanged>(_ => events.Events.OfType<EnginesChanged>().Count() > before, "the engines changed as the plugin went");
        Assert.Equal(["naqel"], (await naqel.Engines.ListAsync(Token)).Select(engine => engine.Name));
    }

    [Fact]
    public async Task A_plugin_installed_while_naqel_runs_works_at_once_and_one_turned_off_stays_off_until_turned_on()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "1.0.0");
        var naqel = await StartAsync();
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);
        await FolderAsync(naqel, "downloads", Downloads);
        var greeting = new AddTransferRequest(new Uri("greeting:world")) { Destination = ToDownloads };

        await naqel.Plugins.InstallAsync("Naqel.TestPlugin", cancellationToken: Token);
        var transfer = await naqel.Transfers.AddAsync(greeting, Token);
        await CompletedAsync(naqel, transfer.Id);
        await naqel.Plugins.DisableAsync("Naqel.TestPlugin", Token);
        var whileOff = await CodeOfAsync(() => naqel.Transfers.AddAsync(greeting, Token));
        await StopAsync(naqel);
        naqel = await StartAsync();
        var afterRestart = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
        await naqel.Plugins.EnableAsync("Naqel.TestPlugin", Token);
        var again = await naqel.Transfers.AddAsync(greeting, Token);
        await CompletedAsync(naqel, again.Id);

        Assert.Equal("hello", File.ReadAllText(Path.Combine(Downloads, "world.txt")));
        Assert.Equal(NaqelErrorCode.UnsupportedLink, whileOff);
        Assert.Equal((PluginStatus.Disabled, "1.0.0"), (afterRestart.Status, afterRestart.Version));
        Assert.Equal(PluginStatus.Loaded, Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin").Status);
    }

    [Fact]
    public async Task A_plugin_a_running_transfer_uses_cant_be_removed_updated_or_turned_off_until_the_transfer_stops_running()
    {
        InstallTestPlugin();
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "2.0.0");
        var naqel = await StartAsync();
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);
        await FolderAsync(naqel, "downloads", Downloads);
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:forever")) { Destination = ToDownloads }, Token);
        await Eventually.Async(() => naqel.Transfers.GetAsync(transfer.Id, Token).Result.State == TransferStatus.Transferring, "the transfer transfers");

        var removing = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.RemoveAsync("Naqel.TestPlugin", Token));
        var updating = await CodeOfAsync(() => naqel.Plugins.InstallAsync("Naqel.TestPlugin", cancellationToken: Token));
        var disabling = await CodeOfAsync(() => naqel.Plugins.DisableAsync("Naqel.TestPlugin", Token));
        var meanwhile = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
        await naqel.Transfers.PauseAsync(transfer.Id, Token);
        await naqel.Plugins.InstallAsync("Naqel.TestPlugin", cancellationToken: Token);
        var updated = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
        await naqel.Plugins.RemoveAsync("Naqel.TestPlugin", Token);

        Assert.Equal(NaqelErrorCode.InvalidState, removing.Code);
        Assert.Contains("greeting:forever", removing.Message, StringComparison.Ordinal);
        Assert.Equal((NaqelErrorCode.InvalidState, NaqelErrorCode.InvalidState), (updating, disabling));
        Assert.Equal((PluginStatus.Loaded, "1.0.0"), (meanwhile.Status, meanwhile.Version));
        Assert.Equal((PluginStatus.Loaded, "2.0.0"), (updated.Status, updated.Version));
        Assert.DoesNotContain(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
    }

    [Fact]
    public async Task The_plugins_the_host_names_load_on_its_first_start_and_one_removed_stays_removed()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "1.0.0");
        PluginPackages.Write(feed, "Other.Plugin", "1.0.0");
        Task<INaqel> StartNamedAsync() => StartAsync(sources: [new PluginSource("Feed", feed)], plugins: ["Naqel.TestPlugin", "Gone.Plugin"]);
        var naqel = await StartNamedAsync();
        await FolderAsync(naqel, "downloads", Downloads);

        var first = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => !plugin.BuiltIn);
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:world")) { Destination = ToDownloads }, Token);
        await CompletedAsync(naqel, transfer.Id);
        var offered = (await naqel.Plugins.SearchAsync("", Token)).Packages;
        await naqel.Plugins.RemoveAsync("Naqel.TestPlugin", Token);
        await StopAsync(naqel);
        naqel = await StartNamedAsync();

        Assert.Equal(("Naqel.TestPlugin", PluginStatus.Loaded, "1.0.0"), (first.Id, first.Status, first.Version));
        // Who named some isn't offered any
        Assert.True((await naqel.Settings.GetAsync(Token)).PluginsOffered);
        // Who it's from was the host's choice, so the user isn't asked about them
        Assert.All(offered, package => Assert.False(package.NewPublisher));
        Assert.All(await naqel.Plugins.ListAsync(Token), plugin => Assert.True(plugin.BuiltIn));
    }

    [Fact]
    public async Task The_plugins_that_came_with_the_app_load_on_its_first_start_and_one_removed_stays_removed_but_is_offered()
    {
        PluginPackages.Write(Included, "Naqel.TestPlugin", "1.0.0");
        var naqel = await StartAsync();

        var first = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => !plugin.BuiltIn);
        var offersAny = (await naqel.Settings.GetAsync(Token)).PluginsOffered;
        await naqel.Plugins.RemoveAsync("Naqel.TestPlugin", Token);
        await StopAsync(naqel);
        naqel = await StartAsync();

        Assert.Equal(("Naqel.TestPlugin", PluginStatus.Loaded, "1.0.0", true), (first.Id, first.Status, first.Version, offersAny));
        Assert.All(await naqel.Plugins.ListAsync(Token), plugin => Assert.True(plugin.BuiltIn));
        var offered = Assert.Single((await naqel.Plugins.SearchAsync("", Token)).Packages);
        Assert.Equal(("Naqel.TestPlugin", true, true, false), (offered.Id, offered.Included, offered.Official, offered.NewPublisher));
    }

    [Fact]
    public async Task A_plugins_settings_are_checked_reach_the_plugin_and_secret_ones_are_never_shown_or_kept_plain()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await using var events = new EventRecorder(naqel);

        var settings = await naqel.Plugins.GetSettingsAsync("Naqel.TestPlugin", Token);
        var greeting = Assert.Single(settings, setting => setting.Definition.Key == "greeting");
        Assert.Equal(("hello", false, "words"), (greeting.Value, greeting.IsSet, greeting.Definition.Group));
        var plugin = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
        var group = Assert.Single(plugin.SettingGroups);
        Assert.Equal(("words", "Words", "What it says"), (group.Key, group.Title, group.Description));

        await naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = "hi", ["token"] = "t0ken-value" }, Token);
        await events.WaitForAsync<PluginsChanged>(_ => true, "the plugins changed");
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:world")) { Destination = ToDownloads }, Token);
        await CompletedAsync(naqel, transfer.Id);

        Assert.Equal("hi", File.ReadAllText(Path.Combine(Downloads, "world.txt")));
        var token = Assert.Single(await naqel.Plugins.GetSettingsAsync("Naqel.TestPlugin", Token), setting => setting.Definition.Key == "token");
        Assert.Equal((null, true), (token.Value, token.IsSet));
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT Value FROM Settings"), value => value.Contains("t0ken", StringComparison.Ordinal));
        // Nothing is kept when one value isn't valid, or the plugin refuses them together
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = "hey", ["fail"] = "maybe" }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = "hey", ["colour"] = "blue" }, Token)));
        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = "hey!", ["token"] = null }, Token));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "plugins.settingsRefused", "Not saved: A greeting doesn't shout"), (refused.Code, refused.Key, refused.Message));
        var kept = await naqel.Plugins.GetSettingsAsync("Naqel.TestPlugin", Token);
        Assert.Equal(("hi", true), (kept.Single(setting => setting.Definition.Key == "greeting").Value, kept.Single(setting => setting.Definition.Key == "token").IsSet));
        // A null returns one to its default, and leaves the others as they are
        await naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = null }, Token);
        kept = await naqel.Plugins.GetSettingsAsync("Naqel.TestPlugin", Token);
        Assert.Equal(("hello", false, true), (kept.Single(setting => setting.Definition.Key == "greeting").Value, kept.Single(setting => setting.Definition.Key == "greeting").IsSet, kept.Single(setting => setting.Definition.Key == "token").IsSet));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Plugins.GetSettingsAsync("Not.Loaded", Token)));
        // An id is the same however it's written, as NuGet has it
        await naqel.Plugins.SetSettingsAsync("naqel.testplugin", new Dictionary<string, string?> { ["greeting"] = "in any case" }, Token);
        foreach (var id in new[] { "Naqel.TestPlugin", "NAQEL.TESTPLUGIN" })
        {
            Assert.Equal("in any case", (await naqel.Plugins.GetSettingsAsync(id, Token)).Single(setting => setting.Definition.Key == "greeting").Value);
        }
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Plugins.SetSettingsAsync("Not.Loaded", new Dictionary<string, string?>(), Token)));
    }

    [Fact]
    public async Task A_plugins_page_shows_its_view_answers_its_buttons_with_what_is_typed_and_hands_over_links()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        const string Plugin = "Naqel.TestPlugin";
        var page = Assert.Single(Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == Plugin).Pages);
        Assert.Equal(("echo", "Echo", PageIcon.Search, "Says words back", false), (page.Key, page.Title, page.Icon, page.Description, page.Live));

        // Shown first, from its fields' defaults: a field and its buttons
        var shown = await naqel.Plugins.ShowPageAsync(Plugin, "echo", new PageRequest(), Token);
        Assert.Equal(("text", "hello"), (Assert.Single(Assert.IsType<FieldsBlock>(shown.View!.Blocks[0]).Fields).Key, ((FieldsBlock)shown.View.Blocks[0]).Fields[0].Default));
        var buttons = Assert.IsType<ActionsBlock>(shown.View.Blocks[1]).Actions;
        Assert.Equal([("say", ActionKind.Primary), ("fail", ActionKind.Secondary)], buttons.Select(button => (button.Key, button.Kind)));
        Assert.Empty(shown.Links);

        // A button, with what's typed: a row for each word, each with a button of its own
        var said = await naqel.Plugins.ShowPageAsync(Plugin, "echo", new PageRequest { Action = "say", Values = new Dictionary<string, string> { ["text"] = "good morning" } }, Token);
        var table = Assert.IsType<TableBlock>(said.View!.Blocks[2]);
        Assert.Equal([("good", 4.0), ("morning", 7.0)], table.Rows.Select(row => (row.Id, row.Cells[1].Number!.Value)));
        Assert.True(table.Selectable);
        Assert.Equal([("add", "It's said out loud.", false), ("copy", null, true)], table.Actions.Select(action => (action.Key, action.Confirm, action.Copies)));
        Assert.Equal(["\"good\"", "\"morning\""], table.Rows.Select(row => row.CopyTexts["copy"]));
        // A row's button, pressed for two of them, which hands over their links and who they're for, keeping what's shown
        var added = await naqel.Plugins.ShowPageAsync(Plugin, "echo", new PageRequest { Action = "add", Rows = ["good", "morning"] }, Token);
        Assert.Equal((null, "Handed over good and morning", "courier"), (added.View, added.Message, added.Resolver));
        Assert.Equal([new Uri("greeting:good"), new Uri("greeting:morning")], added.Links);

        // What it refuses and what fails say why, and what isn't there isn't found
        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.ShowPageAsync(Plugin, "echo", new PageRequest { Action = "say", Values = new Dictionary<string, string> { ["text"] = " " } }, Token));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "plugins.pageFailed", "Failed: Say something"), (refused.Code, refused.Key, refused.Message));
        var failed = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.ShowPageAsync(Plugin, "echo", new PageRequest { Action = "fail" }, Token));
        Assert.Equal((NaqelErrorCode.Failed, "plugins.pageFailed", "Failed: It failed on purpose"), (failed.Code, failed.Key, failed.Message));
        var missing = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.ShowPageAsync(Plugin, "nothing", new PageRequest(), Token));
        Assert.Equal((NaqelErrorCode.NotFound, "plugins.noPage"), (missing.Code, missing.Key));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Plugins.ShowPageAsync("Not.Loaded", "echo", new PageRequest(), Token)));
    }

    [Fact]
    public async Task A_plugins_page_about_an_account_is_there_only_while_signed_in_and_knows_the_transfers_there_are()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        const string Plugin = "Naqel.TestPlugin";
        async Task<IEnumerable<string>> PagesAsync() => Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == Plugin).Pages.Select(page => page.Key);
        Assert.Equal(["echo"], await PagesAsync());

        var signingIn = naqel.Accounts.SignInAsync("cloud", cancellationToken: Token);
        await Eventually.Async(() => naqel.Prompts.ListAsync(Token).Result.Count == 1, "it prompts");
        await naqel.Prompts.RespondAsync((await naqel.Prompts.ListAsync(Token))[0].Id, FakeAccountProvider.Response("code-alice"), Token);
        var account = await signingIn;
        Assert.Equal(["echo", "deliveries"], await PagesAsync());

        // Whoever added them
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:world")) { Destination = ToDownloads }, Token);
        var shown = await naqel.Plugins.ShowPageAsync(Plugin, "deliveries", new PageRequest(), Token);
        Assert.Equal([(transfer.Id, "greeting:world")], Assert.IsType<TableBlock>(Assert.Single(shown.View!.Blocks)).Rows.Select(row => (row.Id, row.Cells[0].Text!)));

        await naqel.Accounts.SignOutAsync(account.Service, account.Id, Token);
        Assert.Equal(["echo"], await PagesAsync());
    }

    [Fact]
    public async Task A_plugins_actions_run_with_the_values_typed_and_the_secrets_kept_and_say_what_happened()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        const string Plugin = "Naqel.TestPlugin";
        var plugin = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == Plugin);
        Assert.Equal([("say", null, "words"), ("try", "greeter", null)], plugin.Actions.Select(action => (action.Key, action.EntryKind, action.Group)));
        await naqel.Plugins.SetSettingsAsync(Plugin, new Dictionary<string, string?> { ["token"] = "t0ken-value" }, Token);

        // What's typed, saved or not, with the secret kept
        var said = await naqel.Plugins.RunActionAsync(Plugin, "say", new RunPluginActionRequest { Settings = new Dictionary<string, string> { ["greeting"] = "hey" } }, Token);
        Assert.Equal("Said hey with a token", said.Message);
        Assert.Equal("hello", (await naqel.Plugins.GetSettingsAsync(Plugin, Token)).Single(setting => setting.Definition.Key == "greeting").Value);
        // A secret typed as empty has none, and a setting not typed is as it's kept
        said = await naqel.Plugins.RunActionAsync(Plugin, "say", new RunPluginActionRequest { Settings = new Dictionary<string, string> { ["token"] = "" } }, Token);
        Assert.Equal("Said hello", said.Message);

        // Checked as saving them would be, and what fails says why
        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.RunActionAsync(Plugin, "say", new RunPluginActionRequest { Settings = new Dictionary<string, string> { ["greeting"] = "hey!" } }, Token));
        // Refused as the action failing, as nothing's being saved
        Assert.Equal((NaqelErrorCode.InvalidArgument, "plugins.actionFailed", "Failed: A greeting doesn't shout"), (refused.Code, refused.Key, refused.Message));
        var failed = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.RunActionAsync(Plugin, "say", new RunPluginActionRequest { Settings = new Dictionary<string, string> { ["greeting"] = "silence" } }, Token));
        Assert.Equal((NaqelErrorCode.Failed, "plugins.actionFailed", "Failed: Nothing to say"), (failed.Code, failed.Key, failed.Message));
        Assert.Equal("plugins.noAction", await KeyOfAsync(() => naqel.Plugins.RunActionAsync(Plugin, "dance", new RunPluginActionRequest(), Token)));
        // An entry's action needs its kind
        Assert.Equal("plugins.noAction", await KeyOfAsync(() => naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest(), Token)));

        // An entry's, with an entry not added yet, and with one kept, whose secret counts where it isn't typed again
        var tried = await naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest { EntryKind = "greeter", Settings = new Dictionary<string, string> { ["words"] = "hi" } }, Token);
        Assert.Equal("hi", tried.Message);
        Assert.Equal("settings.needed", await KeyOfAsync(() => naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest { EntryKind = "greeter", Settings = new Dictionary<string, string> { ["words"] = "hi", ["style"] = "signed" } }, Token)));
        Assert.Equal("plugins.actionFailed", await KeyOfAsync(() => naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest { EntryKind = "greeter", Settings = new Dictionary<string, string> { ["words"] = "hi!" } }, Token)));
        var signed = await naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Signed")
        {
            Settings = new Dictionary<string, string> { ["words"] = "hi", ["style"] = "signed", ["signature"] = "s3cret" }
        }, Token);
        tried = await naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest { EntryKind = "greeter", EntryId = signed.Id, Settings = new Dictionary<string, string> { ["words"] = "hey", ["style"] = "signed" } }, Token);
        Assert.Equal("hey (6 signed)", tried.Message);
        Assert.Equal("plugins.noEntry", await KeyOfAsync(() => naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest { EntryKind = "greeter", EntryId = "gone", Settings = new Dictionary<string, string> { ["words"] = "hi" } }, Token)));
    }

    [Fact]
    public async Task A_plugins_entries_are_checked_reach_the_plugin_keep_their_secrets_and_survive_a_restart()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await using var events = new EventRecorder(naqel);
        const string Plugin = "Naqel.TestPlugin";

        var kind = Assert.Single(Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == Plugin).EntryKinds);
        Assert.Equal(("greeter", "Greeter", "words, style, signature"), (kind.Kind, kind.Title, string.Join(", ", kind.Settings.Select(setting => setting.Key))));
        Assert.Equal(("Signed", "style", "signed"), (kind.Settings[1].ChoiceTitles["signed"], kind.Settings[2].VisibleWhen!.Key, Assert.Single(kind.Settings[2].VisibleWhen!.Values)));
        Assert.Empty(await naqel.Plugins.ListEntriesAsync(Plugin, Token));

        // Plain, a signature doesn't apply and isn't kept; signed, it's needed, kept encrypted and never shown
        var plain = await naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", " Plain ")
        {
            Settings = new Dictionary<string, string> { ["words"] = "good morning", ["signature"] = "unused" }
        }, Token);
        Assert.Equal(("Plain", 0), (plain.Name, plain.Secrets.Count));
        Assert.Equal(new Dictionary<string, string> { ["words"] = "good morning", ["style"] = "plain" }, plain.Settings);
        Assert.Equal("settings.needed", await KeyOfAsync(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Signed")
        {
            Settings = new Dictionary<string, string> { ["words"] = "regards", ["style"] = "signed" }
        }, Token)));
        var signed = await naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Signed")
        {
            Settings = new Dictionary<string, string> { ["words"] = "regards", ["style"] = "signed", ["signature"] = "s3cret-name" }
        }, Token);
        Assert.Equal(new Dictionary<string, string> { ["words"] = "regards", ["style"] = "signed" }, signed.Settings);
        Assert.Equal(["signature"], signed.Secrets);
        await events.WaitForAsync<PluginsChanged>(_ => true, "the plugins changed");

        // Checked as its kind's settings say, and by the plugin
        Assert.Equal("plugins.entryName", await KeyOfAsync(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", " ") { Settings = new Dictionary<string, string> { ["words"] = "hi" } }, Token)));
        Assert.Equal("plugins.noEntryKind", await KeyOfAsync(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("waver", "Wave"), Token)));
        Assert.Equal("settings.choice", await KeyOfAsync(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Odd") { Settings = new Dictionary<string, string> { ["words"] = "hi", ["style"] = "odd" } }, Token)));
        Assert.Equal("settings.unknown", await KeyOfAsync(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Odd") { Settings = new Dictionary<string, string> { ["words"] = "hi", ["colour"] = "blue" } }, Token)));
        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Loud") { Settings = new Dictionary<string, string> { ["words"] = "hi!" } }, Token));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "plugins.entryRefused", "Not saved: A greeter doesn't shout"), (refused.Code, refused.Key, refused.Message));

        async Task<string> GreetAsync(INaqel running, string name, string folder)
        {
            var transfer = await running.Transfers.AddAsync(new AddTransferRequest(new Uri($"greeting:{name}")) { Destination = new Uri($"location://downloads/{folder}/") }, Token);
            await CompletedAsync(running, transfer.Id);
            return File.ReadAllText(Path.Combine(Downloads, folder, $"{name}.txt"));
        }

        Assert.Equal("good morning", await GreetAsync(naqel, "Plain", "plain"));
        Assert.Equal("regards s3cret-name", await GreetAsync(naqel, "Signed", "signed"));
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT coalesce(Secrets, '') FROM PluginEntries"), value => value.Contains("s3cret", StringComparison.Ordinal));

        // A change keeps the secret it isn't given, and the plugin has it at once and after a restart
        var changed = await naqel.Plugins.UpdateEntryAsync(Plugin, signed.Id, new UpdatePluginEntryRequest("Signed")
        {
            Settings = new Dictionary<string, string> { ["words"] = "kind regards", ["style"] = "signed" }
        }, Token);
        Assert.Equal((signed.Id, "signature"), (changed.Id, Assert.Single(changed.Secrets)));
        Assert.Equal("kind regards s3cret-name", await GreetAsync(naqel, "Signed", "changed"));
        await StopAsync(naqel);

        var again = await StartAsync();
        Assert.Equal(["Plain", "Signed"], (await again.Plugins.ListEntriesAsync(Plugin, Token)).Select(entry => entry.Name));
        Assert.Equal("kind regards s3cret-name", await GreetAsync(again, "Signed", "restarted"));

        // Plain again, the signature no longer applies, and is gone
        var unsigned = await again.Plugins.UpdateEntryAsync(Plugin, signed.Id, new UpdatePluginEntryRequest("Signed")
        {
            Settings = new Dictionary<string, string> { ["words"] = "bye" }
        }, Token);
        Assert.Empty(unsigned.Secrets);
        await again.Plugins.RemoveEntryAsync(Plugin, plain.Id, Token);
        Assert.Equal([signed.Id], (await again.Plugins.ListEntriesAsync(Plugin, Token)).Select(entry => entry.Id));
        Assert.Equal("plugins.noEntry", await KeyOfAsync(() => again.Plugins.RemoveEntryAsync(Plugin, plain.Id, Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => again.Plugins.UpdateEntryAsync(Plugin, plain.Id, new UpdatePluginEntryRequest("Plain"), Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => again.Plugins.ListEntriesAsync("Not.Loaded", Token)));
    }
}
