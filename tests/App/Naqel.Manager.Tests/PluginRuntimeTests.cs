using System.Runtime.CompilerServices;
using System.Text.Json;
using Naqel.Files;
using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// Plugins loading and unloading while Naqel runs: what they register joins and leaves the engine and the manager, a
/// plugin a running transfer uses isn't taken away, a turned-off plugin doesn't load, and an unloaded one leaves memory.
/// </summary>
public sealed class PluginRuntimeTests : IAsyncDisposable
{
    private const string Id = "Naqel.TestPlugin";
    private static readonly string TestPlugin = Path.Combine(AppContext.BaseDirectory, "test-plugin", "Naqel.TestPlugin.dll");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelRuntimeTests", Guid.NewGuid().ToString("N"));
    private readonly MemorySettingsStore _settings = new();
    private readonly Fakes.ManualTime _time = new();
    private TimeSpan _answersWithin = TimeSpan.FromSeconds(30);
    private TransferManager? _manager;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Plugins => Path.Combine(_temp, "plugins");

    private Uri Output => new(Path.Combine(_temp, "out") + Path.DirectorySeparatorChar);

    public async ValueTask DisposeAsync()
    {
        if (_manager != null)
        {
            await _manager.DisposeAsync();
        }
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort
        }
    }

    private string Install()
    {
        var directory = Path.Combine(Plugins, Id);
        Directory.CreateDirectory(directory);
        File.Copy(TestPlugin, Path.Combine(directory, "Naqel.TestPlugin.dll"));
        var manifest = new PluginManifest { Id = Id, Name = "Test plugin", Version = "1.0.0", ApiVersion = Fakes.PluginPackages.Current, Assembly = "Naqel.TestPlugin.dll" };
        File.WriteAllText(Path.Combine(directory, PluginManifest.FileName), JsonSerializer.Serialize(manifest));
        return directory;
    }

    // What the plugin wrote of itself, while it may be writing more
    private string[] Life
    {
        get
        {
            var file = Path.Combine(_temp, "data", Id, "life.txt");
            if (!File.Exists(file))
            {
                return [];
            }
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
    }

    private async Task<(PluginHost Host, PluginRuntime Runtime, TransferManager Manager)> StartAsync(params string[] disabled)
    {
        var host = new PluginHost(new PluginHostOptions
        {
            PluginsDirectory = Plugins,
            DataDirectory = Path.Combine(_temp, "data"),
            Settings = _settings,
            TimeProvider = _time,
            AnswersWithin = _answersWithin
        });
        var set = await host.LoadAsync(disabled, cancellationToken: Token);
        var engineOptions = new NaqelEngineOptions();
        set.ApplyTo(engineOptions);
        engineOptions.SourceResolvers.Add(new FileSourceResolver());
        engineOptions.TargetResolvers.Add(new FileTargetResolver());
        var engine = new NaqelEngine(engineOptions);
        var options = new TransferManagerOptions();
        options.Engines.Add(engine);
        set.ApplyTo(options);
        _manager = new TransferManager(options);
        host.Bind(_manager.Accounts);
        await _manager.StartAsync(Token);
        return (host, new PluginRuntime(host, _manager, engine), _manager);
    }

    private static Task StateAsync(TransferManager manager, string transferId, TransferStatus state) =>
        EventuallyAsync(() => manager.Find(transferId)?.State == state, $"transfer {transferId} is {state}");

    private static async Task EventuallyAsync(Func<bool> condition, string because)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            try
            {
                await Task.Delay(5, timeout.Token);
            }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested)
            {
                Assert.Fail($"Timed out waiting until {because}");
            }
        }
    }

    [Fact]
    public async Task A_plugin_loaded_while_naqel_runs_resolves_new_transfers_and_once_unloaded_doesnt()
    {
        var (host, runtime, manager) = await StartAsync();
        Assert.Empty(host.Current.SourceResolvers);
        Install();

        var plugin = await runtime.LoadAsync(Id, Token);
        var transfer = await manager.AddAsync(new Uri("greeting:world"), Output, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        await runtime.UnloadAsync(Id, cancellationToken: Token);

        Assert.NotNull(plugin);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(_temp, "out", "world.txt")));
        Assert.Empty(host.Current.Plugins);
        var refused = await Assert.ThrowsAsync<TransferException>(() => manager.AddAsync(new Uri("greeting:again"), Output, cancellationToken: Token));
        Assert.Equal(TransferErrorKind.Unsupported, refused.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_plugin_whose_engine_cant_start_failed_and_leaves_nothing_of_it_behind(bool whileRunning)
    {
        await _settings.SetAsync(Id, [new("greeting", "no engine")], Token);
        if (!whileRunning)
        {
            Install();
        }
        var (host, runtime, manager) = await StartAsync();
        if (whileRunning)
        {
            Install();
            Assert.Null(await runtime.LoadAsync(Id, Token));
        }
        else
        {
            Assert.True(await runtime.RejectFailedAsync());
        }

        var failure = Assert.Single(host.Current.Failures);
        Assert.Equal((Id, "Couldn't be loaded: its engine idle-naqel.testplugin couldn't start: Told not to start"), (failure.Manifest!.Id, failure.Problem.Message));
        Assert.Empty(host.Current.Plugins);
        Assert.Equal(["naqel"], manager.Engines.Select(engine => engine.Name));
        Assert.Equal(["naqel"], manager.Resolvers.All.Select(resolver => resolver.Name));
        await Assert.ThrowsAsync<TransferException>(() => manager.AddAsync(new Uri("greeting:world"), Output, cancellationToken: Token));
        // Naqel goes on without it, and its observers hear nothing more
        var transfer = await manager.AddAsync(new Uri("file://" + Path.Combine(Plugins, Id, PluginManifest.FileName)), Output, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        Assert.False(File.Exists(Path.Combine(_temp, "data", Id, "events.txt")));

        // Once it can, it loads as any other
        await _settings.SetAsync(Id, [new("greeting", "hi")], Token);
        Assert.NotNull(await runtime.LoadAsync(Id, Token));
        Assert.Empty(host.Current.Failures);
        Assert.Equal(["idle-naqel.testplugin", "naqel"], manager.Engines.Select(engine => engine.Name));
    }

    [Fact]
    public async Task A_loaded_plugins_files_arent_in_use_so_its_folder_can_be_deleted()
    {
        var folder = Install();
        var (host, _, _) = await StartAsync();
        Assert.Single(host.Current.Plugins);

        // On Windows a file loaded from its path couldn't be deleted while it's loaded
        Directory.Delete(folder, recursive: true);

        Assert.False(Directory.Exists(folder));
        Assert.False(host.Current.Plugins.Single().UsesNativeFiles);
    }

    [Fact]
    public async Task A_plugin_a_running_transfer_uses_cant_be_unloaded_until_the_transfer_stops_running()
    {
        Install();
        var (host, runtime, manager) = await StartAsync();
        var forever = await manager.AddAsync(new Uri("greeting:forever"), Output, cancellationToken: Token);
        await StateAsync(manager, forever.Id, TransferStatus.Transferring);

        var inUse = runtime.TransfersUsing(Id);
        var refused = await Assert.ThrowsAsync<PluginInUseException>(() => runtime.UnloadAsync(Id, cancellationToken: Token));
        // Refusing leaves the plugin as it was: it still resolves new transfers
        var other = await manager.AddAsync(new Uri("greeting:other"), Output, cancellationToken: Token);
        await StateAsync(manager, other.Id, TransferStatus.Completed);
        await manager.PauseAsync(forever.Id, Token);
        await runtime.UnloadAsync(Id, cancellationToken: Token);

        Assert.Equal([forever.Id], inUse.Select(transfer => transfer.Id));
        Assert.Equal([forever.Id], refused.Transfers.Select(transfer => transfer.Id));
        Assert.Empty(host.Current.Plugins);
    }

    [Fact]
    public async Task A_turned_off_plugin_doesnt_load_until_its_turned_on_and_can_be_turned_off_again()
    {
        Install();
        var (host, runtime, manager) = await StartAsync(Id);
        Assert.Empty(host.Current.Plugins);
        Assert.Equal([Id], host.Current.Disabled.Select(plugin => plugin.Id));

        await runtime.LoadAsync(Id, Token);
        var transfer = await manager.AddAsync(new Uri("greeting:on"), Output, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        await runtime.UnloadAsync(Id, disable: true, Token);

        Assert.Empty(host.Current.Plugins);
        Assert.Equal([Id], host.Current.Disabled.Select(plugin => plugin.Id));
    }

    [Fact]
    public async Task A_plugins_own_work_runs_from_when_naqel_is_ready_until_its_unloaded_and_then_its_disposed()
    {
        Install();
        var (_, runtime, _) = await StartAsync();
        Assert.Empty(Life);

        runtime.StartWork();
        await EventuallyAsync(() => Life.Length > 0, "its work started");
        await runtime.UnloadAsync(Id, cancellationToken: Token);

        Assert.Equal(["started with 0 transfers", "stopped", "disposed"], Life);
        // Loaded while Naqel runs, it starts by itself
        await runtime.LoadAsync(Id, Token);
        await EventuallyAsync(() => Life.Length == 4, "its work started again");
    }

    [Fact]
    public async Task A_plugins_own_work_goes_on_when_it_cant_be_unloaded()
    {
        Install();
        var (_, runtime, manager) = await StartAsync();
        runtime.StartWork();
        await EventuallyAsync(() => Life.Length > 0, "its work started");
        var transfer = await manager.AddAsync(new Uri("greeting:forever"), Output, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Transferring);

        await Assert.ThrowsAsync<PluginInUseException>(() => runtime.UnloadAsync(Id, cancellationToken: Token));

        Assert.Equal(["started with 0 transfers"], Life);
    }

    [Fact]
    public async Task A_plugins_own_work_is_run_again_when_unloading_it_failed_after_it_ended()
    {
        Install();
        var (host, runtime, _) = await StartAsync();
        runtime.StartWork();
        await EventuallyAsync(() => Life.Length > 0, "its work started");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.UnloadAsync(Id, cancellationToken: new CancellationToken(canceled: true)));

        await EventuallyAsync(() => Life.Length == 3, "its work started again");
        Assert.Equal(["started with 0 transfers", "stopped", "started with 0 transfers"], Life);
        Assert.Single(host.Current.Plugins);
    }

    [Fact]
    public async Task As_naqel_stops_the_plugins_work_ends_and_each_is_disposed_once()
    {
        Install();
        var (host, runtime, _) = await StartAsync();
        runtime.StartWork();
        await EventuallyAsync(() => Life.Length > 0, "its work started");

        await runtime.StopWorkAsync();
        Assert.Equal("stopped", Life[^1]);
        await host.DisposeAsync();
        await host.DisposeAsync();

        Assert.Equal(["started with 0 transfers", "stopped", "disposed"], Life);
    }

    [Fact]
    public async Task Work_that_fails_is_shown_with_its_plugin_which_goes_on()
    {
        await _settings.SetAsync(Id, [new("greeting", "clumsy")], Token);
        Install();
        var (host, runtime, manager) = await StartAsync();

        runtime.StartWork();

        var plugin = host.Current.Plugins.Single();
        await EventuallyAsync(() => plugin.LastFault != null, "its failure is known");
        Assert.Equal("It stumbled", plugin.LastFault!.Reason);
        var transfer = await manager.AddAsync(new Uri("greeting:world"), Output, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
    }

    [Fact]
    public async Task Work_that_crashes_on_a_thread_of_its_own_doesnt_end_naqel()
    {
        // As Naqel's programs do; .NET would end the tests' process too
        PluginGuard.SurviveCrashes();
        await _settings.SetAsync(Id, [new("greeting", "reckless")], Token);
        Install();
        var (host, runtime, _) = await StartAsync();

        runtime.StartWork();

        var plugin = host.Current.Plugins.Single();
        await EventuallyAsync(() => plugin.LastFault != null, "its crash is known");
        Assert.Equal("It crashed", plugin.LastFault!.Reason);
    }

    [Fact]
    public async Task A_plugin_that_doesnt_answer_is_left_out_until_it_did()
    {
        _answersWithin = TimeSpan.FromMilliseconds(100);
        await _settings.SetAsync(Id, [new("greeting", "speechless")], Token);
        Install();
        var (host, _, manager) = await StartAsync();
        var plugin = host.Current.Plugins.Single();

        await Assert.ThrowsAsync<TransferException>(() => manager.AddAsync(new Uri("greeting:world"), Output, cancellationToken: Token));

        Assert.True(plugin.Unresponsive);
        Assert.Equal("It didn't answer within 0.1 seconds", plugin.LastFault!.Reason);
        await host.SetSettingsAsync(Id, new Dictionary<string, string?> { ["greeting"] = "hi" }, Token);
        await EventuallyAsync(() => !plugin.Unresponsive, "it answered");
        var transfer = await manager.AddAsync(new Uri("greeting:world"), Output, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
    }

    [Fact]
    public async Task Work_that_doesnt_stop_is_left_behind()
    {
        await _settings.SetAsync(Id, [new("greeting", "restless")], Token);
        Install();
        var (host, runtime, _) = await StartAsync();
        runtime.StartWork();
        await EventuallyAsync(() => Life.Length > 0, "its work started");

        var unloading = runtime.UnloadAsync(Id, cancellationToken: Token);
        await EventuallyAsync(() =>
        {
            _time.Advance(TransferManager.UnloadsWithin);
            return unloading.IsCompleted;
        }, "it's unloaded");

        await EventuallyAsync(() => Life.Length > 1, "it's disposed");
        Assert.Contains("still hadn't ended", (await unloading).LastFault!.Reason, StringComparison.Ordinal);
        Assert.Empty(host.Current.Plugins);
        Assert.Equal(["started with 0 transfers", "disposed"], Life);
    }

    [Theory]
    [InlineData("fail", "true")]
    [InlineData("greeting", "no engine")]
    public async Task A_plugin_that_cant_be_used_is_disposed_and_its_work_never_starts(string setting, string value)
    {
        await _settings.SetAsync(Id, [new(setting, value)], Token);
        var (_, runtime, _) = await StartAsync();
        Install();

        Assert.Null(await runtime.LoadAsync(Id, Token));
        runtime.StartWork();

        Assert.Equal(["disposed"], Life);
    }

    [Fact]
    public async Task An_unloaded_plugin_leaves_memory_once_nothing_refers_to_it()
    {
        Install();
        var (_, runtime, manager) = await StartAsync();
        var transfer = await manager.AddAsync(new Uri("greeting:world"), Output, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        await manager.RemoveAsync(transfer.Id, cancellationToken: Token);

        var context = await UnloadAsync(runtime);

        for (var i = 0; i < 20 && context.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(10, Token);
        }
        Assert.False(context.IsAlive, "The plugin's load context is still in memory");
    }

    // Apart, so no local of this method keeps the plugin's context alive
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> UnloadAsync(PluginRuntime runtime)
    {
        var plugin = await runtime.UnloadAsync(Id, cancellationToken: Token);
        return new WeakReference(plugin.Context);
    }
}
