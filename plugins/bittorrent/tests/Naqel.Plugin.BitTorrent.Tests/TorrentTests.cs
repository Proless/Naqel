using Naqel.Files;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// What tests of the engine under a real manager need: a swarm of their own, and a manager that saves into a folder
/// location, <c>downloads</c>, unless a test has others.
/// </summary>
public abstract class TorrentTests : IAsyncLifetime
{
    private Swarm? _swarm;

    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The test's own folder.</summary>
    protected string Temp { get; } = Path.Combine(Path.GetTempPath(), "NaqelBitTorrentPluginTests", Guid.NewGuid().ToString("N"));

    protected MemoryTransferStore Store { get; } = new();

    protected string Downloads => Path.Combine(Temp, "downloads");

    protected string EngineDirectory => Path.Combine(Temp, "engine");

    /// <summary>The folder the managers' work folders are in.</summary>
    protected string WorkDirectory => Path.Combine(Temp, "work");

    internal Swarm Swarm
    {
        get => _swarm ?? throw new InvalidOperationException("No swarm yet");
        set => _swarm = value;
    }

    public virtual ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Downloads);
        return default;
    }

    public virtual async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_swarm != null)
        {
            await _swarm.DisposeAsync();
        }
        try
        {
            Directory.Delete(Temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A loaded plugin's assembly stays open until the process ends
        }
    }

    // DHT, port forwarding and local peer discovery off, so the tests' swarm is all it knows, and a port the system picks
    private protected TransferManager Manager(BitTorrentOptions options, StorageLocations? locations = null, bool localFiles = true, ITransferPlacement? placement = null, TorrentRunOptions? run = null, Action<TransferManagerOptions>? configure = null)
    {
        if (locations == null)
        {
            locations = new StorageLocations();
            locations.Add("downloads", new FileStorage(Downloads));
        }
        var engine = new BitTorrentEngine(options with { Port = 0, Dht = false, PortForwarding = false, LocalPeerDiscovery = false }, EngineDirectory) { RunOptions = run ?? new TorrentRunOptions() };
        var managed = new TransferManagerOptions { Locations = locations, LocalFiles = localFiles, Store = Store, Placement = placement, WorkFolder = WorkDirectory, Engines = { engine } };
        configure?.Invoke(managed);
        return new TransferManager(managed);
    }

    /// <summary>The files a transfer chooses, as BitTorrent's setting.</summary>
    protected static Dictionary<string, IReadOnlyDictionary<string, string>> Files(string places) =>
        new(StringComparer.Ordinal) { [BitTorrentEngine.EngineName] = new Dictionary<string, string> { ["files"] = places } };

    protected static Task UntilAsync(TransferManager manager, string transferId, TransferStatus state) =>
        EventuallyAsync(() => manager.Find(transferId)?.State == state, () => $"the transfer is {state}, not {manager.Find(transferId)?.State} ({manager.Find(transferId)?.Error?.Message})");

    protected static Task EventuallyAsync(Func<bool> condition, string because) => EventuallyAsync(condition, () => because);

    protected static async Task EventuallyAsync(Func<bool> condition, Func<string> because)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (!condition())
        {
            try
            {
                await Task.Delay(20, timeout.Token);
            }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested)
            {
                Assert.Fail($"Timed out waiting until {because()}");
            }
        }
    }
}
