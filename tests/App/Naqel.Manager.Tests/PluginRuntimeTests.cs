using System.Runtime.CompilerServices;
using System.Text.Json;
using Naqel.Files;
using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// Plugins loading and unloading while Naqel runs: what they register joins and leaves the engine and the manager, a
/// plugin a running job uses isn't taken away, a turned-off plugin doesn't load, and an unloaded one leaves memory.
/// </summary>
public sealed class PluginRuntimeTests : IAsyncDisposable
{
    private const string Id = "Naqel.TestPlugin";
    private static readonly string TestPlugin = Path.Combine(AppContext.BaseDirectory, "test-plugin", "Naqel.TestPlugin.dll");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelRuntimeTests", Guid.NewGuid().ToString("N"));
    private readonly MemorySettingsStore _settings = new();
    private JobManager? _manager;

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
        var manifest = new PluginManifest { Id = Id, Name = "Test plugin", Version = "1.0.0", AbstractionsVersion = Fakes.PluginPackages.Current, Assembly = "Naqel.TestPlugin.dll" };
        File.WriteAllText(Path.Combine(directory, PluginManifest.FileName), JsonSerializer.Serialize(manifest));
        return directory;
    }

    private async Task<(PluginHost Host, PluginRuntime Runtime, JobManager Manager)> StartAsync(params string[] disabled)
    {
        var host = new PluginHost(new PluginHostOptions { PluginsDirectory = Plugins, DataDirectory = Path.Combine(_temp, "data"), Settings = _settings });
        var set = await host.LoadAsync(disabled, Token);
        var engineOptions = new NaqelEngineOptions();
        set.ApplyTo(engineOptions);
        engineOptions.SourceResolvers.Add(new FileSourceResolver());
        engineOptions.TargetResolvers.Add(new FileTargetResolver());
        var engine = new NaqelEngine(engineOptions);
        var options = new JobManagerOptions();
        options.Engines.Add(engine);
        set.ApplyTo(options);
        _manager = new JobManager(options);
        host.Bind(_manager.Accounts);
        await _manager.StartAsync(Token);
        return (host, new PluginRuntime(host, _manager, engine), _manager);
    }

    private static Task StateAsync(JobManager manager, string jobId, JobState state) =>
        EventuallyAsync(() => manager.Find(jobId)?.State == state, $"job {jobId} is {state}");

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
    public async Task A_plugin_loaded_while_naqel_runs_resolves_new_jobs_and_once_unloaded_doesnt()
    {
        var (host, runtime, manager) = await StartAsync();
        Assert.Empty(host.Current.SourceResolvers);
        Install();

        var plugin = await runtime.LoadAsync(Id, Token);
        var job = await manager.AddAsync(new Uri("greeting:world"), Output, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Completed);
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
        Assert.Equal((Id, "Its engine idle-naqel.testplugin couldn't start: Told not to start"), (failure.Manifest!.Id, failure.Reason));
        Assert.Empty(host.Current.Plugins);
        Assert.Equal(["naqel"], manager.Engines.Select(engine => engine.Name));
        Assert.Equal(["naqel"], manager.Resolvers.All.Select(resolver => resolver.Name));
        await Assert.ThrowsAsync<TransferException>(() => manager.AddAsync(new Uri("greeting:world"), Output, cancellationToken: Token));
        // Naqel goes on without it, and its observers hear nothing more
        var job = await manager.AddAsync(new Uri("file://" + Path.Combine(Plugins, Id, PluginManifest.FileName)), Output, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Completed);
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
    public async Task A_plugin_a_running_job_uses_cant_be_unloaded_until_the_job_stops_running()
    {
        Install();
        var (host, runtime, manager) = await StartAsync();
        var forever = await manager.AddAsync(new Uri("greeting:forever"), Output, cancellationToken: Token);
        await StateAsync(manager, forever.Id, JobState.Transferring);

        var inUse = runtime.JobsUsing(Id);
        var refused = await Assert.ThrowsAsync<PluginInUseException>(() => runtime.UnloadAsync(Id, cancellationToken: Token));
        // Refusing leaves the plugin as it was: it still resolves new jobs
        var other = await manager.AddAsync(new Uri("greeting:other"), Output, cancellationToken: Token);
        await StateAsync(manager, other.Id, JobState.Completed);
        await manager.PauseAsync(forever.Id, Token);
        await runtime.UnloadAsync(Id, cancellationToken: Token);

        Assert.Equal([forever.Id], inUse.Select(job => job.Id));
        Assert.Equal([forever.Id], refused.Jobs.Select(job => job.Id));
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
        var job = await manager.AddAsync(new Uri("greeting:on"), Output, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Completed);
        await runtime.UnloadAsync(Id, disable: true, Token);

        Assert.Empty(host.Current.Plugins);
        Assert.Equal([Id], host.Current.Disabled.Select(plugin => plugin.Id));
    }

    [Fact]
    public async Task An_unloaded_plugin_leaves_memory_once_nothing_refers_to_it()
    {
        Install();
        var (_, runtime, manager) = await StartAsync();
        var job = await manager.AddAsync(new Uri("greeting:world"), Output, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Completed);
        await manager.RemoveAsync(job.Id, cancellationToken: Token);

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
