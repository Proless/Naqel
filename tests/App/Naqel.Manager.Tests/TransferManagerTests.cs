using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager.Tests;

/// <summary>
/// The manager with fake engines: routing, the queue, states, observers, data and restarts.
/// </summary>
public sealed class TransferManagerTests : IAsyncDisposable
{
    private static readonly Uri Destination = new("file:///downloads/");
    private readonly List<TransferManager> _managers = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        foreach (var manager in _managers)
        {
            await manager.DisposeAsync();
        }
    }

    private async Task<TransferManager> StartAsync(TransferManagerOptions options)
    {
        var manager = new TransferManager(options);
        _managers.Add(manager);
        await manager.StartAsync(Token);
        return manager;
    }

    private static TransferManagerOptions Options(params ITransferEngine[] engines)
    {
        var options = new TransferManagerOptions();
        foreach (var engine in engines)
        {
            options.Engines.Add(engine);
        }
        return options;
    }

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

    private static Task StateAsync(TransferManager manager, string transferId, TransferStatus state) =>
        EventuallyAsync(() => manager.Find(transferId)?.State == state, $"the transfer is {state}, not {manager.Find(transferId)?.State}");

    private static Uri Link(int n) => new($"fake://host/{n}");

    // An engine that takes torrent files, as BitTorrent does
    private static FakeEngine TorrentEngine() => new("torrents", "location") { Handles = source => source.AbsolutePath.EndsWith(".torrent", StringComparison.Ordinal) };

    #region Links with passwords

    [Fact]
    public async Task A_links_password_goes_to_its_engine_alone_also_after_a_restart_and_goes_with_the_transfer()
    {
        var engine = new FakeEngine();
        var store = new MemoryTransferStore();
        var secrets = new MemorySecretStore();
        var observer = new RecordingObserver();
        TransferManagerOptions Options() => new() { Engines = { engine }, Store = store, Secrets = secrets, Observers = { observer } };
        var (link, destination) = (new Uri("fake://me:p%40ss@host/a%20b"), new Uri("fake://you:other@host/up/"));
        var manager = await StartAsync(Options());
        var transfer = await manager.AddAsync(link, destination, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Preparing);

        void OnlyTheEngineHasThem()
        {
            var request = engine.Transfer(transfer.Id).Request;
            Assert.Equal((link.OriginalString, destination.OriginalString), (request.Source.OriginalString, request.Destination.OriginalString));
            var shown = manager.Find(transfer.Id)!;
            Assert.Equal(("fake://host/a%20b", "fake://host/up/"), (shown.Source.OriginalString, shown.Destination.OriginalString));
        }
        OnlyTheEngineHasThem();
        Assert.Equal("fake://host/a%20b", transfer.Source.OriginalString);

        await manager.PauseAsync(transfer.Id, Token);
        await manager.DisposeAsync();
        manager = await StartAsync(Options());
        Assert.Equal(1, engine.Transfer(transfer.Id).Attached);
        OnlyTheEngineHasThem();

        // Whatever an engine says of the link it got
        await manager.ResumeAsync(transfer.Id, Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Transferring);
        engine.Transfer(transfer.Id).Report(new TransferSnapshot
        {
            State = TransferStatus.Failed,
            Error = new TransferError(TransferErrorKind.NotFound, $"{link} and {link.AbsoluteUri} not found", IsTransient: false) { Arguments = new Dictionary<string, string> { ["link"] = link.AbsoluteUri } }
        });
        await StateAsync(manager, transfer.Id, TransferStatus.Failed);
        var failed = manager.Find(transfer.Id)!;
        Assert.Equal("fake://host/a%20b", failed.Error!.Arguments["link"]);
        Assert.DoesNotContain("ss@", failed.Error.Message + failed.Progress.Error!.Message, StringComparison.Ordinal);

        var kept = Assert.Single(await store.LoadAsync(Token));
        var everything = System.Text.Json.JsonSerializer.Serialize(kept.Transfer) + string.Concat(observer.Events.Select(each => System.Text.Json.JsonSerializer.Serialize(each.Transfer)));
        Assert.DoesNotContain("p%40ss", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("other@", everything, StringComparison.Ordinal);

        Assert.NotNull(await secrets.GetAsync($"naqel.transfer-passwords:{transfer.Id}", "links", Token));
        await manager.RemoveAsync(transfer.Id, cancellationToken: Token);
        Assert.Null(await secrets.GetAsync($"naqel.transfer-passwords:{transfer.Id}", "links", Token));
    }

    [Fact]
    public async Task The_password_of_the_place_a_rule_gives_a_transfer_goes_to_its_engine_alone_too()
    {
        var engine = new FakeEngine();
        var store = new MemoryTransferStore();
        var secrets = new MemorySecretStore();
        var place = new Uri("fake://me:secret@host/films/");
        TransferManagerOptions Options() => new() { Engines = { engine }, Store = store, Secrets = secrets, Placement = new Rules(place.AbsoluteUri[..^1]) };
        var manager = await StartAsync(Options());
        var transfer = await manager.AddAsync(Link(1), Destination, with: ByRules, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Preparing);

        Assert.Equal(place, await engine.Host!.PlaceAsync(engine.Transfer(transfer.Id).Request, Film, Token));
        await EventuallyAsync(() => manager.Find(transfer.Id)!.Destination.OriginalString == "fake://host/films/", "the transfer says where it goes");
        await manager.PauseAsync(transfer.Id, Token);
        await manager.DisposeAsync();
        manager = await StartAsync(Options());

        Assert.Equal("fake://host/films/", manager.Find(transfer.Id)!.Destination.OriginalString);
        Assert.Equal(place.OriginalString, engine.Transfer(transfer.Id).Request.Destination.OriginalString);
        Assert.Equal(place.OriginalString, (await engine.Host.PlaceAsync(engine.Transfer(transfer.Id).Request, Film, Token)).OriginalString);
    }

    #endregion

    #region Where the rules place a transfer

    // Places each transfer in a folder, and counts how often it was asked
    private sealed class Rules(string folder) : ITransferPlacement
    {
        public string Folder { get; set; } = folder;

        public List<TransferContent> Asked { get; } = [];

        public Uri? Place(TransferInfo transfer, ITransferEngine engine, TransferContent content)
        {
            lock (Asked)
            {
                Asked.Add(content);
            }
            return Folder.Length == 0 ? null : new Uri(transfer.Destination, Folder + "/");
        }
    }

    private static TransferInfo ByRules(TransferInfo transfer) => transfer with { ByRules = true };

    private static readonly TransferContent Film = new() { Files = [new ContentFile("film.mkv", 10)] };

    [Fact]
    public async Task A_transfer_the_rules_place_goes_where_they_say_once_and_stays_there_through_a_restart()
    {
        var engine = new FakeEngine();
        var store = new MemoryTransferStore();
        var rules = new Rules("films");
        TransferManagerOptions Options() => new() { Engines = { engine }, Store = store, Placement = rules };
        var manager = await StartAsync(Options());
        var transfer = await manager.AddAsync(Link(1), Destination, with: ByRules, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Preparing);

        var request = engine.Transfer(transfer.Id).Request;
        Assert.Equal(new Uri("file:///downloads/films/"), await engine.Host!.PlaceAsync(request, Film, Token));
        await EventuallyAsync(() => manager.Find(transfer.Id)!.Destination.AbsoluteUri == "file:///downloads/films/", "the transfer says where it goes");

        // The rules changed, and it's asked again, before a restart and after it, with the destination it had then
        rules.Folder = "other";
        Assert.Equal(new Uri("file:///downloads/films/"), await engine.Host.PlaceAsync(request, Film, Token));
        await manager.PauseAsync(transfer.Id, Token);
        await manager.DisposeAsync();
        manager = await StartAsync(Options());
        Assert.Equal(new Uri("file:///downloads/films/"), engine.Transfer(transfer.Id).Request.Destination);
        Assert.Equal(new Uri("file:///downloads/films/"), await engine.Host.PlaceAsync(request, Film, Token));
        Assert.Single(rules.Asked);
    }

    [Fact]
    public async Task A_transfer_whose_destination_was_chosen_isnt_placed_and_one_without_a_rule_stays_where_it_goes()
    {
        var engine = new FakeEngine();
        var rules = new Rules("films");
        var manager = await StartAsync(new TransferManagerOptions { Engines = { engine }, Placement = rules });
        var chosen = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var none = await manager.AddAsync(Link(2), Destination, with: ByRules, cancellationToken: Token);
        await StateAsync(manager, none.Id, TransferStatus.Preparing);

        Assert.Equal(Destination, await engine.Host!.PlaceAsync(engine.Transfer(chosen.Id).Request, Film, Token));
        Assert.Empty(rules.Asked);
        rules.Folder = "";
        Assert.Equal(Destination, await engine.Host.PlaceAsync(engine.Transfer(none.Id).Request, Film, Token));
        Assert.Single(rules.Asked);
    }

    [Fact]
    public async Task What_a_transfer_the_rules_placed_continues_as_is_placed_by_them_too_with_its_labels()
    {
        var engine = new FakeEngine();
        var torrents = TorrentEngine();
        var manager = await StartAsync(new TransferManagerOptions { Engines = { torrents, engine }, Placement = new Rules("films") });
        var placed = await manager.AddAsync(Link(1), new Uri("location://downloads/"), labels: ["linux"],
            with: transfer => transfer with { ByRules = true, Folder = "all", GivenTitle = "Film" }, cancellationToken: Token);
        await StateAsync(manager, placed.Id, TransferStatus.Preparing);

        engine.Transfer(placed.Id).Complete("film.torrent");
        await EventuallyAsync(() => torrents.Transfers.Count == 1, "the torrent file continued as a torrent");

        var next = manager.Transfers.Single(transfer => transfer.Engine == "torrents");
        Assert.Equal(["linux"], next.Labels);
        // In the same folder of wherever that is; but it's called what it is itself
        Assert.Equal(("all", null), (next.Folder, next.Title));
        Assert.Equal(new Uri("location://downloads/films/"), await torrents.Host!.PlaceAsync(torrents.Transfers[0].Request, Film, Token));
    }

    #endregion

    #region Files the user moves

    [Fact]
    public async Task Files_move_only_once_no_transfer_that_isnt_completed_uses_them_and_each_transfer_they_are_from_follows()
    {
        var engine = new FakeEngine();
        var store = new FlakyStore();
        var options = Options(engine);
        options.Store = store;
        var manager = await StartAsync(options);
        var downloads = new Uri("location://downloads/");
        var first = await manager.AddAsync(Link(1), downloads, cancellationToken: Token);
        var second = await manager.AddAsync(Link(2), new Uri("location://downloads/films/"), cancellationToken: Token);
        var elsewhere = await manager.AddAsync(Link(3), new Uri("location://nas/films/"), cancellationToken: Token);
        await EventuallyAsync(() => engine.Transfers.Count == 3, "all run");
        engine.Files[first.Id] = ["films/a.mkv", "b.mkv"];
        engine.Files[second.Id] = ["films/c.mkv"];
        engine.Files[elsewhere.Id] = ["films/d.mkv"];
        var files = new Dictionary<string, ITransferFiles>();
        foreach (var transfer in engine.Transfers)
        {
            files[transfer.Request.TransferId] = await engine.Host!.OpenFilesAsync(transfer.Request, Token);
            await files[transfer.Request.TransferId].AddAsync(new SavedFile("e.mkv", "films/e.mkv", null, 1), Token);
        }
        var planned = new ItemMove("downloads", "films", "videos");
        var moves = 0;
        Task<string> MoveAsync(bool deleting = false) => manager.MoveFilesAsync(planned, deleting, () =>
        {
            moves++;
            // As a storage that had to change the name
            return Task.FromResult(("moved", "videos_"));
        }, Token);

        var inUse = await Assert.ThrowsAsync<FilesInUseException>(() => MoveAsync());
        Assert.Equal([first.Id, second.Id], inUse.Transfers.Select(transfer => transfer.Id));
        engine.Transfer(first.Id).Complete();
        await StateAsync(manager, first.Id, TransferStatus.Completed);
        inUse = await Assert.ThrowsAsync<FilesInUseException>(() => MoveAsync());
        Assert.Equal((second.Id, false), (Assert.Single(inUse.Transfers).Id, inUse.Sharing));

        // Completed and sharing, it stops for the move and goes on after, but isn't deleted
        engine.Transfer(second.Id).Complete(seeding: true);
        await StateAsync(manager, second.Id, TransferStatus.Seeding);
        Assert.True((await Assert.ThrowsAsync<FilesInUseException>(() => MoveAsync(deleting: true))).Sharing);
        Assert.Equal((0, 0), (moves, engine.Transfer(second.Id).Pauses));
        store.FailStateOf = first.Id;
        var faults = new List<Exception>();
        manager.Faulted += faults.Add;
        Assert.Equal("moved", await MoveAsync());

        // One that couldn't follow keeps the other from nothing; the one elsewhere needn't
        Assert.Equal("The disk is full", Assert.Single(faults).Message);
        async Task<string?> PathAsync(TransferInfo transfer) => Assert.Single(await files[transfer.Id].GetSavedAsync(Token)).StoragePath;
        Assert.Equal(("films/e.mkv", "videos_/e.mkv", "films/e.mkv"), (await PathAsync(first), await PathAsync(second), await PathAsync(elsewhere)));
        Assert.Equal((1, 1, 1), (moves, engine.Transfer(second.Id).Pauses, engine.Transfer(second.Id).Resumes));
        Assert.Equal([downloads, new Uri("location://downloads/videos_/"), new Uri("location://nas/films/")], manager.Transfers.Select(transfer => transfer.Destination));
    }

    [Fact]
    public async Task Transfers_that_stopped_sharing_for_a_move_that_couldnt_begin_go_on()
    {
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var transfers = new List<TransferInfo>();
        foreach (var number in new[] { 1, 2 })
        {
            transfers.Add(await manager.AddAsync(Link(number), new Uri("location://downloads/"), cancellationToken: Token));
            await StateAsync(manager, transfers[^1].Id, TransferStatus.Preparing);
            engine.Files[transfers[^1].Id] = [$"films/{number}.mkv"];
            engine.Transfer(transfers[^1].Id).Complete(seeding: true);
            await StateAsync(manager, transfers[^1].Id, TransferStatus.Seeding);
        }
        engine.Transfer(transfers[1].Id).PauseFailure = new IOException("It can't stop");

        var why = await Assert.ThrowsAsync<IOException>(() => manager.MoveFilesAsync(new ItemMove("downloads", "films", "videos"), deleting: false,
            () => Task.FromException<(bool, string)>(new InvalidOperationException("It was moved all the same")), Token));

        Assert.Equal("It can't stop", why.Message);
        Assert.Equal((1, 1), (engine.Transfer(transfers[0].Id).Pauses, engine.Transfer(transfers[0].Id).Resumes));
        await StateAsync(manager, transfers[0].Id, TransferStatus.Seeding);
    }

    [Fact]
    public async Task A_transfer_that_reads_whats_to_be_moved_keeps_it_there_until_its_completed()
    {
        var engine = new FakeEngine(scheme: "location");
        var manager = await StartAsync(Options(engine));
        var upload = await manager.AddAsync(new Uri("location://media/films/new/"), Destination, cancellationToken: Token);
        await StateAsync(manager, upload.Id, TransferStatus.Preparing);
        Task MoveAsync(string from) => manager.MoveFilesAsync(new ItemMove("media", from, "elsewhere"), deleting: false, () => Task.FromResult((true, "elsewhere")), Token);

        foreach (var used in new[] { "films", "films/new", "films/new/a.mkv" })
        {
            await Assert.ThrowsAsync<FilesInUseException>(() => MoveAsync(used));
        }
        await MoveAsync("films/newer");
        engine.Transfer(upload.Id).Complete();
        await StateAsync(manager, upload.Id, TransferStatus.Completed);
        await MoveAsync("films");
    }

    #endregion

    #region Routing and the queue

    [Fact]
    public async Task A_reference_no_engine_handles_is_refused()
    {
        var manager = await StartAsync(Options(new FakeEngine()));

        var ex = await Assert.ThrowsAsync<TransferException>(() => manager.AddAsync(new Uri("ftp://host/a"), Destination, cancellationToken: Token));

        Assert.Equal(TransferErrorKind.Unsupported, ex.Kind);
        Assert.Empty(manager.Transfers);
    }

    [Theory]
    // Whole files go anywhere, an upload link too; a program's go through a folder of its own; those whose content comes in
    // any order are written in order where that's all there is
    [InlineData(StorageNeeds.Transfers, true, true, true, true)]
    [InlineData(StorageNeeds.LocalFolder, true, true, true, true)]
    [InlineData(StorageNeeds.RandomAccess, true, true, true, true)]
    public async Task An_engine_is_given_only_destinations_whose_storage_has_what_it_needs(StorageNeeds needs, bool folder, bool localFolder, bool cloud, bool link)
    {
        var engine = new FakeEngine { Needs = needs };
        var options = Options(engine, new NaqelEngine(new NaqelEngineOptions { TargetResolvers = { new UploadLinks() } }));
        options.Locations.Add("films", new FileStorage(Path.GetTempPath()));
        options.Locations.Add("cloud", new CloudStorage(new FileStorage(Path.GetTempPath())));
        var manager = await StartAsync(options);
        var here = new Uri(Path.GetTempPath() + "/films/");

        var added = 0;
        foreach (var (destination, takes) in new[] { (new Uri("location://films/new/"), folder), (here, localFolder), (new Uri("location://cloud/"), cloud), (new Uri("https://example.test/upload"), link), (new Uri("nowhere://host/"), needs == StorageNeeds.Transfers) })
        {
            Assert.Equal(takes, manager.CanSaveTo(engine, destination));
            if (takes)
            {
                await manager.AddAsync(Link(added++), destination, cancellationToken: Token);
                continue;
            }
            var refused = await Assert.ThrowsAsync<ArgumentException>(() => manager.AddAsync(Link(added), destination, cancellationToken: Token));
            Assert.StartsWith($"fake can't save to {destination}", refused.Message, StringComparison.Ordinal);
        }
        Assert.Equal(added, manager.Transfers.Count);

        // A server's own folders are no storage of its transfers, but as locations
        var server = new FakeEngine { Needs = needs };
        var serverOptions = Options(server);
        serverOptions.LocalFiles = false;
        Assert.Equal(needs == StorageNeeds.Transfers, (await StartAsync(serverOptions)).CanSaveTo(server, here));
    }

    [Theory]
    [InlineData("location://films/new/", "location://films/new/", true)]
    [InlineData("location://films/new/", "location://films/new/more/", true)]
    [InlineData("location://films/", "location://films/new/", true)]
    [InlineData("location://films/new/", "location://films/", false)]
    [InlineData("location://films/new/", "location://films/newer/", false)]
    [InlineData("location://films/new/film.mkv", "location://films/new/", false)]
    [InlineData("location://cloud/new/", "location://cloud/new/more/", true)]
    [InlineData("location://cloud/new/", "location://cloud/newer/", false)]
    [InlineData("location://cloud/", "location://films/", false)]
    // A folder of this computer is the same one in a location and by its path
    [InlineData("location://films/new/", "here:new/more/", true)]
    [InlineData("here:new/", "location://films/new/", true)]
    [InlineData("location://films/new/", "here:", false)]
    [InlineData("https://example.test/new/", "https://example.test/new/", false)]
    public async Task A_folder_is_known_to_have_what_would_be_saved_in_it(string source, string destination, bool within)
    {
        var folder = Path.Combine(Path.GetTempPath(), "NaqelIntoItselfTests");
        var options = Options(new FakeEngine());
        options.Locations.Add("films", new FileStorage(folder));
        options.Locations.Add("cloud", new CloudStorage(new FileStorage(folder)));
        Uri LinkOf(string link) => new(link.StartsWith("here:", StringComparison.Ordinal) ? new Uri(folder + "/").AbsoluteUri + link["here:".Length..] : link);

        Assert.Equal(within, (await StartAsync(options)).SavesIntoItself(LinkOf(source), LinkOf(destination)));
    }

    [Fact]
    public async Task Engines_get_the_storages_of_locations_and_of_folders_on_this_computer_where_local_files_are_allowed()
    {
        var folder = Path.Combine(Path.GetTempPath(), "NaqelEngineHostTests");
        var engine = new FakeEngine();
        var options = Options(engine);
        options.Locations.Add("films", new FileStorage(folder));
        await StartAsync(options);
        var host = engine.Host!;

        Assert.Equal(folder, LocalPathIn(host, new Uri("location://films/")));
        Assert.Equal(Path.Combine(folder, "new", "film.mkv"), LocalPathIn(host, new Uri("location://films/new/film.mkv")));
        var file = Path.Combine(Path.GetTempPath(), "film.torrent");
        Assert.Equal(file, LocalPathIn(host, new Uri(file)));
        Assert.Equal(folder, LocalPathIn(host, new Uri(folder + "/")));
        Assert.Null(LocalPathIn(host, new Uri("location://elsewhere/")));
        Assert.Null(LocalPathIn(host, new Uri("https://example.test/film.torrent")));

        // A server's own files are out of reach but through its locations
        var server = new FakeEngine();
        var serverOptions = Options(server);
        serverOptions.LocalFiles = false;
        serverOptions.Locations.Add("films", new FileStorage(folder));
        await StartAsync(serverOptions);
        Assert.Null(LocalPathIn(server.Host!, new Uri(file)));
        Assert.Equal(folder, LocalPathIn(server.Host!, new Uri("location://films/")));

        static string? LocalPathIn(IEngineHost host, Uri reference) =>
            host.TryLocate(reference, out var storage, out var path) ? Assert.IsType<ILocalStorage>(storage, exactMatch: false).LocalPathOf(path) : null;
    }

    [Fact]
    public async Task A_finished_file_another_engine_takes_continues_as_its_transfer_into_the_same_destination_and_both_say_so()
    {
        var naqel = new FakeEngine("naqel", "fake");
        var torrents = TorrentEngine();
        var manager = await StartAsync(Options(torrents, naqel));
        var downloads = new Uri("location://downloads/");

        var download = await manager.AddAsync(Link(1), downloads, writeMode: TransferWriteMode.Fail, cancellationToken: Token);
        naqel.Transfer(download.Id).Complete("film.torrent");
        await StateAsync(manager, download.Id, TransferStatus.Completed);

        await EventuallyAsync(() => manager.Transfers.Count == 2, "the torrent file continued as a transfer");
        var torrent = manager.Transfers.Single(transfer => transfer.Id != download.Id);
        Assert.Equal(("torrents", new Uri("location://downloads/film.torrent"), downloads), (torrent.Engine, torrent.Source, torrent.Destination));
        // It writes as the download did, and its engine is told so
        Assert.Equal(TransferWriteMode.Fail, naqel.Transfer(download.Id).Request.WriteMode);
        Assert.Equal(TransferWriteMode.Fail, torrent.WriteMode);
        await EventuallyAsync(() => torrents.Transfers.Any(transfer => transfer.Request.TransferId == torrent.Id), "the torrent started");
        Assert.Equal(TransferWriteMode.Fail, torrents.Transfer(torrent.Id).Request.WriteMode);
        await EventuallyAsync(() => manager.Find(download.Id)!.ContinuedAs.Count > 0, "the download says what it continued as");
        Assert.Equal([torrent.Id], manager.Find(download.Id)!.ContinuedAs);
        Assert.Equal(download.Id, manager.Find(torrent.Id)!.ContinuedFrom);
    }

    [Fact]
    public async Task Removing_a_transfer_as_a_file_is_handed_over_to_it_keeps_the_next_file_from_nothing()
    {
        var naqel = new FakeEngine("naqel", "fake");
        var torrents = TorrentEngine();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        torrents.AddGate = gate.Task;
        var options = Options(torrents, naqel);
        var added = new EventLog(TransferEventKind.Added);
        options.Observers.Add(added);
        var manager = await StartAsync(options);
        var download = await manager.AddAsync(Link(1), new Uri("location://downloads/"), cancellationToken: Token);

        naqel.Transfer(download.Id).Report(new TransferSnapshot
        {
            State = TransferStatus.Completed,
            ContentComplete = true,
            Files = [.. new[] { "a.torrent", "b.torrent" }.Select(name => new TransferFile(name, name, 10, 10, Done: true, Location: "/downloads/" + name))]
        });
        await EventuallyAsync(() => added.Transfers.Count == 2, "the first file continued as a transfer");
        // The user removes it before its engine has taken it
        var removing = manager.RemoveAsync(added.Transfers[1].Id, cancellationToken: Token);
        gate.SetResult();
        await removing;

        await EventuallyAsync(() => added.Transfers.Count == 3, "the second one did too");
        Assert.Equal(new Uri("location://downloads/b.torrent"), added.Transfers[2].Source);
        // Each says where it's from as it's added
        Assert.All(added.Transfers.Skip(1), transfer => Assert.Equal(download.Id, transfer.ContinuedFrom));
    }

    // The transfers of the events of one kind
    private sealed class EventLog(TransferEventKind kind) : ITransferObserver
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<TransferInfo> _transfers = new();

        public IReadOnlyList<TransferInfo> Transfers => [.. _transfers];

        public Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken)
        {
            if (transferEvent.Kind == kind)
            {
                _transfers.Enqueue(transferEvent.Transfer);
            }
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_finished_file_saved_under_another_name_continues_as_it_was_saved()
    {
        var naqel = new FakeEngine("naqel", "fake");
        var manager = await StartAsync(Options(TorrentEngine(), naqel));

        var download = await manager.AddAsync(Link(1), new Uri("location://downloads/"), cancellationToken: Token);
        // There was a film.torrent already, so it was saved as "film (1).torrent"
        naqel.Transfer(download.Id).Report(new TransferSnapshot
        {
            State = TransferStatus.Completed,
            ContentComplete = true,
            Files = [new TransferFile("", "film.torrent", 10, 10, Done: true, Location: "/srv/downloads/film (1).torrent")]
        });

        await EventuallyAsync(() => manager.Transfers.Count == 2, "the torrent file continued as a transfer");
        Assert.Equal(new Uri("location://downloads/film%20(1).torrent"), manager.Transfers.Single(transfer => transfer.Id != download.Id).Source);
    }

    [Fact]
    public async Task Nothing_continues_when_handing_over_is_off_and_a_transfer_never_continues_with_its_own_engine_or_naqels()
    {
        var naqel = new FakeEngine("naqel", "location");
        var torrents = TorrentEngine();
        var options = Options(torrents, naqel);
        options.StartFollowUps = false;
        var manager = await StartAsync(options);
        var downloads = new Uri("location://downloads/");

        var off = await manager.AddAsync(new Uri("location://inbox/a.bin"), downloads, cancellationToken: Token);
        naqel.Transfer(off.Id).Complete("film.torrent");
        await StateAsync(manager, off.Id, TransferStatus.Completed);

        // A torrent whose content holds a torrent file doesn't start itself again, and Naqel's own engine, which takes
        // any file in a location, would only copy it
        manager.StartFollowUps = true;
        var torrent = await manager.AddAsync(new Uri("location://inbox/b.torrent"), downloads, cancellationToken: Token);
        torrents.Transfer(torrent.Id).Complete("inner.torrent");
        await StateAsync(manager, torrent.Id, TransferStatus.Completed);
        var file = await manager.AddAsync(new Uri("location://inbox/c.bin"), downloads, cancellationToken: Token);
        naqel.Transfer(file.Id).Complete("c.bin");
        await StateAsync(manager, file.Id, TransferStatus.Completed);

        // The events are handled in order, so a transfer added after them comes after any they'd have caused
        var last = await manager.AddAsync(new Uri("location://inbox/d.bin"), downloads, cancellationToken: Token);
        naqel.Transfer(last.Id).Complete("d.torrent");
        await EventuallyAsync(() => manager.Transfers.Count == 5, "the last one continued");
        Assert.Equal(["naqel", "torrents", "naqel", "naqel", "torrents"], manager.Transfers.Select(transfer => transfer.Engine));
    }

    [Fact]
    public async Task A_finished_file_that_cant_continue_says_why_and_its_transfer_stays_completed()
    {
        var naqel = new FakeEngine("naqel", "fake");
        var torrents = new FakeEngine("torrents", "https") { Needs = StorageNeeds.RandomAccess };
        var manager = await StartAsync(Options(torrents, naqel));

        // Nothing uploads there but the engine itself
        var download = await manager.AddAsync(Link(1), new Uri("https://example.test/in/"), cancellationToken: Token);
        naqel.Transfer(download.Id).Complete("film.torrent");

        await EventuallyAsync(() => manager.Find(download.Id)!.FollowUpProblem != null, "the download says why it couldn't continue");
        Assert.StartsWith("film.torrent: torrents can't save to https://example.test/in/", manager.Find(download.Id)!.FollowUpProblem, StringComparison.Ordinal);
        Assert.Equal(TransferStatus.Completed, manager.Find(download.Id)!.State);
        Assert.Single(manager.Transfers);
    }

    [Fact]
    public async Task Pausing_a_transfer_frees_its_place_and_resuming_puts_it_back_in_the_queue()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveTransfers = 1;
        var manager = await StartAsync(options);
        var first = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var second = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        await manager.PauseAsync(first.Id, Token);

        Assert.Equal(TransferStatus.Paused, manager.Find(first.Id)!.State);
        Assert.Equal(1, engine.Transfer(first.Id).Pauses);
        Assert.Equal(TransferStatus.Preparing, manager.Find(second.Id)!.State);

        await manager.ResumeAsync(first.Id, Token);
        Assert.Equal(TransferStatus.Queued, manager.Find(first.Id)!.State);

        engine.Transfer(second.Id).Complete();
        await StateAsync(manager, first.Id, TransferStatus.Transferring);
        Assert.Equal(1, engine.Transfer(first.Id).Resumes);
    }

    [Fact]
    public async Task A_transfer_resumed_before_its_pause_was_reported_runs_and_the_late_report_doesnt_pause_it()
    {
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var transfer = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        engine.Transfer(transfer.Id).Transfer(100);
        await StateAsync(manager, transfer.Id, TransferStatus.Transferring);

        // The engine reports the pause only once resuming waits for the manager, so the report comes after it
        var gate = new TaskCompletionSource();
        engine.Transfer(transfer.Id).PauseGate = gate.Task;
        var pausing = manager.PauseAsync(transfer.Id, Token);
        var resuming = manager.ResumeAsync(transfer.Id, Token);
        gate.SetResult();
        await pausing;
        await resuming;

        engine.Transfer(transfer.Id).Transfer(500);
        await EventuallyAsync(() => manager.Find(transfer.Id)!.Progress.Transferred == 500, "the reports after resuming arrived");
        Assert.Equal(TransferStatus.Transferring, manager.Find(transfer.Id)!.State);
    }

    [Fact]
    public async Task A_queued_transfer_can_be_paused_and_never_starts_until_resumed()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveTransfers = 1;
        var manager = await StartAsync(options);
        var first = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var second = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        await manager.PauseAsync(second.Id, Token);
        engine.Transfer(first.Id).Complete();
        await StateAsync(manager, first.Id, TransferStatus.Completed);

        Assert.Equal(TransferStatus.Paused, manager.Find(second.Id)!.State);
        Assert.Single(engine.Transfers);
    }

    #endregion

    #region States from the engine

    [Fact]
    public async Task A_transfer_the_engine_fails_is_failed_with_the_engines_error_and_can_be_tried_again()
    {
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var transfer = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Transfer(transfer.Id).Fail(TransferErrorKind.Timeout);
        await StateAsync(manager, transfer.Id, TransferStatus.Failed);
        Assert.Equal(TransferErrorKind.Timeout, manager.Find(transfer.Id)!.Error!.Kind);

        await manager.ResumeAsync(transfer.Id, Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Transferring);
        Assert.Null(manager.Find(transfer.Id)!.Error);
        Assert.Equal(1, engine.Transfer(transfer.Id).Resumes);
    }

    [Fact]
    public async Task An_engine_that_refuses_a_transfer_fails_it_and_the_queue_goes_on()
    {
        var engine = new FakeEngine { AddFailure = new TransferException("Not this one", TransferErrorKind.AccessDenied) };
        var options = Options(engine);
        options.MaxActiveTransfers = 1;
        var manager = await StartAsync(options);

        var refused = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        Assert.Equal(TransferStatus.Failed, manager.Find(refused.Id)!.State);
        Assert.Equal(TransferErrorKind.AccessDenied, manager.Find(refused.Id)!.Error!.Kind);

        engine.AddFailure = null;
        var next = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        Assert.Equal(TransferStatus.Preparing, manager.Find(next.Id)!.State);
    }

    [Fact]
    public async Task A_seeding_transfer_completes_once_and_then_follows_the_engine_between_seeding_and_completed()
    {
        var engine = new FakeEngine();
        var observer = new RecordingObserver();
        var options = Options(engine);
        options.Observers.Add(observer);
        var manager = await StartAsync(options);
        var transfer = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Transfer(transfer.Id).Complete(seeding: true);
        await StateAsync(manager, transfer.Id, TransferStatus.Seeding);
        Assert.NotNull(manager.Find(transfer.Id)!.Completed);

        engine.Transfer(transfer.Id).Report(engine.Transfer(transfer.Id).Snapshot with { State = TransferStatus.Completed });
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        await EventuallyAsync(() => observer.Kinds(transfer.Id).Count == 4, "the observer has every change");
        Assert.Equal(
            [TransferEventKind.Added, TransferEventKind.Started, TransferEventKind.Completed, TransferEventKind.StateChanged],
            observer.Kinds(transfer.Id));
        Assert.Equal([TransferStatus.Seeding, TransferStatus.Completed], observer.Events.Skip(2).Select(e => e.Transfer.State));
    }

    #endregion

    #region Transfers from one host

    private static List<int> RunningOf(TransferManager manager) =>
        [.. manager.Transfers.Select((transfer, index) => (transfer, index)).Where(entry => entry.transfer.State != TransferStatus.Queued).Select(entry => entry.index)];

    [Fact]
    public async Task Only_so_many_transfers_run_at_once_from_one_host_while_those_from_others_pass_them()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveTransfers = 3;
        options.MaxActiveTransfersPerHost = 1;
        var manager = await StartAsync(options);

        // The same host however it's written, and transfers without one, which have nothing in common
        var transfers = new List<TransferInfo>();
        foreach (var link in new[] { "fake://a.test/1", "fake://www.A.test/2", "fake://b.test/1", "fake:none", "fake:other", "fake://c.test/1", "fake://c.test/2" })
        {
            transfers.Add(await manager.AddAsync(new Uri(link), Destination, cancellationToken: Token));
        }
        Assert.Equal([0, 2, 3], RunningOf(manager));

        // The next one that may starts, not the next in line
        engine.Transfer(transfers[2].Id).Complete();
        await StateAsync(manager, transfers[4].Id, TransferStatus.Preparing);
        Assert.Equal(TransferStatus.Queued, manager.Find(transfers[1].Id)!.State);
        engine.Transfer(transfers[0].Id).Complete();
        await StateAsync(manager, transfers[1].Id, TransferStatus.Preparing);

        // Of two that could start at once, only one may
        await manager.SetMaxActiveTransfersAsync(10, Token);
        Assert.Equal((TransferStatus.Preparing, TransferStatus.Queued), (manager.Find(transfers[5].Id)!.State, manager.Find(transfers[6].Id)!.State));

        // Without the limit, only the number of all of them counts
        await manager.SetMaxActiveTransfersPerHostAsync(0, Token);
        Assert.Equal(TransferStatus.Preparing, manager.Find(transfers[6].Id)!.State);
        Assert.Equal(0, manager.MaxActiveTransfersPerHost);
    }

    [Fact]
    public async Task An_engine_says_where_its_transfers_come_from_and_how_many_run_from_there()
    {
        // A service that fetches a file host's files, which lets two run at once; one it can't say anything of is the link's
        var engine = new FakeEngine
        {
            Hosts = source => source.Host == "broken.test" ? throw new InvalidOperationException("No idea")
                : source.Host.StartsWith("hoster", StringComparison.Ordinal) ? new TransferHost("service.test") { MaxActiveTransfers = 2 } : null
        };
        var options = Options(engine);
        options.MaxActiveTransfers = 10;
        options.MaxActiveTransfersPerHost = 1;
        var manager = await StartAsync(options);

        foreach (var link in new[] { "fake://hoster1.test/1", "fake://hoster2.test/1", "fake://hoster1.test/2", "fake://broken.test/1", "fake://broken.test/2", "fake://else.test/1" })
        {
            await manager.AddAsync(new Uri(link), Destination, cancellationToken: Token);
        }

        Assert.Equal([0, 1, 3, 5], RunningOf(manager));
    }

    [Fact]
    public async Task Where_transfers_go_counts_as_where_they_come_from_does()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveTransfers = 10;
        options.MaxActiveTransfersPerHost = 1;
        options.Locations.Add("nas", new RemoteStorage(Path.Combine(Path.GetTempPath(), "nas")));
        options.Locations.Add("offsite", new RemoteStorage(Path.Combine(Path.GetTempPath(), "offsite")), maxActiveTransfers: 2);
        options.Locations.Add("any", new RemoteStorage(Path.Combine(Path.GetTempPath(), "any")), maxActiveTransfers: 0);
        options.Locations.Add("disk", new FileStorage(Path.GetTempPath()));
        options.Locations.Add("slow", new FileStorage(Path.GetTempPath()), maxActiveTransfers: 1);
        var manager = await StartAsync(options);

        var number = 0;
        async Task<List<int>> RunningToAsync(params string[] destinations)
        {
            var before = manager.Transfers.Count;
            foreach (var destination in destinations)
            {
                // Each from a site of its own
                await manager.AddAsync(new Uri($"fake://site{++number}.test/1"), new Uri(destination), cancellationToken: Token);
            }
            return [.. RunningOf(manager).Where(index => index >= before).Select(index => index - before)];
        }

        // As many as for any site
        Assert.Equal([0], await RunningToAsync("location://nas/", "location://nas/films/"));
        // As its own limit says, more or any
        Assert.Equal([0, 1], await RunningToAsync("location://offsite/", "location://offsite/", "location://offsite/"));
        Assert.Equal([0, 1], await RunningToAsync("location://any/", "location://any/"));
        // A folder of this computer only counts where it has a limit
        Assert.Equal([0, 1], await RunningToAsync("location://disk/", "location://disk/"));
        Assert.Equal([0], await RunningToAsync("location://slow/", "location://slow/"));
    }

    #endregion

    #region Waiting for a location's storage

    private static readonly Uri OnShare = new("location://nas/");

    // Whether the share the location "nas" is on is there, as the app would say
    private sealed class Share
    {
        public volatile bool Missing = true;

        public TransferManagerOptions Options(ITransferEngine engine, TimeProvider time)
        {
            var options = TransferManagerTests.Options(engine);
            options.TimeProvider = time;
            options.Locations.Add("nas", new FileStorage(Path.GetTempPath()));
            // A new error each time, as from the app
            options.Locations.Missing = (_, _, _) => Task.FromResult(Missing
                ? new TransferError(TransferErrorKind.Network, "The share isn't mounted", IsTransient: true) { Arguments = new Dictionary<string, string> { ["name"] = "NAS" } }
                : null);
            return options;
        }
    }

    private static bool Waits(TransferManager manager, string transferId) =>
        manager.Find(transferId) is { State: TransferStatus.Queued, WaitsUntil: null, Error.Message: "The share isn't mounted" };

    [Fact]
    public async Task A_transfer_whose_share_is_missing_waits_without_a_place_and_goes_on_by_itself_once_its_back()
    {
        var engine = new FakeEngine();
        var time = new ManualTime();
        var share = new Share();
        var observer = new RecordingObserver();
        var options = share.Options(engine, time);
        options.MaxActiveTransfers = 1;
        options.Observers.Add(observer);
        var manager = await StartAsync(options);

        var held = await manager.AddAsync(Link(1), OnShare, cancellationToken: Token);
        var other = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        await StateAsync(manager, other.Id, TransferStatus.Preparing);
        Assert.True(Waits(manager, held.Id));
        engine.Transfer(other.Id).Complete();
        await StateAsync(manager, other.Id, TransferStatus.Completed);

        // Looked at again and again, without a word as long as nothing changed
        var told = observer.Kinds(held.Id).Count;
        time.Advance(TimeSpan.FromMinutes(1));
        await manager.CheckQueueAsync(Token);
        Assert.True(Waits(manager, held.Id));
        Assert.Equal(told, observer.Kinds(held.Id).Count);
        Assert.DoesNotContain(engine.Transfers, transfer => transfer.Request.TransferId == held.Id);

        share.Missing = false;
        time.Advance(TimeSpan.FromSeconds(31));

        await StateAsync(manager, held.Id, TransferStatus.Preparing);
        Assert.Null(manager.Find(held.Id)!.Error);
    }

    [Fact]
    public async Task A_transfer_that_fails_as_its_share_went_away_waits_for_it_and_any_other_fails()
    {
        var engine = new FakeEngine();
        var time = new ManualTime();
        var share = new Share { Missing = false };
        var manager = await StartAsync(share.Options(engine, time));
        var transfer = await manager.AddAsync(Link(1), OnShare, cancellationToken: Token);
        var other = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Preparing);

        share.Missing = true;
        engine.Transfer(transfer.Id).Fail();
        engine.Transfer(other.Id).Fail();

        await StateAsync(manager, other.Id, TransferStatus.Failed);
        await EventuallyAsync(() => Waits(manager, transfer.Id), "the transfer waits for its share");
        share.Missing = false;
        time.Advance(TimeSpan.FromSeconds(31));
        await StateAsync(manager, transfer.Id, TransferStatus.Transferring);
    }

    [Fact]
    public async Task A_transfer_that_waits_for_its_share_can_be_paused_and_keeps_its_files_there()
    {
        var engine = new FakeEngine();
        var share = new Share { Missing = false };
        var manager = await StartAsync(share.Options(engine, new ManualTime()));
        var transfer = await manager.AddAsync(Link(1), OnShare, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Preparing);
        share.Missing = true;
        engine.Transfer(transfer.Id).Fail();
        await EventuallyAsync(() => Waits(manager, transfer.Id), "the transfer waits for its share");

        await manager.PauseAsync(transfer.Id, Token);

        Assert.Equal((TransferStatus.Paused, null), (manager.Find(transfer.Id)!.State, manager.Find(transfer.Id)!.Error));
        var error = await Assert.ThrowsAsync<TransferException>(() => manager.RemoveAsync(transfer.Id, deleteData: true, Token));
        Assert.Equal("The share isn't mounted", error.Message);
        Assert.NotNull(manager.Find(transfer.Id));
        // From the list alone, it can go
        await manager.RemoveAsync(transfer.Id, deleteData: false, Token);
        Assert.Null(manager.Find(transfer.Id));
    }

    #endregion

    #region Waiting to be tried again

    private static readonly TimeSpan TenMinutes = TimeSpan.FromMinutes(10);

    [Fact]
    public async Task A_transfer_asked_to_come_back_later_waits_without_a_place_and_is_tried_again_then()
    {
        var engine = new FakeEngine();
        var time = new ManualTime();
        var observer = new RecordingObserver();
        var options = Options(engine);
        options.MaxActiveTransfers = 1;
        options.TimeProvider = time;
        options.Observers.Add(observer);
        var manager = await StartAsync(options);
        var limited = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var next = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        engine.Transfer(limited.Id).Fail(TransferErrorKind.QuotaExceeded, TenMinutes);

        // Its place goes to the next one, while it waits, saying why and until when
        await StateAsync(manager, next.Id, TransferStatus.Preparing);
        var waiting = manager.Find(limited.Id)!;
        Assert.Equal((TransferStatus.Queued, time.GetUtcNow() + TenMinutes, TransferErrorKind.QuotaExceeded), (waiting.State, waiting.WaitsUntil!.Value, waiting.Error!.Kind));
        engine.Transfer(next.Id).Complete();
        await StateAsync(manager, next.Id, TransferStatus.Completed);
        time.Advance(TenMinutes - TimeSpan.FromSeconds(1));
        var third = await manager.AddAsync(Link(3), Destination, cancellationToken: Token);
        Assert.Equal((TransferStatus.Queued, TransferStatus.Preparing), (manager.Find(limited.Id)!.State, manager.Find(third.Id)!.State));
        engine.Transfer(third.Id).Complete();
        await StateAsync(manager, third.Id, TransferStatus.Completed);

        // Nothing else happens then but the time coming
        time.Advance(TimeSpan.FromSeconds(2));

        await StateAsync(manager, limited.Id, TransferStatus.Transferring);
        Assert.Equal((null, null), (manager.Find(limited.Id)!.WaitsUntil, manager.Find(limited.Id)!.Error));
        Assert.Equal(1, engine.Transfer(limited.Id).Resumes);
        Assert.DoesNotContain(TransferEventKind.Failed, observer.Kinds(limited.Id));
    }

    [Fact]
    public async Task A_waiting_transfer_is_tried_at_once_when_resumed_and_waits_for_the_user_when_paused()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.TimeProvider = new ManualTime();
        var manager = await StartAsync(options);
        var transfer = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Transfer(transfer.Id).Fail(retryDelay: TenMinutes);
        await EventuallyAsync(() => manager.Find(transfer.Id)!.WaitsUntil != null, "the transfer waits");
        await manager.ResumeAsync(transfer.Id, Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Transferring);
        Assert.Equal((null, null), (manager.Find(transfer.Id)!.WaitsUntil, manager.Find(transfer.Id)!.Error));

        engine.Transfer(transfer.Id).Fail(retryDelay: TenMinutes);
        await EventuallyAsync(() => manager.Find(transfer.Id)!.WaitsUntil != null, "the transfer waits again");
        await manager.PauseAsync(transfer.Id, Token);
        var paused = manager.Find(transfer.Id)!;
        Assert.Equal((TransferStatus.Paused, null, null), (paused.State, paused.WaitsUntil, paused.Error));
    }

    [Fact]
    public async Task A_transfer_fails_when_asked_for_a_moment_or_for_too_long_and_after_a_week_of_only_waiting()
    {
        var engine = new FakeEngine();
        var time = new ManualTime();
        var options = Options(engine);
        options.TimeProvider = time;
        var manager = await StartAsync(options);

        foreach (var (delay, n) in new[] { (TransferManager.ShortestWait - TimeSpan.FromSeconds(1), 1), (TransferManager.LongestWait + TimeSpan.FromSeconds(1), 2), (TimeSpan.MaxValue, 3) })
        {
            var failing = await manager.AddAsync(Link(n), Destination, cancellationToken: Token);
            engine.Transfer(failing.Id).Fail(retryDelay: delay);
            await StateAsync(manager, failing.Id, TransferStatus.Failed);
            Assert.Null(manager.Find(failing.Id)!.WaitsUntil);
        }

        // Three days three times are more than a week, unless something moved between
        var transfer = await manager.AddAsync(Link(4), Destination, cancellationToken: Token);
        var days = TimeSpan.FromDays(3);
        async Task WaitAsync()
        {
            engine.Transfer(transfer.Id).Fail(retryDelay: days);
            await EventuallyAsync(() => manager.Find(transfer.Id)!.WaitsUntil != null, "the transfer waits");
            // Once the queue has set the time it's looked at again, by the clock before it moves
            await manager.CheckQueueAsync(Token);
            time.Advance(days + TimeSpan.FromSeconds(1));
            await StateAsync(manager, transfer.Id, TransferStatus.Transferring);
        }
        await WaitAsync();
        await WaitAsync();
        engine.Transfer(transfer.Id).Transfer(100);
        await EventuallyAsync(() => manager.Find(transfer.Id)!.Progress.Transferred == 100, "some bytes arrived");
        await WaitAsync();
        await WaitAsync();
        engine.Transfer(transfer.Id).Fail(retryDelay: days);
        await StateAsync(manager, transfer.Id, TransferStatus.Failed);
    }

    [Fact]
    public async Task A_restart_tries_a_transfer_that_waits_to_come_back_later_at_once()
    {
        var engine = new FakeEngine();
        var store = new MemoryTransferStore();
        var options = Options(engine);
        options.Store = store;
        var manager = await StartAsync(options);
        var waiting = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Transfer(waiting.Id).Fail(retryDelay: TenMinutes);
        await EventuallyAsync(() => manager.Find(waiting.Id)!.WaitsUntil != null, "the transfer waits");
        await manager.DisposeAsync();

        var again = Options(engine);
        again.Store = store;
        manager = await StartAsync(again);
        await StateAsync(manager, waiting.Id, TransferStatus.Transferring);
        Assert.Equal((null, null), (manager.Find(waiting.Id)!.WaitsUntil, manager.Find(waiting.Id)!.Error));
    }

    #endregion

    #region Observers

    [Fact]
    public async Task Observers_get_every_event_in_order()
    {
        var engine = new FakeEngine();
        var observer = new RecordingObserver();
        var options = Options(engine);
        options.Observers.Add(observer);
        var manager = await StartAsync(options);
        var transfer = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Transfer(transfer.Id).Transfer(500);
        await StateAsync(manager, transfer.Id, TransferStatus.Transferring);
        engine.Transfer(transfer.Id).Complete();
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        await manager.RemoveAsync(transfer.Id, cancellationToken: Token);

        await EventuallyAsync(() => observer.Kinds(transfer.Id).Contains(TransferEventKind.Removed), "the observer heard about the removal");
        Assert.Equal(
            [TransferEventKind.Added, TransferEventKind.Started, TransferEventKind.StateChanged, TransferEventKind.Completed, TransferEventKind.Removed],
            observer.Kinds(transfer.Id));
        var states = observer.Events.Where(e => e.Kind == TransferEventKind.StateChanged).Select(e => (e.PreviousState, e.Transfer.State));
        Assert.Equal([(TransferStatus.Preparing, TransferStatus.Transferring)], states);
    }

    [Fact]
    public async Task A_failing_or_slow_observer_never_holds_up_a_transfer()
    {
        var engine = new FakeEngine();
        var gate = new TaskCompletionSource();
        var slow = new RecordingObserver { Gate = gate.Task };
        var failing = new RecordingObserver { Throws = true };
        var options = Options(engine);
        options.Observers.Add(slow);
        options.Observers.Add(failing);
        var manager = await StartAsync(options);
        var failures = 0;
        manager.ObserverFailed += (_, _, _) => Interlocked.Increment(ref failures);

        var transfer = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        engine.Transfer(transfer.Id).Complete();

        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        Assert.Empty(slow.Events);
        await EventuallyAsync(() => Volatile.Read(ref failures) >= 3, "the failing observer had every event");

        gate.SetResult();
        await EventuallyAsync(() => slow.Kinds(transfer.Id).Contains(TransferEventKind.Completed), "the slow observer caught up");
    }

    #endregion

    #region Removing, limits and data

    [Fact]
    public async Task A_completed_transfer_removed_with_its_data_after_a_restart_is_taken_back_by_its_engine_to_delete_it()
    {
        var engine = new FakeEngine();
        var store = new MemoryTransferStore();
        var options = Options(engine);
        options.Store = store;
        var manager = await StartAsync(options);
        var kept = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var deleted = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        engine.Transfer(kept.Id).Complete();
        engine.Transfer(deleted.Id).Complete();
        await StateAsync(manager, kept.Id, TransferStatus.Completed);
        await StateAsync(manager, deleted.Id, TransferStatus.Completed);
        await manager.DisposeAsync();

        var restarted = new TransferManager(new TransferManagerOptions { Store = store, Engines = { engine } });
        _managers.Add(restarted);
        await restarted.StartAsync(Token);
        Assert.Equal(0, engine.Transfer(kept.Id).Attached);

        await restarted.RemoveAsync(kept.Id, cancellationToken: Token);
        await restarted.RemoveAsync(deleted.Id, deleteData: true, Token);

        Assert.Equal((0, (bool?)null), (engine.Transfer(kept.Id).Attached, engine.Transfer(kept.Id).RemovedWithData));
        Assert.Equal((1, (bool?)true), (engine.Transfer(deleted.Id).Attached, engine.Transfer(deleted.Id).RemovedWithData));
    }

    [Fact]
    public async Task Removing_with_data_is_refused_when_the_engine_cant_delete_it()
    {
        var engine = new FakeEngine { Capabilities = new EngineCapabilities { Pause = true } };
        var manager = await StartAsync(Options(engine));
        var transfer = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        await Assert.ThrowsAsync<NotSupportedException>(() => manager.RemoveAsync(transfer.Id, deleteData: true, Token));

        Assert.NotNull(manager.Find(transfer.Id));
        Assert.Null(engine.Transfer(transfer.Id).RemovedWithData);
    }

    [Fact]
    public async Task Limits_reach_the_running_transfer_and_the_engines()
    {
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var transfer = await manager.AddAsync(Link(1), Destination, limits: new TransferLimits { MaxConnections = 2 }, cancellationToken: Token);
        Assert.Equal(2, engine.Transfer(transfer.Id).Request.Limits.MaxConnections);

        await manager.SetTransferLimitsAsync(transfer.Id, new TransferLimits { MaxBytesPerSecond = 1_000 }, Token);
        await manager.SetEngineLimitsAsync(new EngineLimits { MaxBytesPerSecond = 5_000 }, Token);

        Assert.Equal(1_000, engine.Transfer(transfer.Id).Limits!.MaxBytesPerSecond);
        Assert.Equal(1_000, manager.Find(transfer.Id)!.Limits.MaxBytesPerSecond);
        Assert.Equal(5_000, engine.Limits!.MaxBytesPerSecond);
    }

    #endregion

    [Fact]
    public async Task A_report_that_couldnt_be_saved_is_reported_and_the_reports_after_it_still_count()
    {
        var engine = new FakeEngine();
        var store = new FlakyStore();
        var options = Options(engine);
        options.Store = store;
        var manager = await StartAsync(options);
        var faults = new List<Exception>();
        manager.Faulted += fault =>
        {
            lock (faults)
            {
                faults.Add(fault);
            }
        };
        var transfer = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        store.FailNextSave = true;
        engine.Transfer(transfer.Id).Transfer(100);
        await EventuallyAsync(() => faults.Count == 1, "the failed save was reported");
        engine.Transfer(transfer.Id).Complete();

        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
    }

    [Fact]
    public async Task A_transfer_that_couldnt_be_saved_as_it_finished_is_reported_at_once_and_finishes_after_a_restart()
    {
        var engine = new FakeEngine();
        var store = new FlakyStore();
        var options = Options(engine);
        options.Store = store;
        var manager = await StartAsync(options);
        var fault = new TaskCompletionSource<Exception>();
        manager.Faulted += fault.SetResult;
        var transfer = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Preparing);

        store.FailNextSave = true;
        engine.Transfer(transfer.Id).Complete();

        Assert.IsType<IOException>(await fault.Task.WaitAsync(TimeSpan.FromSeconds(10), Token));
        await manager.DisposeAsync();
        manager = await StartAsync(options);
        // Its engine takes it back, and says again that it's done
        await EventuallyAsync(() => manager.Find(transfer.Id)!.Completed != null, "the transfer completed");
    }

    #region Adding many at once

    [Fact]
    public async Task Transfers_added_together_wait_in_their_order_and_start_as_the_queue_lets_them()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveTransfers = 2;
        var manager = await StartAsync(options);

        var added = await manager.AddManyAsync([.. Enumerable.Range(1, 5).Select(n => manager.Prepare(Link(n), Destination, labels: ["many"]))], Token);

        Assert.Equal(Enumerable.Range(1, 5).Select(Link), added.Select(transfer => transfer.Source));
        Assert.All(added, transfer => Assert.Equal(TransferStatus.Queued, transfer.State));
        Assert.Equal(added.Select(transfer => transfer.Id), manager.Transfers.Select(transfer => transfer.Id));
        await EventuallyAsync(() => engine.Transfers.Count == 2, "the first two started");
        Assert.Equal([Link(1), Link(2)], engine.Transfers.Select(transfer => transfer.Request.Source));
    }

    [Fact]
    public async Task Adding_many_doesnt_wait_for_an_engine_that_takes_its_time_to_start_them()
    {
        var gate = new TaskCompletionSource();
        var engine = new FakeEngine { AddGate = gate.Task };
        var manager = await StartAsync(Options(engine));

        var added = await manager.AddManyAsync([manager.Prepare(Link(1), Destination), manager.Prepare(Link(2), Destination)], Token).WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.Empty(engine.Transfers);
        gate.SetResult();
        await StateAsync(manager, added[1].Id, TransferStatus.Preparing);
    }

    [Fact]
    public async Task Adding_many_cancelled_while_the_manager_is_busy_adds_none()
    {
        var gate = new TaskCompletionSource();
        var engine = new FakeEngine { AddGate = gate.Task };
        var manager = await StartAsync(Options(engine));
        var busy = manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var adding = manager.AddManyAsync([manager.Prepare(Link(2), Destination), manager.Prepare(Link(3), Destination)], cancel.Token);
        Assert.False(adding.IsCompleted);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adding);

        gate.SetResult();
        await busy;
        // One added after them shows that nothing of them comes later
        await manager.AddAsync(Link(4), Destination, cancellationToken: Token);
        Assert.Equal([Link(1), Link(4)], manager.Transfers.Select(transfer => transfer.Source));
    }

    [Fact]
    public async Task Transfers_that_cant_be_kept_arent_added()
    {
        var store = new FlakyStore();
        var options = Options(new FakeEngine());
        options.Store = store;
        var manager = await StartAsync(options);

        store.FailNextSave = true;
        await Assert.ThrowsAsync<IOException>(() => manager.AddManyAsync([manager.Prepare(Link(1), Destination), manager.Prepare(Link(2), Destination)], Token));
        store.FailNextSave = true;
        await Assert.ThrowsAsync<IOException>(() => manager.AddAsync(Link(3), Destination, cancellationToken: Token));

        Assert.Empty(manager.Transfers);
    }

    #endregion

    #region Several at once

    [Fact]
    public async Task Pausing_several_starts_none_of_them_in_the_place_of_those_that_ran()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveTransfers = 2;
        var manager = await StartAsync(options);
        var added = await manager.AddManyAsync([.. Enumerable.Range(1, 6).Select(n => manager.Prepare(Link(n), Destination))], Token);
        await EventuallyAsync(() => engine.Transfers.Count == 2, "the first two started");

        // All but the last, the running ones named first
        var failed = await manager.PauseManyAsync([.. added.Take(5).Select(transfer => transfer.Id)], Token);

        Assert.Empty(failed);
        Assert.All(added.Take(5), transfer => Assert.Equal(TransferStatus.Paused, manager.Find(transfer.Id)!.State));
        await EventuallyAsync(() => engine.Transfers.Count == 3, "the one left started");
        Assert.Equal([Link(1), Link(2), Link(6)], engine.Transfers.Select(transfer => transfer.Request.Source));
    }

    [Fact]
    public async Task Several_paused_transfers_continue_in_their_order()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveTransfers = 1;
        var manager = await StartAsync(options);
        var added = await manager.AddManyAsync([.. Enumerable.Range(1, 3).Select(n => manager.Prepare(Link(n), Destination))], Token);
        await EventuallyAsync(() => engine.Transfers.Count == 1, "the first started");
        Assert.Empty(await manager.PauseManyAsync([.. added.Select(transfer => transfer.Id)], Token));

        Assert.Empty(await manager.ResumeManyAsync([.. added.Skip(1).Select(transfer => transfer.Id)], Token));

        await EventuallyAsync(() => engine.Transfers.Count == 2, "the second started");
        Assert.Equal(Link(2), engine.Transfers[1].Request.Source);
        Assert.Equal([TransferStatus.Paused, TransferStatus.Queued], new[] { added[0], added[2] }.Select(transfer => manager.Find(transfer.Id)!.State));
    }

    [Fact]
    public async Task One_of_several_that_cant_be_removed_keeps_none_of_the_others_from_it()
    {
        var keeps = new FakeEngine("keeps", "keeps") { Capabilities = new EngineCapabilities { Pause = true } };
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine, keeps));
        var first = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var kept = await manager.AddAsync(new Uri("keeps://host/a"), Destination, cancellationToken: Token);
        var last = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        var failed = await manager.RemoveManyAsync([first.Id, "missing", kept.Id, last.Id, last.Id], deleteData: true, Token);

        Assert.Equal(2, failed.Count);
        Assert.IsType<KeyNotFoundException>(failed["missing"]);
        Assert.IsType<NotSupportedException>(failed[kept.Id]);
        Assert.Equal(kept.Id, Assert.Single(manager.Transfers).Id);
        Assert.All(new[] { first, last }, transfer => Assert.True(engine.Transfer(transfer.Id).RemovedWithData));
    }

    [Fact]
    public async Task What_changes_of_several_is_kept_in_few_steps_and_then_said()
    {
        var store = new FlakyStore();
        var options = Options(new FakeEngine());
        options.Store = store;
        options.MaxActiveTransfers = 1;
        var manager = await StartAsync(options);
        var ids = (await manager.AddManyAsync([.. Enumerable.Range(1, 300).Select(n => manager.Prepare(Link(n), Destination))], Token)).Select(transfer => transfer.Id).ToList();
        await StateAsync(manager, ids[0], TransferStatus.Preparing);
        var before = store.Writes;

        Assert.Empty(await manager.PauseManyAsync(ids, Token));
        // One for each transfer would wait for the disk 300 times
        Assert.InRange(store.Writes - before, 1, 100);
        Assert.All(await store.LoadAsync(Token), kept => Assert.Equal(TransferStatus.Paused, kept.Transfer.State));

        before = store.Writes;
        Assert.Empty(await manager.RemoveManyAsync(ids, cancellationToken: Token));
        Assert.InRange(store.Writes - before, 1, 100);
        Assert.Empty(await store.LoadAsync(Token));
        Assert.Empty(manager.Transfers);
    }

    [Fact]
    public async Task Pausing_several_cancelled_while_the_manager_is_busy_pauses_none()
    {
        var gate = new TaskCompletionSource();
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var transfer = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        engine.AddGate = gate.Task;
        var busy = manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var pausing = manager.PauseManyAsync([transfer.Id], cancel.Token);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pausing);

        gate.SetResult();
        await busy;
        Assert.NotEqual(TransferStatus.Paused, manager.Find(transfer.Id)!.State);
    }

    #endregion

    /// <summary>
    /// A store that fails one save when asked to, like a disk that's briefly full.
    /// </summary>
    private sealed class FlakyStore : ITransferStore
    {
        private readonly MemoryTransferStore _inner = new();

        public bool FailNextSave { get; set; }

        /// <summary>The transfer whose engine's state can't be kept, if any.</summary>
        public string? FailStateOf { get; set; }

        /// <summary>How often transfers were kept or forgotten, one or several at a time.</summary>
        public int Writes { get; private set; }

        public Task<IReadOnlyList<StoredTransfer>> LoadAsync(CancellationToken cancellationToken) => _inner.LoadAsync(cancellationToken);

        public Task AddAsync(IReadOnlyCollection<StoredTransfer> transfers, CancellationToken cancellationToken)
        {
            FailIfAsked();
            return _inner.AddAsync(transfers, cancellationToken);
        }

        public Task SaveAsync(IReadOnlyCollection<StoredTransfer> transfers, CancellationToken cancellationToken)
        {
            FailIfAsked();
            Writes++;
            return _inner.SaveAsync(transfers, cancellationToken);
        }

        private void FailIfAsked()
        {
            if (FailNextSave)
            {
                FailNextSave = false;
                throw new IOException("The disk is full");
            }
        }

        public Task DeleteAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken)
        {
            Writes++;
            return _inner.DeleteAsync(transferIds, cancellationToken);
        }

        public Task ClearEngineStateAsync(string transferId, CancellationToken cancellationToken) => _inner.ClearEngineStateAsync(transferId, cancellationToken);

        public Task<string?> GetEngineStateAsync(string transferId, string key, CancellationToken cancellationToken) => _inner.GetEngineStateAsync(transferId, key, cancellationToken);

        public Task SetEngineStateAsync(string transferId, string key, string? value, CancellationToken cancellationToken) =>
            transferId == FailStateOf ? throw new IOException("The disk is full") : _inner.SetEngineStateAsync(transferId, key, value, cancellationToken);
    }

    #region Restarts

    [Fact]
    public async Task After_a_restart_running_transfers_are_reattached_and_continue_while_paused_and_completed_ones_stay()
    {
        var engine = new FakeEngine();
        var store = new MemoryTransferStore();
        var options = Options(engine);
        options.Store = store;
        var manager = await StartAsync(options);
        var running = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var paused = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        var completed = await manager.AddAsync(Link(3), Destination, cancellationToken: Token);
        engine.Transfer(running.Id).Transfer(300);
        await manager.PauseAsync(paused.Id, Token);
        engine.Transfer(completed.Id).Complete();
        await StateAsync(manager, completed.Id, TransferStatus.Completed);
        await StateAsync(manager, running.Id, TransferStatus.Transferring);
        await manager.DisposeAsync();

        var again = Options(engine);
        again.Store = store;
        var restarted = await StartAsync(again);

        await StateAsync(restarted, running.Id, TransferStatus.Transferring);
        Assert.Equal(1, engine.Transfer(running.Id).Attached);
        Assert.Equal(1, engine.Transfer(running.Id).Resumes);
        Assert.Equal(TransferStatus.Paused, restarted.Find(paused.Id)!.State);
        Assert.Equal(TransferStatus.Completed, restarted.Find(completed.Id)!.State);
        Assert.Equal(0, engine.Transfer(completed.Id).Attached);
        Assert.Equal([running.Id, paused.Id, completed.Id], restarted.Transfers.Select(transfer => transfer.Id));
    }

    [Fact]
    public async Task A_transfer_its_engine_forgot_starts_over_and_one_without_its_engine_fails()
    {
        var engine = new FakeEngine();
        var gone = new FakeEngine("gone", "gone");
        var store = new MemoryTransferStore();
        var options = Options(engine, gone);
        options.Store = store;
        var manager = await StartAsync(options);
        var forgotten = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var orphan = await manager.AddAsync(new Uri("gone://host/a"), Destination, cancellationToken: Token);
        await manager.DisposeAsync();

        engine.ForgetTransfers = true;
        var again = Options(engine);
        again.Store = store;
        var restarted = await StartAsync(again);

        await StateAsync(restarted, forgotten.Id, TransferStatus.Preparing);
        Assert.Equal(2, engine.Transfers.Count(transfer => transfer.Request.TransferId == forgotten.Id));
        var failed = restarted.Find(orphan.Id)!;
        Assert.Equal(TransferStatus.Failed, failed.State);
        Assert.Equal(TransferErrorKind.Unsupported, failed.Error!.Kind);
    }

    #endregion

    #region Engines and observers while the manager runs

    [Fact]
    public async Task An_engine_with_a_running_transfer_cant_be_removed_and_a_removed_one_takes_its_transfers_back_when_added_again()
    {
        var engine = new FakeEngine("plugin", "fake");
        var manager = await StartAsync(Options(new FakeEngine("own", "own")));
        await manager.AddEngineAsync(engine, Token);
        var transfer = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Preparing);

        var refused = await Assert.ThrowsAsync<PluginInUseException>(() => manager.RemoveEngineAsync("plugin", Token));
        await manager.PauseAsync(transfer.Id, Token);
        await manager.RemoveEngineAsync("plugin", Token);
        var stuck = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.ResumeAsync(transfer.Id, Token));
        var unhandled = await Assert.ThrowsAsync<TransferException>(() => manager.AddAsync(Link(2), Destination, cancellationToken: Token));
        await manager.AddEngineAsync(engine, Token);
        await manager.ResumeAsync(transfer.Id, Token);

        Assert.Equal([transfer.Id], refused.Transfers.Select(running => running.Id));
        Assert.Contains("plugin", stuck.Message, StringComparison.Ordinal);
        Assert.Equal(TransferErrorKind.Unsupported, unhandled.Kind);
        Assert.Equal(["plugin", "own"], manager.Engines.Select(known => known.Name));
        await StateAsync(manager, transfer.Id, TransferStatus.Transferring);
        Assert.Equal((1, 1), (engine.Transfer(transfer.Id).Attached, engine.Transfer(transfer.Id).Resumes));
    }

    [Fact]
    public async Task An_observer_added_while_the_manager_runs_hears_of_transfers_until_its_removed()
    {
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var observer = new RecordingObserver();

        await manager.AddObserverAsync(observer, Token);
        var first = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        engine.Transfer(first.Id).Complete();
        await StateAsync(manager, first.Id, TransferStatus.Completed);
        await EventuallyAsync(() => observer.Events.Any(seen => seen.Kind == TransferEventKind.Completed), "the observer heard the transfer complete");
        await manager.RemoveObserverAsync(observer, Token);
        var heard = observer.Events.Count;
        var second = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        engine.Transfer(second.Id).Complete();
        await StateAsync(manager, second.Id, TransferStatus.Completed);

        Assert.Equal(heard, observer.Events.Count);
    }

    #endregion
}
