using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager.Tests;

/// <summary>
/// The manager with fake engines: routing, the queue, states, completion steps, hooks, data and restarts.
/// </summary>
public sealed class JobManagerTests : IAsyncDisposable
{
    private static readonly Uri Destination = new("file:///downloads/");
    private readonly List<JobManager> _managers = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        foreach (var manager in _managers)
        {
            await manager.DisposeAsync();
        }
    }

    private async Task<JobManager> StartAsync(JobManagerOptions options)
    {
        var manager = new JobManager(options);
        _managers.Add(manager);
        await manager.StartAsync(Token);
        return manager;
    }

    private static JobManagerOptions Options(params ITransferEngine[] engines)
    {
        var options = new JobManagerOptions();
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

    private static Task StateAsync(JobManager manager, string jobId, JobState state) =>
        EventuallyAsync(() => manager.Find(jobId)?.State == state, $"the job is {state}, not {manager.Find(jobId)?.State}");

    private static Uri Link(int n) => new($"fake://host/{n}");

    // An engine that takes torrent files, as BitTorrent does
    private static FakeEngine TorrentEngine() => new("torrents", "location") { Handles = reference => reference.AbsolutePath.EndsWith(".torrent", StringComparison.Ordinal) };

    #region Links with passwords

    [Fact]
    public async Task A_links_password_goes_to_its_engine_alone_also_after_a_restart_and_goes_with_the_job()
    {
        var engine = new FakeEngine();
        var store = new MemoryJobStore();
        var secrets = new MemorySecretStore();
        var observer = new RecordingObserver();
        JobManagerOptions Options() => new() { Engines = { engine }, Store = store, Secrets = secrets, Observers = { observer } };
        var (link, destination) = (new Uri("fake://me:p%40ss@host/a%20b"), new Uri("fake://you:other@host/up/"));
        var manager = await StartAsync(Options());
        var job = await manager.AddAsync(link, destination, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Preparing);

        void OnlyTheEngineHasThem()
        {
            var request = engine.Job(job.Id).Request;
            Assert.Equal((link.OriginalString, destination.OriginalString), (request.Reference.OriginalString, request.Destination.OriginalString));
            var shown = manager.Find(job.Id)!;
            Assert.Equal(("fake://host/a%20b", "fake://host/up/"), (shown.Reference.OriginalString, shown.Destination.OriginalString));
        }
        OnlyTheEngineHasThem();
        Assert.Equal("fake://host/a%20b", job.Reference.OriginalString);

        await manager.PauseAsync(job.Id, Token);
        await manager.DisposeAsync();
        manager = await StartAsync(Options());
        Assert.Equal(1, engine.Job(job.Id).Attached);
        OnlyTheEngineHasThem();

        // Whatever an engine says of the link it got
        await manager.ResumeAsync(job.Id, Token);
        await StateAsync(manager, job.Id, JobState.Preparing);
        engine.Job(job.Id).Report(new JobSnapshot
        {
            State = JobState.Failed,
            Error = new JobError(TransferErrorKind.NotFound, $"{link} and {link.AbsoluteUri} not found", IsTransient: false) { Arguments = new Dictionary<string, string> { ["link"] = link.AbsoluteUri } }
        });
        await StateAsync(manager, job.Id, JobState.Failed);
        var failed = manager.Find(job.Id)!;
        Assert.Equal("fake://host/a%20b", failed.Error!.Arguments["link"]);
        Assert.DoesNotContain("ss@", failed.Error.Message + failed.Progress.Error!.Message, StringComparison.Ordinal);

        var kept = Assert.Single(await store.LoadAsync(Token));
        var everything = System.Text.Json.JsonSerializer.Serialize(kept.Job) + string.Concat(observer.Events.Select(each => System.Text.Json.JsonSerializer.Serialize(each.Job)));
        Assert.DoesNotContain("p%40ss", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("other@", everything, StringComparison.Ordinal);

        Assert.NotNull(await secrets.GetAsync($"naqel.job-passwords:{job.Id}", "links", Token));
        await manager.RemoveAsync(job.Id, cancellationToken: Token);
        Assert.Null(await secrets.GetAsync($"naqel.job-passwords:{job.Id}", "links", Token));
    }

    [Fact]
    public async Task The_password_of_the_place_a_rule_gives_a_job_goes_to_its_engine_alone_too()
    {
        var engine = new FakeEngine();
        var store = new MemoryJobStore();
        var secrets = new MemorySecretStore();
        var place = new Uri("fake://me:secret@host/films/");
        JobManagerOptions Options() => new() { Engines = { engine }, Store = store, Secrets = secrets, Placement = new Rules(place.AbsoluteUri[..^1]) };
        var manager = await StartAsync(Options());
        var job = await manager.AddAsync(Link(1), Destination, data: PlacedByRules, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Preparing);

        Assert.Equal(place, await engine.Host!.PlaceAsync(engine.Job(job.Id).Request, Film, Token));
        await EventuallyAsync(() => manager.Find(job.Id)!.Destination.OriginalString == "fake://host/films/", "the job says where it goes");
        await manager.PauseAsync(job.Id, Token);
        await manager.DisposeAsync();
        manager = await StartAsync(Options());

        Assert.Equal("fake://host/films/", manager.Find(job.Id)!.Destination.OriginalString);
        Assert.Equal(place.OriginalString, engine.Job(job.Id).Request.Destination.OriginalString);
        Assert.Equal(place.OriginalString, (await engine.Host.PlaceAsync(engine.Job(job.Id).Request, Film, Token)).OriginalString);
    }

    #endregion

    #region Where the rules place a job

    // Places each job in a folder, and counts how often it was asked
    private sealed class Rules(string folder) : IJobPlacement
    {
        public string Folder { get; set; } = folder;

        public List<JobContent> Asked { get; } = [];

        public Uri? Place(JobInfo job, ITransferEngine engine, JobContent content)
        {
            lock (Asked)
            {
                Asked.Add(content);
            }
            return Folder.Length == 0 ? null : new Uri(job.Destination, Folder + "/");
        }
    }

    private static readonly Dictionary<string, string> PlacedByRules = new(StringComparer.Ordinal) { [JobData.ByRules] = "true" };

    private static readonly JobContent Film = new() { Files = [new ContentFile("film.mkv", 10)] };

    [Fact]
    public async Task A_job_the_rules_place_goes_where_they_say_once_and_stays_there_through_a_restart()
    {
        var engine = new FakeEngine();
        var store = new MemoryJobStore();
        var rules = new Rules("films");
        JobManagerOptions Options() => new() { Engines = { engine }, Store = store, Placement = rules };
        var manager = await StartAsync(Options());
        var job = await manager.AddAsync(Link(1), Destination, data: PlacedByRules, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Preparing);

        var request = engine.Job(job.Id).Request;
        Assert.Equal(new Uri("file:///downloads/films/"), await engine.Host!.PlaceAsync(request, Film, Token));
        await EventuallyAsync(() => manager.Find(job.Id)!.Destination.AbsoluteUri == "file:///downloads/films/", "the job says where it goes");

        // The rules changed, and it's asked again, before a restart and after it, with the destination it had then
        rules.Folder = "other";
        Assert.Equal(new Uri("file:///downloads/films/"), await engine.Host.PlaceAsync(request, Film, Token));
        await manager.PauseAsync(job.Id, Token);
        await manager.DisposeAsync();
        manager = await StartAsync(Options());
        Assert.Equal(new Uri("file:///downloads/films/"), engine.Job(job.Id).Request.Destination);
        Assert.Equal(new Uri("file:///downloads/films/"), await engine.Host.PlaceAsync(request, Film, Token));
        Assert.Single(rules.Asked);
    }

    [Fact]
    public async Task A_job_whose_destination_was_chosen_isnt_placed_and_one_without_a_rule_stays_where_it_goes()
    {
        var engine = new FakeEngine();
        var rules = new Rules("films");
        var manager = await StartAsync(new JobManagerOptions { Engines = { engine }, Placement = rules });
        var chosen = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var none = await manager.AddAsync(Link(2), Destination, data: PlacedByRules, cancellationToken: Token);
        await StateAsync(manager, none.Id, JobState.Preparing);

        Assert.Equal(Destination, await engine.Host!.PlaceAsync(engine.Job(chosen.Id).Request, Film, Token));
        Assert.Empty(rules.Asked);
        rules.Folder = "";
        Assert.Equal(Destination, await engine.Host.PlaceAsync(engine.Job(none.Id).Request, Film, Token));
        Assert.Single(rules.Asked);
    }

    [Fact]
    public async Task What_a_job_the_rules_placed_continues_as_is_placed_by_them_too_with_its_labels()
    {
        var engine = new FakeEngine();
        var torrents = TorrentEngine();
        var manager = await StartAsync(new JobManagerOptions { Engines = { torrents, engine }, Placement = new Rules("films") });
        var placed = await manager.AddAsync(Link(1), new Uri("location://downloads/"), labels: ["linux"],
            data: new Dictionary<string, string>(PlacedByRules) { [JobData.Folder] = "all", [JobData.Title] = "Film" }, cancellationToken: Token);
        await StateAsync(manager, placed.Id, JobState.Preparing);

        engine.Job(placed.Id).Complete("film.torrent");
        await EventuallyAsync(() => torrents.Jobs.Count == 1, "the torrent file continued as a torrent");

        var next = manager.Jobs.Single(job => job.Engine == "torrents");
        Assert.Equal(["linux"], next.Labels);
        // In the same folder of wherever that is; but it's called what it is itself
        Assert.Equal(("all", null), (next.Data[JobData.Folder], next.Title));
        Assert.Equal(new Uri("location://downloads/films/"), await torrents.Host!.PlaceAsync(torrents.Jobs[0].Request, Film, Token));
    }

    #endregion

    #region Files the user moves

    [Fact]
    public async Task Files_move_only_once_no_job_that_isnt_completed_uses_them_and_each_job_they_are_from_follows()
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
        await EventuallyAsync(() => engine.Jobs.Count == 3, "all run");
        engine.Files[first.Id] = ["films/a.mkv", "b.mkv"];
        engine.Files[second.Id] = ["films/c.mkv"];
        engine.Files[elsewhere.Id] = ["films/d.mkv"];
        var files = new Dictionary<string, IJobFiles>();
        foreach (var job in engine.Jobs)
        {
            files[job.Request.JobId] = await engine.Host!.OpenFilesAsync(job.Request, Token);
            await files[job.Request.JobId].AddAsync(new SavedFile("e.mkv", "films/e.mkv", null, 1), Token);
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
        Assert.Equal([first.Id, second.Id], inUse.Jobs.Select(job => job.Id));
        engine.Job(first.Id).Complete();
        await StateAsync(manager, first.Id, JobState.Completed);
        inUse = await Assert.ThrowsAsync<FilesInUseException>(() => MoveAsync());
        Assert.Equal((second.Id, false), (Assert.Single(inUse.Jobs).Id, inUse.Sharing));

        // Completed and sharing, it stops for the move and goes on after, but isn't deleted
        engine.Job(second.Id).Complete(seeding: true);
        await StateAsync(manager, second.Id, JobState.Seeding);
        Assert.True((await Assert.ThrowsAsync<FilesInUseException>(() => MoveAsync(deleting: true))).Sharing);
        Assert.Equal((0, 0), (moves, engine.Job(second.Id).Pauses));
        store.FailStateOf = first.Id;
        var faults = new List<Exception>();
        manager.Faulted += faults.Add;
        Assert.Equal("moved", await MoveAsync());

        // One that couldn't follow keeps the other from nothing; the one elsewhere needn't
        Assert.Equal("The disk is full", Assert.Single(faults).Message);
        async Task<string?> PathAsync(JobInfo job) => Assert.Single(await files[job.Id].GetSavedAsync(Token)).StoragePath;
        Assert.Equal(("films/e.mkv", "videos_/e.mkv", "films/e.mkv"), (await PathAsync(first), await PathAsync(second), await PathAsync(elsewhere)));
        Assert.Equal((1, 1, 1), (moves, engine.Job(second.Id).Pauses, engine.Job(second.Id).Resumes));
        Assert.Equal([downloads, new Uri("location://downloads/videos_/"), new Uri("location://nas/films/")], manager.Jobs.Select(job => job.Destination));
    }

    [Fact]
    public async Task Jobs_that_stopped_sharing_for_a_move_that_couldnt_begin_go_on()
    {
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var jobs = new List<JobInfo>();
        foreach (var number in new[] { 1, 2 })
        {
            jobs.Add(await manager.AddAsync(Link(number), new Uri("location://downloads/"), cancellationToken: Token));
            await StateAsync(manager, jobs[^1].Id, JobState.Preparing);
            engine.Files[jobs[^1].Id] = [$"films/{number}.mkv"];
            engine.Job(jobs[^1].Id).Complete(seeding: true);
            await StateAsync(manager, jobs[^1].Id, JobState.Seeding);
        }
        engine.Job(jobs[1].Id).PauseFailure = new IOException("It can't stop");

        var why = await Assert.ThrowsAsync<IOException>(() => manager.MoveFilesAsync(new ItemMove("downloads", "films", "videos"), deleting: false,
            () => Task.FromException<(bool, string)>(new InvalidOperationException("It was moved all the same")), Token));

        Assert.Equal("It can't stop", why.Message);
        Assert.Equal((1, 1), (engine.Job(jobs[0].Id).Pauses, engine.Job(jobs[0].Id).Resumes));
        await StateAsync(manager, jobs[0].Id, JobState.Seeding);
    }

    [Fact]
    public async Task A_job_that_reads_whats_to_be_moved_keeps_it_there_until_its_completed()
    {
        var engine = new FakeEngine(scheme: "location");
        var manager = await StartAsync(Options(engine));
        var upload = await manager.AddAsync(new Uri("location://media/films/new/"), Destination, cancellationToken: Token);
        await StateAsync(manager, upload.Id, JobState.Preparing);
        Task MoveAsync(string from) => manager.MoveFilesAsync(new ItemMove("media", from, "elsewhere"), deleting: false, () => Task.FromResult((true, "elsewhere")), Token);

        foreach (var used in new[] { "films", "films/new", "films/new/a.mkv" })
        {
            await Assert.ThrowsAsync<FilesInUseException>(() => MoveAsync(used));
        }
        await MoveAsync("films/newer");
        engine.Job(upload.Id).Complete();
        await StateAsync(manager, upload.Id, JobState.Completed);
        await MoveAsync("films");
    }

    #endregion

    #region Routing and the queue

    [Fact]
    public async Task A_job_goes_to_the_first_engine_that_handles_its_reference()
    {
        var torrents = new FakeEngine("torrents", "magnet");
        var fallback = new FakeEngine("naqel", "fake");
        var manager = await StartAsync(Options(torrents, fallback));

        var magnet = await manager.AddAsync(new Uri("magnet:?xt=urn:btih:abc"), Destination, cancellationToken: Token);
        var link = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        Assert.Equal("torrents", magnet.Engine);
        Assert.Equal("naqel", link.Engine);
        await StateAsync(manager, magnet.Id, JobState.Preparing);
        Assert.Single(torrents.Jobs);
        Assert.Single(fallback.Jobs);
    }

    [Fact]
    public async Task A_reference_no_engine_handles_is_refused()
    {
        var manager = await StartAsync(Options(new FakeEngine()));

        var ex = await Assert.ThrowsAsync<TransferException>(() => manager.AddAsync(new Uri("ftp://host/a"), Destination, cancellationToken: Token));

        Assert.Equal(TransferErrorKind.Unsupported, ex.Kind);
        Assert.Empty(manager.Jobs);
    }

    [Fact]
    public async Task A_job_goes_to_the_engine_named_when_it_handles_the_link_or_can_be_chosen_for_any()
    {
        var videos = new FakeEngine("videos", "https") { Handles = reference => reference.Host == "videos.test", Capabilities = new EngineCapabilities { AcceptsAnyLink = true } };
        var torrents = new FakeEngine("torrents", "magnet");
        var direct = new FakeEngine("naqel", "https");
        var manager = await StartAsync(Options(videos, torrents, direct));
        var page = new Uri("https://example.test/page");

        Assert.Equal("naqel", (await manager.AddAsync(page, Destination, cancellationToken: Token)).Engine);
        Assert.Equal("videos", (await manager.AddAsync(page, Destination, resolver: "videos", cancellationToken: Token)).Engine);
        Assert.Equal("naqel", (await manager.AddAsync(new Uri("https://videos.test/1"), Destination, resolver: "naqel", cancellationToken: Token)).Engine);

        // One that only takes its own links isn't chosen for another, and one that isn't there not at all
        var refused = await Assert.ThrowsAsync<TransferException>(() => manager.AddAsync(page, Destination, resolver: "torrents", cancellationToken: Token));
        Assert.Equal(TransferErrorKind.Unsupported, refused.Kind);
        await Assert.ThrowsAsync<ArgumentException>(() => manager.AddAsync(page, Destination, resolver: "nothing", cancellationToken: Token));
        Assert.Equal(3, manager.Jobs.Count);
    }

    [Fact]
    public async Task A_job_keeps_the_settings_given_for_its_engine_and_hands_them_over_with_it()
    {
        var quality = new SettingDefinition("quality", "Quality", SettingKind.Choice) { Choices = ["best", "720"] };
        var videos = new FakeEngine("videos", "https") { JobSettings = [quality, new SettingDefinition("subtitles", "Subtitles", SettingKind.Boolean)] };
        var store = new MemoryJobStore();
        var options = Options(videos);
        options.Store = store;
        var manager = await StartAsync(options);
        Dictionary<string, IReadOnlyDictionary<string, string>> settings = new()
        {
            ["videos"] = new Dictionary<string, string> { ["quality"] = "720" },
            ["other"] = new Dictionary<string, string> { ["anything"] = "else" }
        };

        var job = await manager.AddAsync(new Uri("https://videos.test/1"), Destination, resolverSettings: settings, cancellationToken: Token);

        Assert.Equal(new Dictionary<string, string> { ["quality"] = "720" }, job.Settings);
        Assert.Equal(job.Settings, videos.Job(job.Id).Request.Settings);
        Assert.Equal(job.Settings, Assert.Single(await store.LoadAsync(Token)).Job.Settings);
        // Without any, it has none, and the engine decides
        Assert.Empty((await manager.AddAsync(new Uri("https://videos.test/2"), Destination, cancellationToken: Token)).Settings);

        // A setting the engine hasn't, or a value its kind can't have, is refused
        foreach (var wrong in new[] { new Dictionary<string, string> { ["speed"] = "fast" }, new() { ["quality"] = "4k" }, new() { ["subtitles"] = "maybe" } })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => manager.AddAsync(new Uri("https://videos.test/3"), Destination,
                resolverSettings: new Dictionary<string, IReadOnlyDictionary<string, string>> { ["videos"] = wrong }, cancellationToken: Token));
        }
        Assert.Equal(2, manager.Jobs.Count);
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
        Assert.Equal(added, manager.Jobs.Count);

        // A server's own folders are no storage of its jobs, but as locations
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
    public async Task A_folder_is_known_to_have_what_would_be_saved_in_it(string reference, string destination, bool within)
    {
        var folder = Path.Combine(Path.GetTempPath(), "NaqelIntoItselfTests");
        var options = Options(new FakeEngine());
        options.Locations.Add("films", new FileStorage(folder));
        options.Locations.Add("cloud", new CloudStorage(new FileStorage(folder)));
        Uri LinkOf(string link) => new(link.StartsWith("here:", StringComparison.Ordinal) ? new Uri(folder + "/").AbsoluteUri + link["here:".Length..] : link);

        Assert.Equal(within, (await StartAsync(options)).SavesIntoItself(LinkOf(reference), LinkOf(destination)));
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
    public async Task A_finished_file_another_engine_takes_continues_as_its_job_into_the_same_destination_and_both_say_so()
    {
        var naqel = new FakeEngine("naqel", "fake");
        var torrents = TorrentEngine();
        var manager = await StartAsync(Options(torrents, naqel));
        var downloads = new Uri("location://downloads/");

        var download = await manager.AddAsync(Link(1), downloads, writeMode: WriteMode.Fail, cancellationToken: Token);
        naqel.Job(download.Id).Complete("film.torrent");
        await StateAsync(manager, download.Id, JobState.Completed);

        await EventuallyAsync(() => manager.Jobs.Count == 2, "the torrent file continued as a job");
        var torrent = manager.Jobs.Single(job => job.Id != download.Id);
        Assert.Equal(("torrents", new Uri("location://downloads/film.torrent"), downloads), (torrent.Engine, torrent.Reference, torrent.Destination));
        // It writes as the download did, and its engine is told so
        Assert.Equal(WriteMode.Fail, naqel.Job(download.Id).Request.WriteMode);
        Assert.Equal(WriteMode.Fail, torrent.WriteMode);
        await EventuallyAsync(() => torrents.Jobs.Any(job => job.Request.JobId == torrent.Id), "the torrent started");
        Assert.Equal(WriteMode.Fail, torrents.Job(torrent.Id).Request.WriteMode);
        await EventuallyAsync(() => manager.Find(download.Id)!.Data.ContainsKey(JobData.ContinuedAs), "the download says what it continued as");
        Assert.Equal(torrent.Id, manager.Find(download.Id)!.Data[JobData.ContinuedAs]);
        Assert.Equal(download.Id, manager.Find(torrent.Id)!.Data[JobData.ContinuedFrom]);
    }

    [Fact]
    public async Task Removing_a_job_as_a_file_is_handed_over_to_it_keeps_the_next_file_from_nothing()
    {
        var naqel = new FakeEngine("naqel", "fake");
        var torrents = TorrentEngine();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        torrents.AddGate = gate.Task;
        var options = Options(torrents, naqel);
        var added = new EventLog(JobEventKind.Added);
        options.Observers.Add(added);
        var manager = await StartAsync(options);
        var download = await manager.AddAsync(Link(1), new Uri("location://downloads/"), cancellationToken: Token);

        naqel.Job(download.Id).Report(new JobSnapshot
        {
            State = JobState.Completed,
            ContentComplete = true,
            Files = [.. new[] { "a.torrent", "b.torrent" }.Select(name => new JobFile(name, name, 10, 10, Done: true, Location: "/downloads/" + name))]
        });
        await EventuallyAsync(() => added.Jobs.Count == 2, "the first file continued as a job");
        // The user removes it before its engine has taken it
        var removing = manager.RemoveAsync(added.Jobs[1].Id, cancellationToken: Token);
        gate.SetResult();
        await removing;

        await EventuallyAsync(() => added.Jobs.Count == 3, "the second one did too");
        Assert.Equal(new Uri("location://downloads/b.torrent"), added.Jobs[2].Reference);
        // Each says where it's from as it's added
        Assert.All(added.Jobs.Skip(1), job => Assert.Equal(download.Id, job.Data.GetValueOrDefault(JobData.ContinuedFrom)));
    }

    // The jobs of the events of one kind
    private sealed class EventLog(JobEventKind kind) : IJobObserver
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<JobInfo> _jobs = new();

        public IReadOnlyList<JobInfo> Jobs => [.. _jobs];

        public Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
        {
            if (jobEvent.Kind == kind)
            {
                _jobs.Enqueue(jobEvent.Job);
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
        naqel.Job(download.Id).Report(new JobSnapshot
        {
            State = JobState.Completed,
            ContentComplete = true,
            Files = [new JobFile("", "film.torrent", 10, 10, Done: true, Location: "/srv/downloads/film (1).torrent")]
        });

        await EventuallyAsync(() => manager.Jobs.Count == 2, "the torrent file continued as a job");
        Assert.Equal(new Uri("location://downloads/film%20(1).torrent"), manager.Jobs.Single(job => job.Id != download.Id).Reference);
    }

    [Fact]
    public async Task Nothing_continues_when_handing_over_is_off_and_a_job_never_continues_with_its_own_engine_or_naqels()
    {
        var naqel = new FakeEngine("naqel", "location");
        var torrents = TorrentEngine();
        var options = Options(torrents, naqel);
        options.StartFollowUps = false;
        var manager = await StartAsync(options);
        var downloads = new Uri("location://downloads/");

        var off = await manager.AddAsync(new Uri("location://inbox/a.bin"), downloads, cancellationToken: Token);
        naqel.Job(off.Id).Complete("film.torrent");
        await StateAsync(manager, off.Id, JobState.Completed);

        // A torrent whose content holds a torrent file doesn't start itself again, and Naqel's own engine, which takes
        // any file in a location, would only copy it
        manager.StartFollowUps = true;
        var torrent = await manager.AddAsync(new Uri("location://inbox/b.torrent"), downloads, cancellationToken: Token);
        torrents.Job(torrent.Id).Complete("inner.torrent");
        await StateAsync(manager, torrent.Id, JobState.Completed);
        var file = await manager.AddAsync(new Uri("location://inbox/c.bin"), downloads, cancellationToken: Token);
        naqel.Job(file.Id).Complete("c.bin");
        await StateAsync(manager, file.Id, JobState.Completed);

        // The events are handled in order, so a job added after them comes after any they'd have caused
        var last = await manager.AddAsync(new Uri("location://inbox/d.bin"), downloads, cancellationToken: Token);
        naqel.Job(last.Id).Complete("d.torrent");
        await EventuallyAsync(() => manager.Jobs.Count == 5, "the last one continued");
        Assert.Equal(["naqel", "torrents", "naqel", "naqel", "torrents"], manager.Jobs.Select(job => job.Engine));
    }

    [Fact]
    public async Task A_finished_file_that_cant_continue_says_why_and_its_job_stays_completed()
    {
        var naqel = new FakeEngine("naqel", "fake");
        var torrents = new FakeEngine("torrents", "https") { Needs = StorageNeeds.RandomAccess };
        var manager = await StartAsync(Options(torrents, naqel));

        // Nothing uploads there but the engine itself
        var download = await manager.AddAsync(Link(1), new Uri("https://example.test/in/"), cancellationToken: Token);
        naqel.Job(download.Id).Complete("film.torrent");

        await EventuallyAsync(() => manager.Find(download.Id)!.Data.ContainsKey(JobData.FollowUpProblem), "the download says why it couldn't continue");
        Assert.StartsWith("film.torrent: torrents can't save to https://example.test/in/", manager.Find(download.Id)!.Data[JobData.FollowUpProblem], StringComparison.Ordinal);
        Assert.Equal(JobState.Completed, manager.Find(download.Id)!.State);
        Assert.Single(manager.Jobs);
    }

    [Fact]
    public async Task Jobs_beyond_the_limit_wait_in_the_queue_until_a_running_one_completes()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveJobs = 2;
        var manager = await StartAsync(options);

        var jobs = new List<JobInfo>();
        for (var i = 0; i < 3; i++)
        {
            jobs.Add(await manager.AddAsync(Link(i), Destination, cancellationToken: Token));
        }

        Assert.Equal(JobState.Queued, manager.Find(jobs[2].Id)!.State);
        Assert.Equal(2, engine.Jobs.Count);

        engine.Job(jobs[0].Id).Complete();
        await StateAsync(manager, jobs[0].Id, JobState.Completed);
        await StateAsync(manager, jobs[2].Id, JobState.Preparing);
        Assert.Equal(3, engine.Jobs.Count);
    }

    [Fact]
    public async Task Raising_the_limit_starts_queued_jobs_at_once()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveJobs = 1;
        var manager = await StartAsync(options);
        var first = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var second = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        await manager.SetMaxActiveJobsAsync(2, Token);

        Assert.Equal(JobState.Preparing, manager.Find(second.Id)!.State);
        Assert.Equal(2, manager.MaxActiveJobs);
        Assert.Equal(JobState.Preparing, manager.Find(first.Id)!.State);
    }

    [Fact]
    public async Task Pausing_a_job_frees_its_place_and_resuming_puts_it_back_in_the_queue()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveJobs = 1;
        var manager = await StartAsync(options);
        var first = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var second = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        await manager.PauseAsync(first.Id, Token);

        Assert.Equal(JobState.Paused, manager.Find(first.Id)!.State);
        Assert.Equal(1, engine.Job(first.Id).Pauses);
        Assert.Equal(JobState.Preparing, manager.Find(second.Id)!.State);

        await manager.ResumeAsync(first.Id, Token);
        Assert.Equal(JobState.Queued, manager.Find(first.Id)!.State);

        engine.Job(second.Id).Complete();
        await StateAsync(manager, first.Id, JobState.Transferring);
        Assert.Equal(1, engine.Job(first.Id).Resumes);
    }

    [Fact]
    public async Task A_job_resumed_before_its_pause_was_reported_runs_and_the_late_report_doesnt_pause_it()
    {
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        engine.Job(job.Id).Transfer(100);
        await StateAsync(manager, job.Id, JobState.Transferring);

        // The engine reports the pause only once resuming waits for the manager, so the report comes after it
        var gate = new TaskCompletionSource();
        engine.Job(job.Id).PauseGate = gate.Task;
        var pausing = manager.PauseAsync(job.Id, Token);
        var resuming = manager.ResumeAsync(job.Id, Token);
        gate.SetResult();
        await pausing;
        await resuming;

        engine.Job(job.Id).Transfer(500);
        await EventuallyAsync(() => manager.Find(job.Id)!.Progress.Transferred == 500, "the reports after resuming arrived");
        Assert.Equal(JobState.Transferring, manager.Find(job.Id)!.State);
    }

    [Fact]
    public async Task A_queued_job_can_be_paused_and_never_starts_until_resumed()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveJobs = 1;
        var manager = await StartAsync(options);
        var first = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var second = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        await manager.PauseAsync(second.Id, Token);
        engine.Job(first.Id).Complete();
        await StateAsync(manager, first.Id, JobState.Completed);

        Assert.Equal(JobState.Paused, manager.Find(second.Id)!.State);
        Assert.Single(engine.Jobs);
    }

    #endregion

    #region States from the engine

    [Fact]
    public async Task What_the_engine_reports_becomes_the_jobs_state_and_progress()
    {
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Job(job.Id).Transfer(400);

        await StateAsync(manager, job.Id, JobState.Transferring);
        await EventuallyAsync(() => manager.Find(job.Id)!.Progress.Transferred == 400, "the progress arrives");
        Assert.Equal(1_000, manager.Find(job.Id)!.Progress.Total);
    }

    [Fact]
    public async Task A_job_the_engine_fails_is_failed_with_the_engines_error_and_can_be_tried_again()
    {
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Job(job.Id).Fail(TransferErrorKind.Timeout);
        await StateAsync(manager, job.Id, JobState.Failed);
        Assert.Equal(TransferErrorKind.Timeout, manager.Find(job.Id)!.Error!.Kind);

        await manager.ResumeAsync(job.Id, Token);
        await StateAsync(manager, job.Id, JobState.Transferring);
        Assert.Null(manager.Find(job.Id)!.Error);
        Assert.Equal(1, engine.Job(job.Id).Resumes);
    }

    [Fact]
    public async Task An_engine_that_refuses_a_job_fails_it_and_the_queue_goes_on()
    {
        var engine = new FakeEngine { AddFailure = new TransferException("Not this one", TransferErrorKind.AccessDenied) };
        var options = Options(engine);
        options.MaxActiveJobs = 1;
        var manager = await StartAsync(options);

        var refused = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        Assert.Equal(JobState.Failed, manager.Find(refused.Id)!.State);
        Assert.Equal(TransferErrorKind.AccessDenied, manager.Find(refused.Id)!.Error!.Kind);

        engine.AddFailure = null;
        var next = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        Assert.Equal(JobState.Preparing, manager.Find(next.Id)!.State);
    }

    [Fact]
    public async Task A_seeding_job_completes_once_and_then_follows_the_engine_between_seeding_and_completed()
    {
        var engine = new FakeEngine();
        var observer = new RecordingObserver();
        var options = Options(engine);
        options.Observers.Add(observer);
        var manager = await StartAsync(options);
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Job(job.Id).Complete(seeding: true);
        await StateAsync(manager, job.Id, JobState.Seeding);
        Assert.NotNull(manager.Find(job.Id)!.Completed);

        engine.Job(job.Id).Report(engine.Job(job.Id).Snapshot with { State = JobState.Completed });
        await StateAsync(manager, job.Id, JobState.Completed);
        await EventuallyAsync(() => observer.Kinds(job.Id).Count == 5, "the observer has every change");
        Assert.Equal(
            [JobEventKind.Added, JobEventKind.Started, JobEventKind.StateChanged, JobEventKind.Completed, JobEventKind.StateChanged],
            observer.Kinds(job.Id));
        Assert.Equal([JobState.Finishing, JobState.Seeding, JobState.Completed], observer.Events.Skip(2).Select(e => e.Job.State));
    }

    #endregion

    #region Jobs from one host

    private static List<int> RunningOf(JobManager manager) =>
        [.. manager.Jobs.Select((job, index) => (job, index)).Where(entry => entry.job.State != JobState.Queued).Select(entry => entry.index)];

    [Fact]
    public async Task Only_so_many_jobs_run_at_once_from_one_host_while_those_from_others_pass_them()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveJobs = 3;
        options.MaxActiveJobsPerHost = 1;
        var manager = await StartAsync(options);

        // The same host however it's written, and jobs without one, which have nothing in common
        var jobs = new List<JobInfo>();
        foreach (var link in new[] { "fake://a.test/1", "fake://www.A.test/2", "fake://b.test/1", "fake:none", "fake:other", "fake://c.test/1", "fake://c.test/2" })
        {
            jobs.Add(await manager.AddAsync(new Uri(link), Destination, cancellationToken: Token));
        }
        Assert.Equal([0, 2, 3], RunningOf(manager));

        // The next one that may starts, not the next in line
        engine.Job(jobs[2].Id).Complete();
        await StateAsync(manager, jobs[4].Id, JobState.Preparing);
        Assert.Equal(JobState.Queued, manager.Find(jobs[1].Id)!.State);
        engine.Job(jobs[0].Id).Complete();
        await StateAsync(manager, jobs[1].Id, JobState.Preparing);

        // Of two that could start at once, only one may
        await manager.SetMaxActiveJobsAsync(10, Token);
        Assert.Equal((JobState.Preparing, JobState.Queued), (manager.Find(jobs[5].Id)!.State, manager.Find(jobs[6].Id)!.State));

        // Without the limit, only the number of all of them counts
        await manager.SetMaxActiveJobsPerHostAsync(0, Token);
        Assert.Equal(JobState.Preparing, manager.Find(jobs[6].Id)!.State);
        Assert.Equal(0, manager.MaxActiveJobsPerHost);
    }

    [Fact]
    public async Task An_engine_says_where_its_jobs_come_from_and_how_many_run_from_there()
    {
        // A service that fetches a file host's files, which lets two run at once; one it can't say anything of is the link's
        var engine = new FakeEngine
        {
            Hosts = reference => reference.Host == "broken.test" ? throw new InvalidOperationException("No idea")
                : reference.Host.StartsWith("hoster", StringComparison.Ordinal) ? new JobHost("service.test") { MaxActiveJobs = 2 } : null
        };
        var options = Options(engine);
        options.MaxActiveJobs = 10;
        options.MaxActiveJobsPerHost = 1;
        var manager = await StartAsync(options);

        foreach (var link in new[] { "fake://hoster1.test/1", "fake://hoster2.test/1", "fake://hoster1.test/2", "fake://broken.test/1", "fake://broken.test/2", "fake://else.test/1" })
        {
            await manager.AddAsync(new Uri(link), Destination, cancellationToken: Token);
        }

        Assert.Equal([0, 1, 3, 5], RunningOf(manager));
    }

    #endregion

    #region Waiting for a location's storage

    private static readonly Uri OnShare = new("location://nas/");

    // Whether the share the location "nas" is on is there, as the app would say
    private sealed class Share
    {
        public volatile bool Missing = true;

        public JobManagerOptions Options(ITransferEngine engine, TimeProvider time)
        {
            var options = JobManagerTests.Options(engine);
            options.TimeProvider = time;
            options.Locations.Add("nas", new FileStorage(Path.GetTempPath()));
            // A new error each time, as from the app
            options.Locations.Missing = (_, _, _) => Task.FromResult(Missing
                ? new JobError(TransferErrorKind.Network, "The share isn't mounted", IsTransient: true) { Arguments = new Dictionary<string, string> { ["name"] = "NAS" } }
                : null);
            return options;
        }
    }

    private static bool Waits(JobManager manager, string jobId) =>
        manager.Find(jobId) is { State: JobState.Queued, WaitsUntil: null, Error.Message: "The share isn't mounted" };

    [Fact]
    public async Task A_job_whose_share_is_missing_waits_without_a_place_and_goes_on_by_itself_once_its_back()
    {
        var engine = new FakeEngine();
        var time = new ManualTime();
        var share = new Share();
        var observer = new RecordingObserver();
        var options = share.Options(engine, time);
        options.MaxActiveJobs = 1;
        options.Observers.Add(observer);
        var manager = await StartAsync(options);

        var held = await manager.AddAsync(Link(1), OnShare, cancellationToken: Token);
        var other = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        await StateAsync(manager, other.Id, JobState.Preparing);
        Assert.True(Waits(manager, held.Id));
        engine.Job(other.Id).Complete();
        await StateAsync(manager, other.Id, JobState.Completed);

        // Looked at again and again, without a word as long as nothing changed
        var told = observer.Kinds(held.Id).Count;
        time.Advance(TimeSpan.FromMinutes(1));
        await manager.CheckQueueAsync(Token);
        Assert.True(Waits(manager, held.Id));
        Assert.Equal(told, observer.Kinds(held.Id).Count);
        Assert.DoesNotContain(engine.Jobs, job => job.Request.JobId == held.Id);

        share.Missing = false;
        time.Advance(TimeSpan.FromSeconds(31));

        await StateAsync(manager, held.Id, JobState.Preparing);
        Assert.Null(manager.Find(held.Id)!.Error);
    }

    [Fact]
    public async Task A_job_that_fails_as_its_share_went_away_waits_for_it_and_any_other_fails()
    {
        var engine = new FakeEngine();
        var time = new ManualTime();
        var share = new Share { Missing = false };
        var manager = await StartAsync(share.Options(engine, time));
        var job = await manager.AddAsync(Link(1), OnShare, cancellationToken: Token);
        var other = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Preparing);

        share.Missing = true;
        engine.Job(job.Id).Fail();
        engine.Job(other.Id).Fail();

        await StateAsync(manager, other.Id, JobState.Failed);
        await EventuallyAsync(() => Waits(manager, job.Id), "the job waits for its share");
        share.Missing = false;
        time.Advance(TimeSpan.FromSeconds(31));
        await StateAsync(manager, job.Id, JobState.Transferring);
    }

    [Fact]
    public async Task A_job_that_waits_for_its_share_can_be_paused_and_keeps_its_files_there()
    {
        var engine = new FakeEngine();
        var share = new Share { Missing = false };
        var manager = await StartAsync(share.Options(engine, new ManualTime()));
        var job = await manager.AddAsync(Link(1), OnShare, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Preparing);
        share.Missing = true;
        engine.Job(job.Id).Fail();
        await EventuallyAsync(() => Waits(manager, job.Id), "the job waits for its share");

        await manager.PauseAsync(job.Id, Token);

        Assert.Equal((JobState.Paused, null), (manager.Find(job.Id)!.State, manager.Find(job.Id)!.Error));
        var error = await Assert.ThrowsAsync<TransferException>(() => manager.RemoveAsync(job.Id, deleteData: true, Token));
        Assert.Equal("The share isn't mounted", error.Message);
        Assert.NotNull(manager.Find(job.Id));
        // From the list alone, it can go
        await manager.RemoveAsync(job.Id, deleteData: false, Token);
        Assert.Null(manager.Find(job.Id));
    }

    #endregion

    #region Waiting to be tried again

    private static readonly TimeSpan TenMinutes = TimeSpan.FromMinutes(10);

    [Fact]
    public async Task A_job_asked_to_come_back_later_waits_without_a_place_and_is_tried_again_then()
    {
        var engine = new FakeEngine();
        var time = new ManualTime();
        var observer = new RecordingObserver();
        var options = Options(engine);
        options.MaxActiveJobs = 1;
        options.TimeProvider = time;
        options.Observers.Add(observer);
        var manager = await StartAsync(options);
        var limited = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var next = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        engine.Job(limited.Id).Fail(TransferErrorKind.QuotaExceeded, TenMinutes);

        // Its place goes to the next one, while it waits, saying why and until when
        await StateAsync(manager, next.Id, JobState.Preparing);
        var waiting = manager.Find(limited.Id)!;
        Assert.Equal((JobState.Queued, time.GetUtcNow() + TenMinutes, TransferErrorKind.QuotaExceeded), (waiting.State, waiting.WaitsUntil!.Value, waiting.Error!.Kind));
        engine.Job(next.Id).Complete();
        await StateAsync(manager, next.Id, JobState.Completed);
        time.Advance(TenMinutes - TimeSpan.FromSeconds(1));
        var third = await manager.AddAsync(Link(3), Destination, cancellationToken: Token);
        Assert.Equal((JobState.Queued, JobState.Preparing), (manager.Find(limited.Id)!.State, manager.Find(third.Id)!.State));
        engine.Job(third.Id).Complete();
        await StateAsync(manager, third.Id, JobState.Completed);

        // Nothing else happens then but the time coming
        time.Advance(TimeSpan.FromSeconds(2));

        await StateAsync(manager, limited.Id, JobState.Transferring);
        Assert.Equal((null, null), (manager.Find(limited.Id)!.WaitsUntil, manager.Find(limited.Id)!.Error));
        Assert.Equal(1, engine.Job(limited.Id).Resumes);
        Assert.DoesNotContain(JobEventKind.Failed, observer.Kinds(limited.Id));
    }

    [Fact]
    public async Task A_waiting_job_is_tried_at_once_when_resumed_and_waits_for_the_user_when_paused()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.TimeProvider = new ManualTime();
        var manager = await StartAsync(options);
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Job(job.Id).Fail(retryDelay: TenMinutes);
        await EventuallyAsync(() => manager.Find(job.Id)!.WaitsUntil != null, "the job waits");
        await manager.ResumeAsync(job.Id, Token);
        await StateAsync(manager, job.Id, JobState.Transferring);
        Assert.Equal((null, null), (manager.Find(job.Id)!.WaitsUntil, manager.Find(job.Id)!.Error));

        engine.Job(job.Id).Fail(retryDelay: TenMinutes);
        await EventuallyAsync(() => manager.Find(job.Id)!.WaitsUntil != null, "the job waits again");
        await manager.PauseAsync(job.Id, Token);
        var paused = manager.Find(job.Id)!;
        Assert.Equal((JobState.Paused, null, null), (paused.State, paused.WaitsUntil, paused.Error));
    }

    [Fact]
    public async Task A_job_fails_when_asked_for_a_moment_or_for_too_long_and_after_a_week_of_only_waiting()
    {
        var engine = new FakeEngine();
        var time = new ManualTime();
        var options = Options(engine);
        options.TimeProvider = time;
        var manager = await StartAsync(options);

        foreach (var (delay, n) in new[] { (JobManager.ShortestWait - TimeSpan.FromSeconds(1), 1), (JobManager.LongestWait + TimeSpan.FromSeconds(1), 2), (TimeSpan.MaxValue, 3) })
        {
            var failing = await manager.AddAsync(Link(n), Destination, cancellationToken: Token);
            engine.Job(failing.Id).Fail(retryDelay: delay);
            await StateAsync(manager, failing.Id, JobState.Failed);
            Assert.Null(manager.Find(failing.Id)!.WaitsUntil);
        }

        // Three days three times are more than a week, unless something moved between
        var job = await manager.AddAsync(Link(4), Destination, cancellationToken: Token);
        var days = TimeSpan.FromDays(3);
        async Task WaitAsync()
        {
            engine.Job(job.Id).Fail(retryDelay: days);
            await EventuallyAsync(() => manager.Find(job.Id)!.WaitsUntil != null, "the job waits");
            // Once the queue has set the time it's looked at again, by the clock before it moves
            await manager.CheckQueueAsync(Token);
            time.Advance(days + TimeSpan.FromSeconds(1));
            await StateAsync(manager, job.Id, JobState.Transferring);
        }
        await WaitAsync();
        await WaitAsync();
        engine.Job(job.Id).Transfer(100);
        await EventuallyAsync(() => manager.Find(job.Id)!.Progress.Transferred == 100, "some bytes arrived");
        await WaitAsync();
        await WaitAsync();
        engine.Job(job.Id).Fail(retryDelay: days);
        await StateAsync(manager, job.Id, JobState.Failed);
    }

    [Fact]
    public async Task A_step_that_fails_fails_its_job_even_asked_to_come_back_later_and_a_restart_tries_waiting_jobs()
    {
        var engine = new FakeEngine();
        var store = new MemoryJobStore();
        var step = new RecordingStep("share") { Failure = new TransferException("The share is busy", TransferErrorKind.RateLimited, retryDelay: TenMinutes) };
        var options = Options(engine);
        options.Store = store;
        options.CompletionSteps.Add(step);
        var manager = await StartAsync(options);
        var complete = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var waiting = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        engine.Job(complete.Id).Complete();
        await StateAsync(manager, complete.Id, JobState.Failed);
        engine.Job(waiting.Id).Fail(retryDelay: TenMinutes);
        await EventuallyAsync(() => manager.Find(waiting.Id)!.WaitsUntil != null, "the job waits");
        await manager.DisposeAsync();

        var again = Options(engine);
        again.Store = store;
        manager = await StartAsync(again);
        await StateAsync(manager, waiting.Id, JobState.Transferring);
        Assert.Equal((null, null), (manager.Find(waiting.Id)!.WaitsUntil, manager.Find(waiting.Id)!.Error));
    }

    #endregion

    #region Completion steps

    [Fact]
    public async Task Completion_steps_run_in_order_before_the_job_completes_and_keep_their_data()
    {
        var engine = new FakeEngine();
        var log = new List<string>();
        var first = new RecordingStep("first", log) { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var second = new RecordingStep("second", log);
        var options = Options(engine);
        options.CompletionSteps.Add(first);
        options.CompletionSteps.Add(second);
        var manager = await StartAsync(options);
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Job(job.Id).Complete();
        await first.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.Equal(JobState.Finishing, manager.Find(job.Id)!.State);
        Assert.Null(manager.Find(job.Id)!.Completed);

        first.Gate.SetResult();
        await StateAsync(manager, job.Id, JobState.Completed);

        Assert.Equal(["first", "second"], log);
        var done = manager.Find(job.Id)!;
        Assert.Equal("ran", done.Data["test.first"]);
        Assert.Equal("ran", done.Data["test.second"]);
        // The steps see where the files ended up
        Assert.Equal("/downloads/file.bin", Assert.Single(first.Saw!.Progress.Files).Location);
    }

    [Fact]
    public async Task A_job_whose_steps_run_doesnt_hold_a_place_in_the_queue()
    {
        var engine = new FakeEngine();
        var step = new RecordingStep("slow") { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var options = Options(engine);
        options.MaxActiveJobs = 1;
        options.CompletionSteps.Add(step);
        var manager = await StartAsync(options);
        var first = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var second = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);

        engine.Job(first.Id).Complete();
        await step.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);

        await StateAsync(manager, second.Id, JobState.Preparing);
        step.Gate.SetResult();
        await StateAsync(manager, first.Id, JobState.Completed);
    }

    [Fact]
    public async Task A_failing_step_fails_the_job_and_resuming_goes_on_from_that_step()
    {
        var engine = new FakeEngine();
        var first = new RecordingStep("first");
        var second = new RecordingStep("second") { Failure = new TransferException("The share is full", TransferErrorKind.InsufficientStorage) };
        var options = Options(engine);
        options.CompletionSteps.Add(first);
        options.CompletionSteps.Add(second);
        var manager = await StartAsync(options);
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Job(job.Id).Complete();
        await StateAsync(manager, job.Id, JobState.Failed);
        Assert.Equal(TransferErrorKind.InsufficientStorage, manager.Find(job.Id)!.Error!.Kind);
        // What the failed step set is kept too
        Assert.Equal("ran", manager.Find(job.Id)!.Data["test.second"]);

        second.Failure = null;
        await manager.ResumeAsync(job.Id, Token);
        await StateAsync(manager, job.Id, JobState.Completed);

        Assert.Equal(1, first.Runs);
        Assert.Equal(2, second.Runs);
        // The engine's part was done; only the steps ran again
        Assert.Equal(0, engine.Job(job.Id).Resumes);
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
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        engine.Job(job.Id).Transfer(500);
        await StateAsync(manager, job.Id, JobState.Transferring);
        engine.Job(job.Id).Complete();
        await StateAsync(manager, job.Id, JobState.Completed);
        await manager.RemoveAsync(job.Id, cancellationToken: Token);

        await EventuallyAsync(() => observer.Kinds(job.Id).Contains(JobEventKind.Removed), "the observer heard about the removal");
        Assert.Equal(
            [JobEventKind.Added, JobEventKind.Started, JobEventKind.StateChanged, JobEventKind.StateChanged, JobEventKind.Completed, JobEventKind.Removed],
            observer.Kinds(job.Id));
        var states = observer.Events.Where(e => e.Kind == JobEventKind.StateChanged).Select(e => (e.PreviousState, e.Job.State));
        Assert.Equal([(JobState.Preparing, JobState.Transferring), (JobState.Transferring, JobState.Finishing)], states);
    }

    [Fact]
    public async Task A_failing_or_slow_observer_never_holds_up_a_job()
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

        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        engine.Job(job.Id).Complete();

        await StateAsync(manager, job.Id, JobState.Completed);
        Assert.Empty(slow.Events);
        await EventuallyAsync(() => Volatile.Read(ref failures) >= 4, "the failing observer had every event");

        gate.SetResult();
        await EventuallyAsync(() => slow.Kinds(job.Id).Contains(JobEventKind.Completed), "the slow observer caught up");
    }

    #endregion

    #region Removing, limits and data

    [Fact]
    public async Task Removing_a_job_stops_it_in_its_engine_and_forgets_it()
    {
        var engine = new FakeEngine();
        var store = new MemoryJobStore();
        var options = Options(engine);
        options.Store = store;
        var manager = await StartAsync(options);
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        await store.SetEngineStateAsync(job.Id, "checkpoint", "...", Token);

        await manager.RemoveAsync(job.Id, deleteData: true, Token);

        Assert.True(engine.Job(job.Id).RemovedWithData);
        Assert.Null(manager.Find(job.Id));
        Assert.Empty(await store.LoadAsync(Token));
        Assert.Null(await store.GetEngineStateAsync(job.Id, "checkpoint", Token));
    }

    [Fact]
    public async Task A_completed_job_removed_with_its_data_after_a_restart_is_taken_back_by_its_engine_to_delete_it()
    {
        var engine = new FakeEngine();
        var store = new MemoryJobStore();
        var options = Options(engine);
        options.Store = store;
        var manager = await StartAsync(options);
        var kept = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var deleted = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        engine.Job(kept.Id).Complete();
        engine.Job(deleted.Id).Complete();
        await StateAsync(manager, kept.Id, JobState.Completed);
        await StateAsync(manager, deleted.Id, JobState.Completed);
        await manager.DisposeAsync();

        var restarted = new JobManager(new JobManagerOptions { Store = store, Engines = { engine } });
        _managers.Add(restarted);
        await restarted.StartAsync(Token);
        Assert.Equal(0, engine.Job(kept.Id).Attached);

        await restarted.RemoveAsync(kept.Id, cancellationToken: Token);
        await restarted.RemoveAsync(deleted.Id, deleteData: true, Token);

        Assert.Equal((0, (bool?)null), (engine.Job(kept.Id).Attached, engine.Job(kept.Id).RemovedWithData));
        Assert.Equal((1, (bool?)true), (engine.Job(deleted.Id).Attached, engine.Job(deleted.Id).RemovedWithData));
    }

    [Fact]
    public async Task Removing_with_data_is_refused_when_the_engine_cant_delete_it()
    {
        var engine = new FakeEngine { Capabilities = new EngineCapabilities { Pause = true } };
        var manager = await StartAsync(Options(engine));
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        await Assert.ThrowsAsync<NotSupportedException>(() => manager.RemoveAsync(job.Id, deleteData: true, Token));

        Assert.NotNull(manager.Find(job.Id));
        Assert.Null(engine.Job(job.Id).RemovedWithData);
    }

    [Fact]
    public async Task Limits_reach_the_running_job_and_the_engines()
    {
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var job = await manager.AddAsync(Link(1), Destination, limits: new JobLimits { MaxConnections = 2 }, cancellationToken: Token);
        Assert.Equal(2, engine.Job(job.Id).Request.Limits.MaxConnections);

        await manager.SetJobLimitsAsync(job.Id, new JobLimits { MaxBytesPerSecond = 1_000 }, Token);
        await manager.SetEngineLimitsAsync(new EngineLimits { MaxBytesPerSecond = 5_000 }, Token);

        Assert.Equal(1_000, engine.Job(job.Id).Limits!.MaxBytesPerSecond);
        Assert.Equal(1_000, manager.Find(job.Id)!.Limits.MaxBytesPerSecond);
        Assert.Equal(5_000, engine.Limits!.MaxBytesPerSecond);
    }

    [Fact]
    public async Task Labels_and_data_are_kept_with_the_job_and_reported()
    {
        var engine = new FakeEngine();
        var store = new MemoryJobStore();
        var observer = new RecordingObserver();
        var options = Options(engine);
        options.Store = store;
        options.Observers.Add(observer);
        var manager = await StartAsync(options);
        var job = await manager.AddAsync(Link(1), Destination, labels: ["work"], cancellationToken: Token);

        await manager.SetDataAsync(job.Id, "myplugin.note", "hello", Token);
        await manager.SetLabelsAsync(job.Id, ["work", "urgent"], Token);

        var stored = Assert.Single(await store.LoadAsync(Token)).Job;
        Assert.Equal("hello", stored.Data["myplugin.note"]);
        Assert.Equal(["urgent", "work"], stored.Labels.Order());
        await EventuallyAsync(() => observer.Kinds(job.Id).Count(kind => kind == JobEventKind.DataChanged) == 2, "both changes were reported");

        await manager.SetDataAsync(job.Id, "myplugin.note", null, Token);
        Assert.False(manager.Find(job.Id)!.Data.ContainsKey("myplugin.note"));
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
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);

        store.FailNextSave = true;
        engine.Job(job.Id).Transfer(100);
        await EventuallyAsync(() => faults.Count == 1, "the failed save was reported");
        engine.Job(job.Id).Complete();

        await StateAsync(manager, job.Id, JobState.Completed);
    }

    [Fact]
    public async Task A_job_that_couldnt_be_saved_as_it_finished_is_reported_at_once_and_finishes_after_a_restart()
    {
        var engine = new FakeEngine();
        var store = new FlakyStore();
        var step = new RecordingStep("check") { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var options = Options(engine);
        options.Store = store;
        options.CompletionSteps.Add(step);
        var manager = await StartAsync(options);
        var fault = new TaskCompletionSource<Exception>();
        manager.Faulted += fault.SetResult;
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Preparing);
        engine.Job(job.Id).Complete();
        await step.Started.Task.WaitAsync(Token);

        store.FailNextSave = true;
        step.Gate.SetResult();

        Assert.IsType<IOException>(await fault.Task.WaitAsync(TimeSpan.FromSeconds(10), Token));
        await manager.DisposeAsync();
        manager = await StartAsync(options);
        await StateAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(2, step.Runs);
    }

    #region Adding many at once

    [Fact]
    public async Task Jobs_added_together_wait_in_their_order_and_start_as_the_queue_lets_them()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveJobs = 2;
        var manager = await StartAsync(options);

        var added = await manager.AddManyAsync([.. Enumerable.Range(1, 5).Select(n => manager.Prepare(Link(n), Destination, labels: ["many"]))], Token);

        Assert.Equal(Enumerable.Range(1, 5).Select(Link), added.Select(job => job.Reference));
        Assert.All(added, job => Assert.Equal(JobState.Queued, job.State));
        Assert.Equal(added.Select(job => job.Id), manager.Jobs.Select(job => job.Id));
        await EventuallyAsync(() => engine.Jobs.Count == 2, "the first two started");
        Assert.Equal([Link(1), Link(2)], engine.Jobs.Select(job => job.Request.Reference));
    }

    [Fact]
    public async Task Adding_many_doesnt_wait_for_an_engine_that_takes_its_time_to_start_them()
    {
        var gate = new TaskCompletionSource();
        var engine = new FakeEngine { AddGate = gate.Task };
        var manager = await StartAsync(Options(engine));

        var added = await manager.AddManyAsync([manager.Prepare(Link(1), Destination), manager.Prepare(Link(2), Destination)], Token).WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.Empty(engine.Jobs);
        gate.SetResult();
        await StateAsync(manager, added[1].Id, JobState.Preparing);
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
        Assert.Equal([Link(1), Link(4)], manager.Jobs.Select(job => job.Reference));
    }

    [Fact]
    public async Task Jobs_that_cant_be_kept_arent_added()
    {
        var store = new FlakyStore();
        var options = Options(new FakeEngine());
        options.Store = store;
        var manager = await StartAsync(options);

        store.FailNextSave = true;
        await Assert.ThrowsAsync<IOException>(() => manager.AddManyAsync([manager.Prepare(Link(1), Destination), manager.Prepare(Link(2), Destination)], Token));
        store.FailNextSave = true;
        await Assert.ThrowsAsync<IOException>(() => manager.AddAsync(Link(3), Destination, cancellationToken: Token));

        Assert.Empty(manager.Jobs);
    }

    #endregion

    #region Several at once

    [Fact]
    public async Task Pausing_several_starts_none_of_them_in_the_place_of_those_that_ran()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveJobs = 2;
        var manager = await StartAsync(options);
        var added = await manager.AddManyAsync([.. Enumerable.Range(1, 6).Select(n => manager.Prepare(Link(n), Destination))], Token);
        await EventuallyAsync(() => engine.Jobs.Count == 2, "the first two started");

        // All but the last, the running ones named first
        var failed = await manager.PauseManyAsync([.. added.Take(5).Select(job => job.Id)], Token);

        Assert.Empty(failed);
        Assert.All(added.Take(5), job => Assert.Equal(JobState.Paused, manager.Find(job.Id)!.State));
        await EventuallyAsync(() => engine.Jobs.Count == 3, "the one left started");
        Assert.Equal([Link(1), Link(2), Link(6)], engine.Jobs.Select(job => job.Request.Reference));
    }

    [Fact]
    public async Task Several_paused_jobs_continue_in_their_order()
    {
        var engine = new FakeEngine();
        var options = Options(engine);
        options.MaxActiveJobs = 1;
        var manager = await StartAsync(options);
        var added = await manager.AddManyAsync([.. Enumerable.Range(1, 3).Select(n => manager.Prepare(Link(n), Destination))], Token);
        await EventuallyAsync(() => engine.Jobs.Count == 1, "the first started");
        Assert.Empty(await manager.PauseManyAsync([.. added.Select(job => job.Id)], Token));

        Assert.Empty(await manager.ResumeManyAsync([.. added.Skip(1).Select(job => job.Id)], Token));

        await EventuallyAsync(() => engine.Jobs.Count == 2, "the second started");
        Assert.Equal(Link(2), engine.Jobs[1].Request.Reference);
        Assert.Equal([JobState.Paused, JobState.Queued], new[] { added[0], added[2] }.Select(job => manager.Find(job.Id)!.State));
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
        Assert.Equal(kept.Id, Assert.Single(manager.Jobs).Id);
        Assert.All(new[] { first, last }, job => Assert.True(engine.Job(job.Id).RemovedWithData));
    }

    [Fact]
    public async Task What_changes_of_several_is_kept_in_few_steps_and_then_said()
    {
        var store = new FlakyStore();
        var options = Options(new FakeEngine());
        options.Store = store;
        options.MaxActiveJobs = 1;
        var manager = await StartAsync(options);
        var ids = (await manager.AddManyAsync([.. Enumerable.Range(1, 300).Select(n => manager.Prepare(Link(n), Destination))], Token)).Select(job => job.Id).ToList();
        await StateAsync(manager, ids[0], JobState.Preparing);
        var before = store.Writes;

        Assert.Empty(await manager.PauseManyAsync(ids, Token));
        // One for each job would wait for the disk 300 times
        Assert.InRange(store.Writes - before, 1, 100);
        Assert.All(await store.LoadAsync(Token), kept => Assert.Equal(JobState.Paused, kept.Job.State));

        before = store.Writes;
        Assert.Empty(await manager.RemoveManyAsync(ids, cancellationToken: Token));
        Assert.InRange(store.Writes - before, 1, 100);
        Assert.Empty(await store.LoadAsync(Token));
        Assert.Empty(manager.Jobs);
    }

    [Fact]
    public async Task Pausing_several_cancelled_while_the_manager_is_busy_pauses_none()
    {
        var gate = new TaskCompletionSource();
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        engine.AddGate = gate.Task;
        var busy = manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var pausing = manager.PauseManyAsync([job.Id], cancel.Token);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pausing);

        gate.SetResult();
        await busy;
        Assert.NotEqual(JobState.Paused, manager.Find(job.Id)!.State);
    }

    #endregion

    /// <summary>
    /// A store that fails one save when asked to, like a disk that's briefly full.
    /// </summary>
    private sealed class FlakyStore : IJobStore
    {
        private readonly MemoryJobStore _inner = new();

        public bool FailNextSave { get; set; }

        /// <summary>The job whose engine's state can't be kept, if any.</summary>
        public string? FailStateOf { get; set; }

        /// <summary>How often jobs were kept or forgotten, one or several at a time.</summary>
        public int Writes { get; private set; }

        public Task<IReadOnlyList<StoredJob>> LoadAsync(CancellationToken cancellationToken) => _inner.LoadAsync(cancellationToken);

        public Task AddAsync(IReadOnlyCollection<StoredJob> jobs, CancellationToken cancellationToken)
        {
            FailIfAsked();
            return _inner.AddAsync(jobs, cancellationToken);
        }

        public Task SaveAsync(IReadOnlyCollection<StoredJob> jobs, CancellationToken cancellationToken)
        {
            FailIfAsked();
            Writes++;
            return _inner.SaveAsync(jobs, cancellationToken);
        }

        private void FailIfAsked()
        {
            if (FailNextSave)
            {
                FailNextSave = false;
                throw new IOException("The disk is full");
            }
        }

        public Task DeleteAsync(IReadOnlyCollection<string> jobIds, CancellationToken cancellationToken)
        {
            Writes++;
            return _inner.DeleteAsync(jobIds, cancellationToken);
        }

        public Task ClearEngineStateAsync(string jobId, CancellationToken cancellationToken) => _inner.ClearEngineStateAsync(jobId, cancellationToken);

        public Task<string?> GetEngineStateAsync(string jobId, string key, CancellationToken cancellationToken) => _inner.GetEngineStateAsync(jobId, key, cancellationToken);

        public Task SetEngineStateAsync(string jobId, string key, string? value, CancellationToken cancellationToken) =>
            jobId == FailStateOf ? throw new IOException("The disk is full") : _inner.SetEngineStateAsync(jobId, key, value, cancellationToken);
    }

    #region Restarts

    [Fact]
    public async Task After_a_restart_running_jobs_are_reattached_and_continue_while_paused_and_completed_ones_stay()
    {
        var engine = new FakeEngine();
        var store = new MemoryJobStore();
        var options = Options(engine);
        options.Store = store;
        var manager = await StartAsync(options);
        var running = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var paused = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        var completed = await manager.AddAsync(Link(3), Destination, cancellationToken: Token);
        engine.Job(running.Id).Transfer(300);
        await manager.PauseAsync(paused.Id, Token);
        engine.Job(completed.Id).Complete();
        await StateAsync(manager, completed.Id, JobState.Completed);
        await StateAsync(manager, running.Id, JobState.Transferring);
        await manager.DisposeAsync();

        var again = Options(engine);
        again.Store = store;
        var restarted = await StartAsync(again);

        await StateAsync(restarted, running.Id, JobState.Transferring);
        Assert.Equal(1, engine.Job(running.Id).Attached);
        Assert.Equal(1, engine.Job(running.Id).Resumes);
        Assert.Equal(JobState.Paused, restarted.Find(paused.Id)!.State);
        Assert.Equal(JobState.Completed, restarted.Find(completed.Id)!.State);
        Assert.Equal(0, engine.Job(completed.Id).Attached);
        Assert.Equal([running.Id, paused.Id, completed.Id], restarted.Jobs.Select(job => job.Id));
    }

    [Fact]
    public async Task A_job_its_engine_forgot_starts_over_and_one_without_its_engine_fails()
    {
        var engine = new FakeEngine();
        var gone = new FakeEngine("gone", "gone");
        var store = new MemoryJobStore();
        var options = Options(engine, gone);
        options.Store = store;
        var manager = await StartAsync(options);
        var forgotten = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        var orphan = await manager.AddAsync(new Uri("gone://host/a"), Destination, cancellationToken: Token);
        await manager.DisposeAsync();

        engine.ForgetJobs = true;
        var again = Options(engine);
        again.Store = store;
        var restarted = await StartAsync(again);

        await StateAsync(restarted, forgotten.Id, JobState.Preparing);
        Assert.Equal(2, engine.Jobs.Count(job => job.Request.JobId == forgotten.Id));
        var failed = restarted.Find(orphan.Id)!;
        Assert.Equal(JobState.Failed, failed.State);
        Assert.Equal(TransferErrorKind.Unsupported, failed.Error!.Kind);
    }

    [Fact]
    public async Task Completion_steps_interrupted_by_a_restart_go_on_without_repeating_finished_ones()
    {
        var engine = new FakeEngine();
        var store = new MemoryJobStore();
        var first = new RecordingStep("first");
        var second = new RecordingStep("second") { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var options = Options(engine);
        options.Store = store;
        options.CompletionSteps.Add(first);
        options.CompletionSteps.Add(second);
        var manager = await StartAsync(options);
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        engine.Job(job.Id).Complete();
        await second.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        await manager.DisposeAsync();

        var firstAgain = new RecordingStep("first");
        var secondAgain = new RecordingStep("second");
        var again = Options(engine);
        again.Store = store;
        again.CompletionSteps.Add(firstAgain);
        again.CompletionSteps.Add(secondAgain);
        var restarted = await StartAsync(again);

        await StateAsync(restarted, job.Id, JobState.Completed);
        Assert.Equal(0, firstAgain.Runs);
        Assert.Equal(1, secondAgain.Runs);
    }

    #endregion

    #region Engines, observers and steps while the manager runs

    [Fact]
    public async Task An_engine_with_a_running_job_cant_be_removed_and_a_removed_one_takes_its_jobs_back_when_added_again()
    {
        var engine = new FakeEngine("plugin", "fake");
        var manager = await StartAsync(Options(new FakeEngine("own", "own")));
        await manager.AddEngineAsync(engine, Token);
        var job = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Preparing);

        var refused = await Assert.ThrowsAsync<PluginInUseException>(() => manager.RemoveEngineAsync("plugin", Token));
        await manager.PauseAsync(job.Id, Token);
        await manager.RemoveEngineAsync("plugin", Token);
        var stuck = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.ResumeAsync(job.Id, Token));
        var unhandled = await Assert.ThrowsAsync<TransferException>(() => manager.AddAsync(Link(2), Destination, cancellationToken: Token));
        await manager.AddEngineAsync(engine, Token);
        await manager.ResumeAsync(job.Id, Token);

        Assert.Equal([job.Id], refused.Jobs.Select(running => running.Id));
        Assert.Contains("plugin", stuck.Message, StringComparison.Ordinal);
        Assert.Equal(TransferErrorKind.Unsupported, unhandled.Kind);
        Assert.Equal(["plugin", "own"], manager.Engines.Select(known => known.Name));
        await StateAsync(manager, job.Id, JobState.Transferring);
        Assert.Equal((1, 1), (engine.Job(job.Id).Attached, engine.Job(job.Id).Resumes));
    }

    [Fact]
    public async Task An_observer_and_a_step_added_while_the_manager_runs_take_part_until_theyre_removed()
    {
        var engine = new FakeEngine();
        var manager = await StartAsync(Options(engine));
        var observer = new RecordingObserver();
        var step = new RecordingStep("added");

        await manager.AddObserverAsync(observer, Token);
        manager.AddCompletionStep(step);
        var first = await manager.AddAsync(Link(1), Destination, cancellationToken: Token);
        engine.Job(first.Id).Complete();
        await StateAsync(manager, first.Id, JobState.Completed);
        await EventuallyAsync(() => observer.Events.Any(seen => seen.Kind == JobEventKind.Completed), "the observer heard the job complete");
        await manager.RemoveObserverAsync(observer, Token);
        manager.RemoveCompletionStep(step);
        var heard = observer.Events.Count;
        var second = await manager.AddAsync(Link(2), Destination, cancellationToken: Token);
        engine.Job(second.Id).Complete();
        await StateAsync(manager, second.Id, JobState.Completed);

        Assert.Equal(1, step.Runs);
        Assert.Equal(heard, observer.Events.Count);
    }

    #endregion
}
