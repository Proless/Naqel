using System.Text.Json;
using Naqel.Files;
using Naqel.Http;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// The BitTorrent plugin: loaded from its build output as the host loads it, and its engine under a real
/// manager, downloading from a seed of the tests' own into a folder location, with nothing leaving the machine.
/// </summary>
public sealed class BitTorrentPluginTests : IAsyncLifetime
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "bittorrent-plugin");

    // Every fact the engine and its jobs give, with a text fact's values, which its catalogs word
    private static readonly (string Key, string[] Values)[] Facts =
        [("port", []), ("dht", ["Off"]), ("seeds", []), ("peers", []), ("ratio", []), ("uploaded", []), ("uploading", [])];

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelBitTorrentPluginTests", Guid.NewGuid().ToString("N"));
    private readonly MemoryJobStore _store = new();
    private Swarm? _swarm;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Downloads => Path.Combine(_temp, "downloads");

    private string EngineDirectory => Path.Combine(_temp, "engine");

    private Swarm Swarm => _swarm ?? throw new InvalidOperationException("No swarm yet");

    public ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Downloads);
        return default;
    }

    public async ValueTask DisposeAsync()
    {
        if (_swarm != null)
        {
            await _swarm.DisposeAsync();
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

    [Fact]
    public void Its_manifest_is_built_for_these_plugin_contracts_and_it_brings_monotorrent()
    {
        var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(Output, PluginManifest.FileName)), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        Assert.Equal(PluginContract.Version.ToString(3), manifest.AbstractionsVersion);
        Assert.Equal("Naqel.Plugin.BitTorrent", manifest.Id);
        Assert.True(File.Exists(Path.Combine(Output, manifest.Assembly)));
        Assert.True(File.Exists(Path.Combine(Output, "MonoTorrent.Client.dll")));
    }

    [Fact]
    public async Task It_loads_from_its_folder_with_its_engine_and_settings()
    {
        var directory = Path.Combine(_temp, "plugins", "bittorrent");
        Directory.CreateDirectory(directory);
        foreach (var file in Directory.GetFiles(Output, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(directory, Path.GetRelativePath(Output, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        var set = await new PluginHost(new PluginHostOptions { PluginsDirectory = Path.Combine(_temp, "plugins"), DataDirectory = Path.Combine(_temp, "data") }).LoadAsync(Token);

        Assert.Empty(set.Failures);
        var plugin = Assert.Single(set.Plugins, plugin => plugin.Manifest.Id == "Naqel.Plugin.BitTorrent");
        Assert.Equal(
            [BitTorrentPlugin.SeedRatioSetting, BitTorrentPlugin.PortSetting, BitTorrentPlugin.DhtSetting, BitTorrentPlugin.PortForwardingSetting, BitTorrentPlugin.LocalPeerDiscoverySetting],
            plugin.SettingDefinitions.Select(setting => setting.Key));
        // Seeding's settings, and the network's
        Assert.Equal([BitTorrentPlugin.SeedingGroup, BitTorrentPlugin.NetworkGroup], plugin.SettingGroups.Select(group => group.Key));
        Assert.Equal([BitTorrentPlugin.SeedingGroup, .. Enumerable.Repeat(BitTorrentPlugin.NetworkGroup, 4)], plugin.SettingDefinitions.Select(setting => setting.Group));
        var engine = Assert.Single(set.Engines);
        Assert.Equal(BitTorrentEngine.EngineName, engine.Name);
        Assert.True(engine.Capabilities.Seeding);
        // Everything it says, in Arabic and German
        Naqel.Manager.Tests.Fakes.PluginTranslationAssert.Complete(plugin, ["ar", "de"], facts: Facts);
    }

    [Fact]
    public void Its_options_follow_the_settings_with_adr_0023s_defaults()
    {
        var defaults = BitTorrentOptions.From(new Settings());
        Assert.Equal(new BitTorrentOptions { SeedRatio = 1, Port = BitTorrentPlugin.DefaultPort, Dht = true, PortForwarding = true, LocalPeerDiscovery = true }, defaults);

        var set = BitTorrentOptions.From(new Settings(("seedRatio", "2.5"), ("port", "51413"), ("dht", "false"), ("portForwarding", "False"), ("localPeerDiscovery", "false")));
        Assert.Equal(new BitTorrentOptions { SeedRatio = 2.5, Port = 51413, Dht = false, PortForwarding = false, LocalPeerDiscovery = false }, set);

        // What can't be read is the default
        Assert.Equal(defaults, BitTorrentOptions.From(new Settings(("seedRatio", "-1"), ("port", "70000"), ("dht", "maybe"))));
    }

    [Theory]
    [InlineData("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567", true)]
    [InlineData("file:///home/sam/Downloads/film.torrent", true)]
    [InlineData("location://inbox/films/film.TORRENT", true)]
    [InlineData("https://example.test/film.torrent", false)]
    [InlineData("https://example.test/film.iso", false)]
    [InlineData("location://inbox/film.iso", false)]
    public async Task It_takes_magnet_links_and_torrent_files_here_or_in_locations(string reference, bool takes)
    {
        await using var engine = new BitTorrentEngine(new BitTorrentOptions(), EngineDirectory);

        Assert.Equal(takes, engine.CanHandle(new Uri(reference)));
    }

    [Fact]
    public async Task A_torrent_for_anything_but_a_folder_is_refused_at_once_saying_why()
    {
        var locations = new StorageLocations();
        locations.Add("downloads", new FileStorage(Downloads));
        locations.Add("cloud", new NotAFolder());
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0 }, locations, localFiles: false);
        await manager.StartAsync(Token);
        var magnet = new Uri("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=film");

        var cloud = await Assert.ThrowsAsync<ArgumentException>(() => manager.AddAsync(magnet, new Uri("location://cloud/"), cancellationToken: Token));
        Assert.Contains("only into folder locations", cloud.Message, StringComparison.Ordinal);
        // A server's own files are out of reach but through its locations
        await Assert.ThrowsAsync<ArgumentException>(() => manager.AddAsync(magnet, new Uri(Downloads + "/"), cancellationToken: Token));
        Assert.Empty(manager.Jobs);

        var job = await manager.AddAsync(magnet, new Uri("location://downloads/"), cancellationToken: Token);
        Assert.Equal(BitTorrentEngine.EngineName, job.Engine);
        await manager.RemoveAsync(job.Id, cancellationToken: Token);
    }

    [Fact]
    public async Task A_torrent_file_downloads_from_a_seed_into_a_folder_location_and_completes_without_seeding_at_ratio_0()
    {
        _swarm = await Swarm.StartAsync(_temp);
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0 });
        await manager.StartAsync(Token);

        var job = await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/"), cancellationToken: Token);
        await UntilAsync(manager, job.Id, JobState.Completed);

        var done = manager.Find(job.Id)!;
        // The engine says how it runs: its port, and that the DHT is off here
        var engine = manager.Engines.Single().Facts.ToDictionary(fact => fact.Key);
        Assert.Equal(["port", "dht"], engine.Keys);
        Assert.Equal(((BitTorrentEngine)manager.Engines.Single()).Options.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), engine["port"].Text);
        Assert.Equal("Off", engine["dht"].Text);
        // Every fact it gave is one its catalogs word, and a text one's value too, but for a number
        Assert.Empty(engine.Values.Concat(done.Progress.Facts)
            .Where(fact => !Facts.Any(known => known.Key == fact.Key && (fact.Text == null || known.Values.Contains(fact.Text) || int.TryParse(fact.Text, System.Globalization.CultureInfo.InvariantCulture, out _))))
            .Select(fact => fact.Key));
        Assert.True(done.Progress.ContentComplete);
        Assert.Equal(Swarm.Content.Length, done.Progress.Total);
        var file = Assert.Single(done.Progress.Files);
        Assert.Equal((Swarm.FileName, Swarm.FileName, (long?)Swarm.Content.Length, true), (file.Path, file.Name, file.Length, file.Done));
        Assert.Equal(Swarm.Content, await File.ReadAllBytesAsync(Path.Combine(Downloads, Swarm.FileName), Token));
    }

    [Fact]
    public async Task A_finished_torrent_seeds_until_it_has_uploaded_its_ratio_then_completes()
    {
        _swarm = await Swarm.StartAsync(_temp);
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 1 });
        await manager.StartAsync(Token);
        var job = await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/"), cancellationToken: Token);
        await UntilAsync(manager, job.Id, JobState.Seeding);

        // With the first seed gone, another peer can download only from this one, which then has uploaded its size
        await Swarm.StopSeedAsync();
        Assert.Equal(Swarm.Content, await Swarm.FetchAsync());
        await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.NotNull(manager.Find(job.Id)!.Completed);

        // Its facts say how much it shared
        var facts = manager.Find(job.Id)!.Progress.Facts.ToDictionary(fact => fact.Key);
        Assert.True(facts["uploaded"].Number >= Swarm.Content.Length, $"It uploaded {facts["uploaded"].Number}");
        Assert.True(facts["ratio"].Number >= 1, $"Its ratio is {facts["ratio"].Number}");
        Assert.Equal((FactKind.Bytes, FactKind.Ratio, FactKind.Count, FactKind.Count), (facts["uploaded"].Kind, facts["ratio"].Kind, facts["seeds"].Kind, facts["peers"].Kind));
    }

    [Fact]
    public async Task A_seeding_torrent_seeds_on_after_a_restart_without_its_file()
    {
        _swarm = await Swarm.StartAsync(_temp);
        string id;
        await using (var manager = Manager(new BitTorrentOptions { SeedRatio = 1 }))
        {
            await manager.StartAsync(Token);
            id = (await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/"), cancellationToken: Token)).Id;
            // Nobody downloads from it, so it seeds on
            await UntilAsync(manager, id, JobState.Seeding);
        }

        // The engine kept the torrent's content, so it needs the file no more
        File.Delete(Swarm.TorrentFile);
        await using (var manager = Manager(new BitTorrentOptions { SeedRatio = 1 }))
        {
            await manager.StartAsync(Token);
            await UntilAsync(manager, id, JobState.Seeding);
            Assert.Null(manager.Find(id)!.Error);
        }
    }

    [Fact]
    public async Task A_torrent_is_paused_and_resumed_with_its_limits_and_removed_with_what_it_downloaded()
    {
        _swarm = await Swarm.StartAsync(_temp);
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0 });
        await manager.StartAsync(Token);

        // Slow enough to pause halfway: a megabyte at 64 KB a second
        var job = await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/"), limits: new JobLimits { MaxBytesPerSecond = 64_000 }, cancellationToken: Token);
        await EventuallyAsync(() => manager.Find(job.Id)?.Progress.Transferred > 0, "it transfers");
        await manager.PauseAsync(job.Id, Token);
        await UntilAsync(manager, job.Id, JobState.Paused);
        Assert.False(manager.Find(job.Id)!.Progress.ContentComplete);

        await manager.SetJobLimitsAsync(job.Id, JobLimits.None, Token);
        await manager.ResumeAsync(job.Id, Token);
        await UntilAsync(manager, job.Id, JobState.Completed);
        var saved = Path.Combine(Downloads, Swarm.FileName);
        Assert.Equal(Swarm.Content, await File.ReadAllBytesAsync(saved, Token));

        await manager.RemoveAsync(job.Id, deleteData: true, Token);
        Assert.False(File.Exists(saved));
        Assert.Empty(Directory.GetFiles(Path.Combine(EngineDirectory, "torrents")));
    }

    [Fact]
    public async Task A_torrent_file_downloaded_over_http_continues_as_a_torrent_and_both_jobs_stay()
    {
        _swarm = await Swarm.StartAsync(_temp);
        var locations = new StorageLocations();
        locations.Add("downloads", new FileStorage(Downloads));
        // Naqel's own engine, with HTTP and the locations, as the app has it, and BitTorrent before it
        var naqelOptions = new NaqelEngineOptions();
        naqelOptions.SourceResolvers.Add(locations);
        naqelOptions.SourceResolvers.Add(new HttpSourceResolver(HttpTransport.Default, describe: false));
        naqelOptions.TargetResolvers.Add(locations);
        var torrents = new BitTorrentEngine(new BitTorrentOptions { SeedRatio = 0, Port = Swarm.FreePort(), Dht = false, PortForwarding = false, LocalPeerDiscovery = false }, EngineDirectory);
        await using var manager = new JobManager(new JobManagerOptions { Locations = locations, Store = _store, Engines = { torrents, new NaqelEngine(naqelOptions) } });
        await manager.StartAsync(Token);

        var download = await manager.AddAsync(Swarm.TorrentLink, new Uri("location://downloads/"), cancellationToken: Token);
        Assert.Equal(NaqelEngine.EngineName, download.Engine);
        await UntilAsync(manager, download.Id, JobState.Completed);
        await EventuallyAsync(() => manager.Jobs.Count == 2, "the torrent file continued as a torrent");
        var torrent = manager.Jobs.Single(job => job.Id != download.Id);
        Assert.Equal((BitTorrentEngine.EngineName, new Uri($"location://downloads/{Swarm.FileName}.torrent")), (torrent.Engine, torrent.Reference));
        await UntilAsync(manager, torrent.Id, JobState.Completed);

        Assert.Equal(Swarm.Content, await File.ReadAllBytesAsync(Path.Combine(Downloads, Swarm.FileName), Token));
        // Nothing is taken away: the torrent file stays, and both jobs say how they're linked
        Assert.True(File.Exists(Path.Combine(Downloads, Swarm.FileName + ".torrent")));
        await EventuallyAsync(() => manager.Find(download.Id)!.Data.ContainsKey(JobData.ContinuedAs), "the download says what it continued as");
        Assert.Equal(torrent.Id, manager.Find(download.Id)!.Data[JobData.ContinuedAs]);
        Assert.Equal(download.Id, manager.Find(torrent.Id)!.Data[JobData.ContinuedFrom]);
    }

    // DHT, port forwarding and local peer discovery off, so the tests' swarm is all it knows
    private JobManager Manager(BitTorrentOptions options, StorageLocations? locations = null, bool localFiles = true)
    {
        if (locations == null)
        {
            locations = new StorageLocations();
            locations.Add("downloads", new FileStorage(Downloads));
        }
        var engine = new BitTorrentEngine(options with { Port = Swarm.FreePort(), Dht = false, PortForwarding = false, LocalPeerDiscovery = false }, EngineDirectory);
        return new JobManager(new JobManagerOptions { Locations = locations, LocalFiles = localFiles, Store = _store, Engines = { engine } });
    }

    private static Task UntilAsync(JobManager manager, string jobId, JobState state) =>
        EventuallyAsync(() => manager.Find(jobId)?.State == state, $"the job is {state}, not {manager.Find(jobId)?.State} ({manager.Find(jobId)?.Error?.Message})");

    private static async Task EventuallyAsync(Func<bool> condition, string because)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (!condition())
        {
            try
            {
                await Task.Delay(50, timeout.Token);
            }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested)
            {
                Assert.Fail($"Timed out waiting until {because}");
            }
        }
    }

    private sealed class Settings(params (string Key, string Value)[] values) : IPluginSettings
    {
        public string? GetValue(string key) => values.FirstOrDefault(value => value.Key == key).Value;

        public event Action<string>? Changed { add { } remove { } }
    }

    // A storage that isn't a folder on disk, such as a cloud drive
    private sealed class NotAFolder : IStorage
    {
        public StorageCapabilities Capabilities { get; } = new();

        public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) => Task.FromResult<StorageItem?>(null);

        public IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, CancellationToken cancellationToken) => AsyncEnumerable.Empty<StorageItem>();

        public ITransferSource OpenRead(StorageItem file) => throw new NotSupportedException();

        public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => throw new NotSupportedException();
    }
}
