using Naqel.Core.Tests.Fakes;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// A plugin whose code throws or never returns harms only itself: the others' links, transfers and settings go on.
/// </summary>
public sealed class PluginGuardTests
{
    private static readonly Uri Downloads = new("file:///downloads/");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static T Broken<T>() => throw new InvalidOperationException("It's broken");

    private static async Task EventuallyAsync(Func<bool> condition, Func<string> because)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            try
            {
                await Task.Delay(5, timeout.Token);
            }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested)
            {
                Assert.Fail($"Timed out waiting until {because()}");
            }
        }
    }

    [Fact]
    public async Task A_link_goes_to_the_engine_that_takes_it_though_another_throws_when_asked()
    {
        var broken = new FakeEngine("broken", "good") { Handles = _ => Broken<bool>(), Hosts = _ => Broken<TransferHost?>() };
        var good = new FakeEngine("good", "good") { Hosts = _ => Broken<TransferHost?>() };
        await using var manager = new TransferManager(new TransferManagerOptions { Engines = { broken, good } });
        await manager.StartAsync(Token);

        var transfer = await manager.AddAsync(new Uri("good://host/a"), Downloads, cancellationToken: Token);

        Assert.Equal("good", transfer.Engine);
        await EventuallyAsync(() => good.Transfers.Count == 1, () => $"the transfer started, but it's {manager.Find(transfer.Id)?.State}");
    }

    [Fact]
    public async Task Naqels_own_engine_resolves_a_link_though_a_resolver_before_throws_when_asked()
    {
        var options = new NaqelEngineOptions();
        options.SourceResolvers.Add(new BrokenResolver());
        options.SourceResolvers.Add(new OneFile());
        options.ShownResolvers.Add(options.SourceResolvers[1]);
        await using var engine = new NaqelEngine(options);
        var link = new Uri("one:file");

        Assert.True(engine.CanHandle(link));
        Assert.Null(engine.HostOf(link));
        Assert.NotNull(await engine.InspectAsync(link, new Dictionary<string, string>(), Token));
        Assert.Equal([1, 2, 3], await engine.Reader.ReadAsync(link, 10, Token));
    }

    [Fact]
    public void A_resolver_that_throws_whether_it_takes_links_by_itself_takes_none_by_itself()
    {
        var resolver = new CatalogResolver(new FakeEngine(), new TransferResolver("broken", "Broken") { Sources = new OneFile(), HandlesAutomatically = _ => Broken<bool>() });

        Assert.True(resolver.CanHandle(new Uri("one:file")));
        Assert.False(resolver.HandlesAutomatically(new Uri("one:file")));
    }

    [Fact]
    public void A_change_of_settings_reaches_everyone_who_follows_them_though_one_throws()
    {
        var settings = new PluginSettings(new Dictionary<string, string>());
        var heard = new List<string>();
        settings.Changed += _ => Broken<int>();
        settings.Changed += heard.Add;

        settings.Set(new Dictionary<string, string?> { ["a"] = "1" });

        Assert.Equal(["a"], heard);
    }

    [Fact]
    public async Task An_observer_and_an_engine_that_never_finish_are_left_behind_and_hold_up_no_transfer()
    {
        var time = new ManualTime();
        var stuck = new StuckObserver();
        var hanging = new HangingEngine();
        var good = new FakeEngine();
        await using var manager = new TransferManager(new TransferManagerOptions { Engines = { hanging, good }, TimeProvider = time });
        await manager.StartAsync(Token);
        await manager.AddObserverAsync(stuck, Token);
        await manager.AddAsync(new Uri("fake://host/a"), Downloads, cancellationToken: Token);
        await stuck.Began.WaitAsync(TimeSpan.FromSeconds(30), Token);

        var observerGone = manager.RemoveObserverAsync(stuck, Token);
        var engineGone = manager.RemoveEngineAsync("hanging", Token);
        await hanging.Stopping.WaitAsync(TimeSpan.FromSeconds(30), Token);

        // While they're waited for, the others go on
        await manager.AddAsync(new Uri("fake://host/b"), Downloads, cancellationToken: Token).WaitAsync(TimeSpan.FromSeconds(30), Token);
        Assert.False(observerGone.IsCompleted);
        Assert.False(engineGone.IsCompleted);
        await EventuallyAsync(() =>
        {
            time.Advance(TransferManager.UnloadsWithin);
            return observerGone.IsCompletedSuccessfully && engineGone.IsCompletedSuccessfully;
        }, () => $"both were left behind, but the observer is {observerGone.Status} and the engine {engineGone.Status}");
        await EventuallyAsync(() => stuck.WasTold, () => "the observer was told to stop");
    }

    [Fact]
    public async Task An_engine_that_never_takes_back_its_transfers_is_waited_for_once_as_naqel_starts()
    {
        var store = new MemoryTransferStore();
        await using (var before = new TransferManager(new TransferManagerOptions { Store = store, Engines = { new FakeEngine("slow", "slow"), new FakeEngine() } }))
        {
            await before.StartAsync(Token);
            foreach (var link in new[] { "slow://host/a", "slow://host/b", "fake://host/c" })
            {
                var transfer = await before.AddAsync(new Uri(link), Downloads, cancellationToken: Token);
                await EventuallyAsync(() => before.Find(transfer.Id)?.State == TransferStatus.Preparing, () => $"{link} started");
            }
        }
        var time = new ManualTime();
        var hanging = new FakeEngine("slow", "slow") { Attaching = new TaskCompletionSource<IEngineTransfer?>().Task };
        await using var manager = new TransferManager(new TransferManagerOptions { Store = store, Engines = { hanging, new FakeEngine() }, TimeProvider = time });

        var starting = manager.StartAsync(Token);
        await EventuallyAsync(() => hanging.Attaches == 1, () => "it was asked for a transfer");
        await EventuallyAsync(() =>
        {
            time.Advance(TimeSpan.FromMinutes(1));
            return starting.IsCompleted;
        }, () => "Naqel started");
        await starting;

        Assert.Equal(1, hanging.Attaches);
        Assert.Equal([TransferStatus.Failed, TransferStatus.Failed], manager.Transfers.Where(transfer => transfer.Engine == "slow").Select(transfer => transfer.State));
        Assert.NotEqual(TransferStatus.Failed, manager.Transfers.Single(transfer => transfer.Engine != "slow").State);
    }

    private sealed class BrokenResolver : ISourceResolver
    {
        public bool CanResolve(Uri reference) => Broken<bool>();

        public IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, CancellationToken cancellationToken) => Broken<IAsyncEnumerable<Resolved>>();
    }

    private sealed class OneFile : ISourceResolver, ISiteHost
    {
        public bool CanResolve(Uri reference) => reference.Scheme == "one";

        public TransferHost? HostOf(Uri reference) => Broken<TransferHost?>();

        public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield return new ResolvedSource(new MemorySource([1, 2, 3]), "file.bin", new SourceInfo { Name = "file.bin", Length = 3 });
        }
    }

    private sealed class StuckObserver : ITransferObserver
    {
        private readonly TaskCompletionSource _began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private CancellationToken _told;

        public Task Began => _began.Task;

        public bool WasTold => _told.IsCancellationRequested;

        public Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken)
        {
            _told = cancellationToken;
            _began.TrySetResult();
            return new TaskCompletionSource().Task;
        }
    }

    private sealed class HangingEngine : ITransferEngine
    {
        private readonly TaskCompletionSource _stopping = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Stopping => _stopping.Task;

        public string Name => "hanging";

        public EngineCapabilities Capabilities { get; } = new();

        public bool CanHandle(Uri reference) => false;

        public Task StartAsync(IEngineHost host, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IEngineTransfer> AddAsync(TransferRequest request, CancellationToken cancellationToken) => Broken<Task<IEngineTransfer>>();

        public Task<IEngineTransfer?> AttachAsync(TransferRequest request, string engineTransferId, CancellationToken cancellationToken) => Task.FromResult<IEngineTransfer?>(null);

        public Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            _stopping.TrySetResult();
            return new ValueTask(new TaskCompletionSource().Task);
        }
    }
}
