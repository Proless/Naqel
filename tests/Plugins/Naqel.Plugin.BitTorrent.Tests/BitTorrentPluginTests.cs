using System.Text.Json;
using Naqel.Files;
using Naqel.Http;
using Naqel.Manager;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// The BitTorrent plugin: loaded from its build output as the host loads it, and its engine under a real
/// manager, downloading from a seed of the tests' own into a folder location, with nothing leaving the machine.
/// </summary>
public sealed class BitTorrentPluginTests : TorrentTests
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "bittorrent-plugin");

    // Every fact the engine and its jobs give, with a text fact's values, which its catalogs word
    private static readonly (string Key, string[] Values)[] Facts =
        [("port", []), ("dht", ["Off"]), ("seeds", []), ("peers", []), ("ratio", []), ("uploaded", []), ("uploading", []), ("size", []), ("files", []),
        ("infoHash", []), ("pieces", []), ("pieceSize", []), ("has", []), ("createdBy", []), ("comment", [])];

    // The words of its views besides their facts: its groups, and its tables' titles, columns and states
    private static readonly (string Key, string English)[] ViewTexts =
    [
        ("groups.peers.title", "Peers"),
        ("groups.trackers.title", "Trackers"),
        ("groups.torrent.title", "Torrent"),
        ("tables.peers.title", "Peers"),
        ("tables.peers.empty", "No connected peers."),
        ("tables.peers.columns.address.title", "Address"),
        ("tables.peers.columns.client.title", "Client"),
        ("tables.peers.columns.progress.title", "Progress"),
        ("tables.peers.columns.downloading.title", "Downloading"),
        ("tables.peers.columns.uploading.title", "Uploading"),
        ("tables.trackers.title", "Trackers"),
        ("tables.trackers.empty", "No trackers. Peers are found through DHT and peer exchange."),
        ("tables.trackers.columns.address.title", "Address"),
        ("tables.trackers.columns.status.title", "Status"),
        ("tables.trackers.columns.seeds.title", "Seeds"),
        ("tables.trackers.columns.peers.title", "Peers"),
        ("tables.trackers.columns.message.title", "Message"),
        ("tables.trackers.columns.status.values.Waiting", "Waiting"),
        ("tables.trackers.columns.status.values.Connecting", "Connecting"),
        ("tables.trackers.columns.status.values.Working", "Working"),
        ("tables.trackers.columns.status.values.Offline", "Offline"),
        ("tables.trackers.columns.status.values.Failing", "Failing"),
        ("notices.noMetadata.title", "Metadata unavailable"),
        ("notices.noMetadata.text", "The torrent's metadata couldn't be retrieved in time. All files will be downloaded."),
        ("notices.storageUnavailable.title", "Storage unavailable"),
        ("notices.storageUnavailable.text", "Seeding resumes when the storage is available again."),
    ];

    // An album: a folder of two files, and a file beside it, each of whole pieces, so none shares a piece with another
    private static readonly (string Path, int Length)[] Album = [("disc/one.bin", 64 * 1024), ("disc/two.bin", 32 * 1024), ("cover.jpg", 16 * 1024)];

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
        var directory = Path.Combine(Temp, "plugins", "bittorrent");
        Directory.CreateDirectory(directory);
        foreach (var file in Directory.GetFiles(Output, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(directory, Path.GetRelativePath(Output, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        var set = await new PluginHost(new PluginHostOptions { PluginsDirectory = Path.Combine(Temp, "plugins"), DataDirectory = Path.Combine(Temp, "data") }).LoadAsync(Token);

        Assert.Empty(set.Failures);
        var plugin = Assert.Single(set.Plugins, plugin => plugin.Manifest.Id == "Naqel.Plugin.BitTorrent");
        Assert.Equal(
            [BitTorrentPlugin.SeedRatioSetting, BitTorrentPlugin.PortSetting, BitTorrentPlugin.DhtSetting, BitTorrentPlugin.PortForwardingSetting, BitTorrentPlugin.LocalPeerDiscoverySetting, BitTorrentPlugin.BufferSizeSetting],
            plugin.SettingDefinitions.Select(setting => setting.Key));
        // Seeding's settings, the network's, and what's kept on Naqel's own disk
        Assert.Equal([BitTorrentPlugin.SeedingGroup, BitTorrentPlugin.NetworkGroup, BitTorrentPlugin.StorageGroup], plugin.SettingGroups.Select(group => group.Key));
        Assert.Equal([BitTorrentPlugin.SeedingGroup, .. Enumerable.Repeat(BitTorrentPlugin.NetworkGroup, 4), BitTorrentPlugin.StorageGroup], plugin.SettingDefinitions.Select(setting => setting.Group));
        var engine = Assert.Single(set.Engines);
        Assert.Equal(BitTorrentEngine.EngineName, engine.Name);
        Assert.True(engine.Capabilities.Seeding);
        // Everything it says, in Arabic and German
        Naqel.Manager.Tests.Fakes.PluginTranslationAssert.Complete(plugin, ["ar", "de"], texts: ViewTexts, facts: Facts);
    }

    [Fact]
    public async Task Settings_changed_while_it_runs_reach_its_engine()
    {
        var directory = Path.Combine(Temp, "plugins", "bittorrent");
        foreach (var file in Directory.GetFiles(Output, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(directory, Path.GetRelativePath(Output, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        var host = new PluginHost(new PluginHostOptions { PluginsDirectory = Path.Combine(Temp, "plugins"), DataDirectory = Path.Combine(Temp, "data") });
        var engine = Assert.Single((await host.LoadAsync(Token)).Engines);
        await using var manager = new JobManager(new JobManagerOptions { Store = Store, Engines = { engine } });
        await manager.StartAsync(Token);
        Assert.Equal(("6881", (double?)0), (engine.Facts[0].Text, engine.Facts[1].Number));

        await host.SetSettingsAsync("Naqel.Plugin.BitTorrent", new Dictionary<string, string?> { ["port"] = "51413", ["dht"] = "false" }, Token);

        Assert.Equal(("51413", "Off"), (engine.Facts[0].Text, engine.Facts[1].Text));
    }

    [Fact]
    public async Task Its_settings_apply_at_once_while_a_torrent_seeds_which_goes_on()
    {
        Swarm = await Swarm.StartAsync(Temp);
        var made = new List<FakeDht>();
        var options = new BitTorrentOptions { SeedRatio = 100, Port = Swarm.FreePort(), Dht = true, PortForwarding = false, LocalPeerDiscovery = false };
        var engine = new BitTorrentEngine(options, EngineDirectory, () =>
        {
            made.Add(new FakeDht());
            return made[^1];
        });
        var locations = new StorageLocations();
        locations.Add("downloads", new FileStorage(Downloads));
        await using var manager = new JobManager(new JobManagerOptions { Locations = locations, Store = Store, Engines = { engine } });
        await manager.StartAsync(Token);
        // Without a torrent there's no DHT, only the setting for it
        Assert.Empty(made);
        var id = (await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/"), cancellationToken: Token)).Id;
        await UntilAsync(manager, id, JobState.Seeding);
        Assert.False(Assert.Single(made).Disposed);
        Assert.True(await ListensAsync(options.Port));

        var changed = options with { Port = Swarm.FreePort(), Dht = false };
        await engine.ApplyAsync(changed);
        Assert.True(await ListensAsync(changed.Port));
        Assert.False(await ListensAsync(options.Port));
        Assert.True(made[0].Disposed);

        await engine.ApplyAsync(changed with { Dht = true });
        Assert.Equal((2, false), (made.Count, made[^1].Disposed));
        // The limits, which are the engine's settings too, change nothing of these, nor these the limits
        await manager.SetEngineLimitsAsync(new EngineLimits { MaxBytesPerSecond = 1_000_000 }, Token);
        Assert.True(await ListensAsync(changed.Port));
        Assert.Equal((2, false), (made.Count, made[^1].Disposed));
        Assert.Equal((JobState.Seeding, null), (manager.Find(id)!.State, manager.Find(id)!.Error));

        // What it has shared is enough now
        await engine.ApplyAsync(changed with { SeedRatio = 0 });
        await UntilAsync(manager, id, JobState.Completed);
    }

    private static async Task<bool> ListensAsync(int port)
    {
        using var client = new System.Net.Sockets.TcpClient();
        try
        {
            await client.ConnectAsync(System.Net.IPAddress.Loopback, port, Token);
            return true;
        }
        catch (System.Net.Sockets.SocketException)
        {
            return false;
        }
    }

    [Fact]
    public void Its_options_follow_the_settings_with_adr_0023s_defaults()
    {
        var defaults = BitTorrentOptions.From(new Settings());
        Assert.Equal(new BitTorrentOptions { SeedRatio = 1, Port = BitTorrentPlugin.DefaultPort, Dht = true, PortForwarding = true, LocalPeerDiscovery = true, BufferSize = 512 * 1024 * 1024 }, defaults);

        var set = BitTorrentOptions.From(new Settings(("seedRatio", "2.5"), ("port", "51413"), ("dht", "false"), ("portForwarding", "False"), ("localPeerDiscovery", "false"), ("bufferSize", "64")));
        Assert.Equal(new BitTorrentOptions { SeedRatio = 2.5, Port = 51413, Dht = false, PortForwarding = false, LocalPeerDiscovery = false, BufferSize = 64 * 1024 * 1024 }, set);

        // What can't be read is the default
        Assert.Equal(defaults, BitTorrentOptions.From(new Settings(("seedRatio", "-1"), ("port", "70000"), ("dht", "maybe"), ("bufferSize", "0"))));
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
    public async Task A_torrent_for_where_nothing_can_be_saved_is_refused_at_once_saying_why()
    {
        var locations = new StorageLocations();
        locations.Add("downloads", new FileStorage(Downloads));
        locations.Add("cloud", new CloudStorage(new FileStorage(Path.Combine(Temp, "cloud"))));
        // Without an engine that uploads
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0 }, locations, localFiles: false);
        await manager.StartAsync(Token);
        var magnet = new Uri("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=film");

        var link = await Assert.ThrowsAsync<ArgumentException>(() => manager.AddAsync(magnet, new Uri("https://example.test/in/"), cancellationToken: Token));
        Assert.Contains("BitTorrent can't save to https://example.test/in/", link.Message, StringComparison.Ordinal);
        // A server's own files are out of reach but through its locations
        await Assert.ThrowsAsync<ArgumentException>(() => manager.AddAsync(magnet, new Uri(Downloads + "/"), cancellationToken: Token));
        Assert.Empty(manager.Jobs);

        foreach (var location in new[] { "downloads", "cloud" })
        {
            var job = await manager.AddAsync(magnet, new Uri($"location://{location}/"), cancellationToken: Token);
            Assert.Equal(BitTorrentEngine.EngineName, job.Engine);
            await manager.RemoveAsync(job.Id, cancellationToken: Token);
        }
    }

    [Fact]
    public async Task A_torrent_file_downloads_from_a_seed_into_a_folder_location_and_completes_without_seeding_at_ratio_0()
    {
        Swarm = await Swarm.StartAsync(Temp);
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
    public async Task A_torrent_is_completed_once_it_has_stopped_not_while_its_files_are_still_open()
    {
        Swarm = await Swarm.StartAsync(Temp);
        var (stopping, answer) = Swarm.HoldStops();
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0 });
        await manager.StartAsync(Token);
        var job = await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/"), cancellationToken: Token);

        await stopping.WaitAsync(TimeSpan.FromSeconds(60), Token);
        Assert.Equal((JobState.Seeding, true), (manager.Find(job.Id)!.State, manager.Find(job.Id)!.Progress.ContentComplete));

        answer();
        await UntilAsync(manager, job.Id, JobState.Completed);
    }

    [Fact]
    public async Task A_finished_torrent_seeds_until_it_has_uploaded_its_ratio_then_completes()
    {
        Swarm = await Swarm.StartAsync(Temp);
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
        Swarm = await Swarm.StartAsync(Temp);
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

    // Moves something in the downloads as the file manager does
    private static async Task MoveAsync(JobManager manager, string from, string to, bool deleting = false)
    {
        var storage = (FileStorage)manager.Locations.Find("downloads")!.Storage;
        await manager.MoveFilesAsync(new ItemMove("downloads", from, to), deleting, async () =>
        {
            var moved = await storage.MoveAsync((await storage.GetAsync(from, Token))!, to, Token);
            return (moved, moved.Path);
        }, Token);
    }

    [Fact]
    public async Task A_torrent_whose_files_the_user_moves_seeds_on_from_there_also_after_a_restart_and_is_deleted_there()
    {
        Swarm = await Swarm.StartAsync(Temp, Album);
        string id;
        await using (var manager = Manager(new BitTorrentOptions { SeedRatio = 100 }))
        {
            await manager.StartAsync(Token);
            id = (await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/new/"), cancellationToken: Token)).Id;
            await UntilAsync(manager, id, JobState.Seeding);

            // The folder it's saved in, the torrent's own, and one of its files, each renamed
            await MoveAsync(manager, "new", "music/2026");
            Assert.Equal(new Uri("location://downloads/music/2026/"), manager.Find(id)!.Destination);
            await MoveAsync(manager, "music/2026/album", "music/2026/An album");
            await MoveAsync(manager, "music/2026/An album/cover.jpg", "covers/front.jpg");
            await UntilAsync(manager, id, JobState.Seeding);

            // Shared, it can't be deleted under it
            var shared = await Assert.ThrowsAsync<FilesInUseException>(() => MoveAsync(manager, "covers", "trash/covers", deleting: true));
            Assert.Equal((true, id), (shared.Sharing, Assert.Single(shared.Jobs).Id));
            Assert.True(File.Exists(Path.Combine(Downloads, "covers", "front.jpg")));
            // It has all of it still, without downloading any again: the seed it came from is gone
            await Swarm.StopSeedAsync();
            Assert.Equal(Swarm.Files.Select(file => file.Content), await Swarm.FetchFilesAsync(Token));
        }

        await using (var manager = Manager(new BitTorrentOptions { SeedRatio = 100 }))
        {
            await manager.StartAsync(Token);
            await UntilAsync(manager, id, JobState.Seeding);
            Assert.True(manager.Find(id)!.Progress.ContentComplete);
            Assert.Equal(["2026", "An album", "covers", "disc", "music"], Directory.GetDirectories(Downloads, "*", SearchOption.AllDirectories).Select(folder => Path.GetFileName(folder)!).Order(StringComparer.Ordinal));
            await manager.RemoveAsync(id, deleteData: true, Token);
        }
        // With its own folder, not the one the user had it saved in or moved a file of it to
        Assert.Empty(Directory.GetFiles(Downloads, "*", SearchOption.AllDirectories));
        Assert.Equal(["2026", "covers", "music"], Directory.GetDirectories(Downloads, "*", SearchOption.AllDirectories).Select(folder => Path.GetFileName(folder)!).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("location://downloads/new/", true)]
    [InlineData("location://downloads/new/album/cover.jpg", false)]
    public async Task A_torrent_whose_files_go_to_another_location_seeds_on_from_there_also_after_a_restart(string moved, bool all)
    {
        Swarm = await Swarm.StartAsync(Temp, Album);
        var locations = new StorageLocations();
        locations.Add("downloads", new FileStorage(Downloads));
        locations.Add("archive", new FileStorage(Path.Combine(Temp, "archive")));
        var transfers = new NaqelEngineOptions();
        transfers.SourceResolvers.Add(locations);
        transfers.TargetResolvers.Add(locations);
        string id;
        await using (var manager = Manager(new BitTorrentOptions { SeedRatio = 100 }, locations, configure: options => options.Engines.Add(new NaqelEngine(transfers))))
        {
            await manager.StartAsync(Token);
            id = (await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/new/"), cancellationToken: Token)).Id;
            await UntilAsync(manager, id, JobState.Seeding);

            var move = await manager.AddAsync(new Uri(moved), new Uri("location://archive/music/"), data: new Dictionary<string, string> { [JobData.Move] = "true" }, cancellationToken: Token);
            await UntilAsync(manager, move.Id, JobState.Completed);
            Assert.Equal(all, !Directory.Exists(Path.Combine(Downloads, "new")));
            await EventuallyAsync(() => manager.Find(id)!.Destination == new Uri(all ? "location://archive/music/" : "location://downloads/new/"), "it says where it saves");
            await UntilAsync(manager, id, JobState.Seeding);
        }

        await using (var manager = Manager(new BitTorrentOptions { SeedRatio = 100 }, locations))
        {
            await manager.StartAsync(Token);
            await UntilAsync(manager, id, JobState.Seeding);
            // It has all of it still, without downloading any again: the seed it came from is gone
            await Swarm.StopSeedAsync();
            Assert.Equal(Swarm.Files.Select(file => file.Content), await Swarm.FetchFilesAsync(Token));
            await manager.RemoveAsync(id, deleteData: true, Token);
        }
        Assert.Empty(Directory.GetFiles(Downloads, "*", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(Path.Combine(Temp, "archive"), "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_torrent_removed_with_its_files_leaves_no_folder_of_its_own_but_one_with_something_else_in_it(bool restarted)
    {
        Swarm = await Swarm.StartAsync(Temp, Album);
        var options = new BitTorrentOptions { SeedRatio = 0 };
        var manager = Manager(options);
        try
        {
            await manager.StartAsync(Token);
            // Also with a file left out
            foreach (var into in new[] { "", "kept/" })
            {
                var job = await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/" + into), resolverSettings: Files("0,2"), cancellationToken: Token);
                await UntilAsync(manager, job.Id, JobState.Completed);
                await RemoveAsync(job.Id, into);
            }

            async Task RemoveAsync(string id, string into)
            {
                var folder = Path.Combine(Downloads, into, Swarm.FolderName);
                Assert.True(File.Exists(Path.Combine(folder, "disc", "one.bin")));
                if (into.Length > 0)
                {
                    await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "mine", Token);
                }
                if (restarted)
                {
                    await manager.DisposeAsync();
                    manager = Manager(options);
                    await manager.StartAsync(Token);
                }
                await manager.RemoveAsync(id, deleteData: true, Token);
            }
        }
        finally
        {
            await manager.DisposeAsync();
        }

        Assert.Equal(["kept", "kept/album", "kept/album/notes.txt"],
            Directory.GetFileSystemEntries(Downloads, "*", SearchOption.AllDirectories).Select(entry => Path.GetRelativePath(Downloads, entry).Replace('\\', '/')).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_completed_torrents_files_are_found_where_they_were_moved_after_a_restart()
    {
        Swarm = await Swarm.StartAsync(Temp);
        string id;
        await using (var manager = Manager(new BitTorrentOptions { SeedRatio = 0 }))
        {
            await manager.StartAsync(Token);
            id = (await manager.AddAsync(Swarm.MagnetLink, new Uri("location://downloads/"), cancellationToken: Token)).Id;
            await UntilAsync(manager, id, JobState.Completed);
        }

        // The engine hasn't got it anymore, only what it kept of it
        await using (var manager = Manager(new BitTorrentOptions { SeedRatio = 0 }))
        {
            await manager.StartAsync(Token);
            await MoveAsync(manager, Swarm.FileName, "old/renamed.bin", deleting: true);
            Assert.Equal(new Uri("location://downloads/"), manager.Find(id)!.Destination);
            await manager.RemoveAsync(id, deleteData: true, Token);
        }
        Assert.Empty(Directory.GetFiles(Downloads, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_torrent_is_paused_and_resumed_with_its_limits_and_removed_with_what_it_downloaded()
    {
        Swarm = await Swarm.StartAsync(Temp);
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
        Swarm = await Swarm.StartAsync(Temp);
        var locations = new StorageLocations();
        locations.Add("downloads", new FileStorage(Downloads));
        // Naqel's own engine, with HTTP and the locations, as the app has it, and BitTorrent before it
        var naqelOptions = new NaqelEngineOptions();
        naqelOptions.SourceResolvers.Add(locations);
        naqelOptions.SourceResolvers.Add(new HttpSourceResolver(HttpTransport.Default, describe: false));
        naqelOptions.TargetResolvers.Add(locations);
        var torrents = new BitTorrentEngine(new BitTorrentOptions { SeedRatio = 0, Port = 0, Dht = false, PortForwarding = false, LocalPeerDiscovery = false }, EngineDirectory);
        await using var manager = new JobManager(new JobManagerOptions { Locations = locations, Store = Store, Engines = { torrents, new NaqelEngine(naqelOptions) } });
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

    [Fact]
    public async Task Looking_at_a_torrent_file_says_what_it_holds_and_offers_its_files_as_a_tree()
    {
        Swarm = await Swarm.StartAsync(Temp, Album);
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0 });
        await manager.StartAsync(Token);
        var engine = manager.Engines.Single();

        var view = (await engine.InspectAsync(new Uri(Swarm.TorrentFile), new Dictionary<string, string>(), Token))!;

        Assert.Equal(Swarm.FolderName, view.Title);
        Assert.Equal([EngineFact.NumberOf("size", "Size", FactKind.Bytes, 112 * 1024), EngineFact.NumberOf("files", "Files", FactKind.Count, 3)], view.Facts);
        var files = Assert.IsType<ItemsBlock>(Assert.Single(view.Blocks));
        Assert.Equal(("files", "Files"), (files.Key, files.Title));
        Assert.Contains(engine.JobSettings, setting => setting.Key == files.Key && setting is { Kind: SettingKind.Choice, Multiple: true, Choices.Count: 0 });
        // Folders first, then files, each by name; a file is chosen as its place in the torrent
        Assert.Equal([("disc", 96 * 1024L), ("cover.jpg", 16 * 1024L)], files.Items.Select(item => (item.Title, (long)item.Facts.Single().Number!.Value)));
        var disc = files.Items[0];
        Assert.Equal([("0", "one.bin"), ("1", "two.bin")], disc.Children.Select(item => (item.Id, item.Title)));
        Assert.Equal("2", files.Items[1].Id);
        Assert.DoesNotContain(',', disc.Id);
        Assert.All(disc.Children.Append(files.Items[1]), item => Assert.True(item.Chosen));
    }

    [Fact]
    public async Task A_torrent_of_one_file_has_nothing_to_choose_and_one_not_there_says_so()
    {
        Swarm = await Swarm.StartAsync(Temp);
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0 });
        await manager.StartAsync(Token);
        var engine = manager.Engines.Single();

        var view = (await engine.InspectAsync(new Uri(Swarm.TorrentFile), new Dictionary<string, string>(), Token))!;

        Assert.Equal(Swarm.FileName, view.Title);
        Assert.Empty(view.Blocks);
        var missing = await Assert.ThrowsAsync<TransferException>(() => engine.InspectAsync(new Uri(Path.Combine(Temp, "gone.torrent")), new Dictionary<string, string>(), Token));
        Assert.Equal(TransferErrorKind.NotFound, missing.Kind);
    }

    [Fact]
    public async Task A_torrent_file_in_a_location_that_isnt_a_folder_starts_too_and_another_file_named_as_one_is_refused()
    {
        Swarm = await Swarm.StartAsync(Temp);
        var cloud = Directory.CreateDirectory(Path.Combine(Temp, "cloud", "torrents")).FullName;
        File.Copy(Swarm.TorrentFile, Path.Combine(cloud, "film.torrent"));
        await using (var file = File.Create(Path.Combine(cloud, "large.torrent")))
        {
            file.SetLength(60_000_000);
        }
        var locations = new StorageLocations();
        locations.Add("downloads", new FileStorage(Downloads));
        locations.Add("cloud", new CloudStorage(new FileStorage(Path.Combine(Temp, "cloud"))));
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0 }, locations, localFiles: false);
        await manager.StartAsync(Token);

        var job = await manager.AddAsync(new Uri("location://cloud/torrents/film.torrent"), new Uri("location://downloads/"), cancellationToken: Token);
        await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.True(File.Exists(Path.Combine(Downloads, Swarm.FileName)));
        var refused = await Assert.ThrowsAsync<TransferException>(() =>
            manager.Engines.Single().InspectAsync(new Uri("location://cloud/torrents/large.torrent"), new Dictionary<string, string>(), Token));
        Assert.Contains("too large for a torrent file", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_the_files_chosen_are_downloaded_counted_and_shared()
    {
        Swarm = await Swarm.StartAsync(Temp, Album);
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0 });
        await manager.StartAsync(Token);
        var job = await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/"), resolverSettings: Files("1,2"), cancellationToken: Token);
        await UntilAsync(manager, job.Id, JobState.Completed);

        var done = manager.Find(job.Id)!;
        Assert.Equal(["disc/two.bin", "cover.jpg"], done.Progress.Files.Select(file => file.Path));
        Assert.Equal((48 * 1024L, (long?)(48 * 1024)), (done.Progress.Transferred, done.Progress.Total));
        Assert.True(done.Progress.ContentComplete);
        Assert.Equal(Swarm.Files[1].Content, await File.ReadAllBytesAsync(Path.Combine(Downloads, Swarm.FolderName, "disc", "two.bin"), Token));
        Assert.Equal(Swarm.Files[2].Content, await File.ReadAllBytesAsync(Path.Combine(Downloads, Swarm.FolderName, "cover.jpg"), Token));
        Assert.False(File.Exists(Path.Combine(Downloads, Swarm.FolderName, "disc", "one.bin")) && new FileInfo(Path.Combine(Downloads, Swarm.FolderName, "disc", "one.bin")).Length > 0);
    }

    [Theory]
    [InlineData("3", "'3' isn't one of the torrent's files")]
    [InlineData("0,x", "'x' isn't one of the torrent's files")]
    [InlineData(",", "No files selected")]
    public async Task Files_that_arent_the_torrents_fail_its_transfer_before_it_downloads(string files, string message)
    {
        Swarm = await Swarm.StartAsync(Temp, Album);
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0 });
        await manager.StartAsync(Token);

        var job = await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/"), resolverSettings: Files(files), cancellationToken: Token);
        await UntilAsync(manager, job.Id, JobState.Failed);

        Assert.Equal(message, manager.Find(job.Id)!.Error!.Message);
        Assert.Empty(Directory.GetFiles(Path.Combine(EngineDirectory, "torrents")));
    }

    [Fact]
    public async Task A_magnet_link_looked_at_learns_its_files_from_a_peer_and_is_added_with_those_chosen()
    {
        Swarm = await Swarm.StartAsync(Temp, Album);
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0 });
        await manager.StartAsync(Token);

        var view = (await manager.Engines.Single().InspectAsync(Swarm.MagnetLink, new Dictionary<string, string>(), Token))!;
        Assert.Equal(Swarm.FolderName, view.Title);
        Assert.Equal(["disc", "cover.jpg"], Assert.IsType<ItemsBlock>(Assert.Single(view.Blocks)).Items.Select(item => item.Title));

        var job = await manager.AddAsync(Swarm.MagnetLink, new Uri("location://downloads/"), resolverSettings: Files("0"), cancellationToken: Token);
        await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(["disc/one.bin"], manager.Find(job.Id)!.Progress.Files.Select(file => file.Path));
        Assert.Equal(Swarm.FolderName, manager.Find(job.Id)!.Title);
        Assert.Equal(Swarm.Files[0].Content, await File.ReadAllBytesAsync(Path.Combine(Downloads, Swarm.FolderName, "disc", "one.bin"), Token));
        // What the peer sent is kept as a torrent file, to continue with after a restart
        Assert.Single(Directory.GetFiles(Path.Combine(EngineDirectory, "torrents")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_torrent_goes_where_the_rules_say_for_what_it_holds_also_a_magnet_links_once_a_peer_sent_that(bool magnet)
    {
        Swarm = await Swarm.StartAsync(Temp, Album);
        var rules = new ByTitle();
        var options = new BitTorrentOptions { SeedRatio = 0 };
        await using (var manager = Manager(options, placement: rules))
        {
            await manager.StartAsync(Token);
            var job = await manager.AddAsync(magnet ? Swarm.MagnetLink : new Uri(Swarm.TorrentFile), new Uri("location://downloads/"), resolverSettings: Files("0,2"),
                data: new Dictionary<string, string> { [JobData.ByRules] = "true" }, cancellationToken: Token);
            await UntilAsync(manager, job.Id, JobState.Completed);

            Assert.Equal(new Uri("location://downloads/of/album/"), manager.Find(job.Id)!.Destination);
            Assert.Equal(["one.bin", "cover.jpg"], Assert.Single(rules.Asked).Files.Select(file => file.Name));
        }
        var folder = Path.Combine(Downloads, "of", Swarm.FolderName);
        Assert.Equal(Swarm.Files[0].Content, await File.ReadAllBytesAsync(Path.Combine(folder, Swarm.FolderName, "disc", "one.bin"), Token));
        Assert.Equal(["of"], Directory.GetFileSystemEntries(Downloads).Select(Path.GetFileName));

        // After a restart it's still there, and is deleted there
        await using var again = Manager(options, placement: rules);
        await again.StartAsync(Token);
        await again.RemoveAsync(Assert.Single(again.Jobs).Id, deleteData: true, Token);
        Assert.False(File.Exists(Path.Combine(folder, Swarm.FolderName, "disc", "one.bin")));
        Assert.Single(rules.Asked);
    }

    // The rules, with one that says a torrent goes into a folder of its name
    private sealed class ByTitle : IJobPlacement
    {
        public List<JobContent> Asked { get; } = [];

        public Uri? Place(JobInfo job, ITransferEngine engine, JobContent content)
        {
            Asked.Add(content);
            return new Uri(job.Destination, $"of/{content.Values["title"]}/");
        }
    }

    [Fact]
    public async Task A_magnet_link_no_peer_answers_for_says_its_files_arent_known_yet()
    {
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 0, MetadataTimeout = TimeSpan.FromMilliseconds(500) });
        await manager.StartAsync(Token);
        var magnet = new Uri("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=film&xl=1000");

        var view = (await manager.Engines.Single().InspectAsync(magnet, new Dictionary<string, string>(), Token))!;

        Assert.Equal(("film", EngineFact.NumberOf("size", "Size", FactKind.Bytes, 1000)), (view.Title, Assert.Single(view.Facts)));
        var notice = Assert.IsType<NoticeBlock>(Assert.Single(view.Blocks));
        Assert.Equal((NoticeTone.Warning, "notices.noMetadata"), (notice.Tone, notice.Key));

        // A transfer of it is called so too, until the torrent is known
        var job = await manager.AddAsync(magnet, new Uri("location://downloads/"), cancellationToken: Token);
        await EventuallyAsync(() => manager.Find(job.Id)?.Title == "film", "it's called what its link says");
    }

    [Fact]
    public async Task A_running_torrent_shows_its_peers_trackers_and_itself_as_they_are_now()
    {
        Swarm = await Swarm.StartAsync(Temp);
        await using var manager = Manager(new BitTorrentOptions { SeedRatio = 1 });
        await manager.StartAsync(Token);
        Assert.True(manager.Engines.Single().Capabilities.JobViews);
        // Slow, so the seed is still connected while it downloads: two seeds part, having nothing to trade
        var job = await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://downloads/"), limits: new JobLimits { MaxBytesPerSecond = 64_000 }, cancellationToken: Token);
        await EventuallyAsync(() => manager.Find(job.Id)?.Progress.Transferred > 0, "it transfers");

        // Added with a torrent file, it has a magnet link to give, with its trackers
        var link = Assert.Single(Assert.Single(await manager.GetLinksAsync(job.Id, Token)).Links);
        Assert.False(link.IsDirect);
        Assert.True(MonoTorrent.MagnetLink.TryParse(link.Link.OriginalString, out var magnet));
        Assert.Equal(Swarm.FileName, magnet.Name);
        Assert.NotEmpty(magnet.AnnounceUrls!);

        // The seed it downloads from, whose address the tracker gave, once it has said what it has, and the tracker,
        // which works
        var view = (await manager.GetViewAsync(job.Id, Token))!;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            while (Table(view, "peers").Rows.Count == 0 || Table(view, "peers").Rows.Any(peer => peer.Cells[2].Number != 1)
                || Table(view, "trackers").Rows.Single().Cells[1].Text != "Working")
            {
                await Task.Delay(100, timeout.Token);
                view = (await manager.GetViewAsync(job.Id, Token))!;
            }
        }
        Assert.Equal(["peers", "trackers", "torrent"], view.Blocks.Cast<GroupBlock>().Select(group => group.Key));
        var peers = Table(view, "peers");
        Assert.Equal(["address", "client", "progress", "downloading", "uploading"], peers.Columns.Select(column => column.Key));
        Assert.Equal([FactKind.Text, FactKind.Text, FactKind.Percent, FactKind.Rate, FactKind.Rate], peers.Columns.Select(column => column.Kind));
        // The seed, perhaps twice for a while, as each of the two connected to the other
        Assert.All(peers.Rows, seed =>
        {
            Assert.StartsWith("127.0.0.1:", seed.Id, StringComparison.Ordinal);
            Assert.Equal(seed.Id, seed.Cells[0].Text);
        });
        var tracker = Table(view, "trackers").Rows.Single();
        Assert.Equal(Swarm.Announce.ToString(), tracker.Cells[0].Text);

        // The torrent's own facts once it's all here, one of each kind its catalogs word
        await manager.SetJobLimitsAsync(job.Id, JobLimits.None, Token);
        await UntilAsync(manager, job.Id, JobState.Seeding);
        view = (await manager.GetViewAsync(job.Id, Token))!;
        var facts = Assert.IsType<FactsBlock>(Assert.Single(((GroupBlock)view.Blocks[2]).Blocks)).Facts.ToDictionary(fact => fact.Key);
        Assert.Equal(Swarm.InfoHash, facts["infoHash"].Text);
        Assert.Equal((64.0, 16.0 * 1024, 1.0), (facts["pieces"].Number, facts["pieceSize"].Number, facts["has"].Number));
        Assert.All(facts.Keys, key => Assert.Contains(key, Facts.Select(known => known.Key)));

        // Removed, it has none
        await manager.RemoveAsync(job.Id, cancellationToken: Token);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => manager.GetViewAsync(job.Id, Token));
    }

    private static TableBlock Table(PluginView view, string key) =>
        view.Blocks.OfType<GroupBlock>().SelectMany(group => group.Blocks).OfType<TableBlock>().Single(table => table.Key == key);

    private sealed class Settings(params (string Key, string Value)[] values) : IPluginSettings
    {
        public string? GetValue(string key) => values.FirstOrDefault(value => value.Key == key).Value;

        public event Action<string>? Changed { add { } remove { } }
    }
}
