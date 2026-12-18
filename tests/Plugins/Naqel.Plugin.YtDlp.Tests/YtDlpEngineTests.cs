using Naqel.Files;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// The yt-dlp engine under a real manager, with a fake yt-dlp and fake releases: which links it takes, what it runs
/// yt-dlp with, the quality it downloads in or asks about, and where the file goes, in a folder location or any other.
/// </summary>
public sealed class YtDlpEngineTests : IAsyncLifetime
{
    private static readonly Uri Clip = new("https://www.youtube.com/watch?v=abc123");
    private static readonly Uri Downloads = new("location://downloads/");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelYtDlpEngineTests", Guid.NewGuid().ToString("N"));
    private readonly FakeYtDlp _ytDlp = new();
    private readonly MemoryJobStore _store = new();
    private readonly Dictionary<string, string> _settings = new(StringComparer.Ordinal) { [YtDlpPlugin.AutoUpdateSetting] = "false" };
    private readonly List<YtDlpEngine> _engines = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string DownloadsFolder => Path.Combine(_temp, "downloads");

    private string CloudFolder => Path.Combine(_temp, "cloud");

    private string Work => Path.Combine(_temp, "plugin", "work");

    public ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(DownloadsFolder);
        Directory.CreateDirectory(CloudFolder);
        return default;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var engine in _engines)
        {
            await engine.DisposeAsync();
        }
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc", true)]
    [InlineData("https://youtube.com/shorts/abc", true)]
    [InlineData("https://m.youtube.com/watch?v=abc", true)]
    [InlineData("http://youtu.be/abc", true)]
    [InlineData("https://artist.bandcamp.com/track/song", true)]
    [InlineData("https://notyoutube.com/watch?v=abc", false)]
    [InlineData("https://example.test/film.mp4", false)]
    [InlineData("ftp://youtube.com/abc", false)]
    [InlineData("location://downloads/youtube.com", false)]
    public void It_takes_links_to_the_domains_in_its_list_and_their_subdomains(string link, bool takes)
    {
        Assert.Equal(takes, Engine().CanHandle(new Uri(link)));
    }

    [Fact]
    public void The_list_is_the_users_once_changed()
    {
        _settings[YtDlpPlugin.SitesSetting] = "example.test\nwww.videos.test";
        var engine = Engine();

        Assert.True(engine.CanHandle(new Uri("https://example.test/film")));
        Assert.True(engine.CanHandle(new Uri("https://cdn.videos.test/film")));
        Assert.False(engine.CanHandle(Clip));
    }

    [Fact]
    public async Task A_video_downloads_into_a_folder_location_with_its_title_as_its_name()
    {
        await using var manager = await ManagerAsync();

        var job = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);
        Assert.Equal(YtDlpEngine.EngineName, job.Engine);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        var saved = Path.Combine(DownloadsFolder, "A clip [abc123].mp4");
        Assert.Equal(_ytDlp.Content, await File.ReadAllBytesAsync(saved, Token));
        var file = Assert.Single(done.Progress.Files);
        Assert.Equal(("", "A clip [abc123].mp4", (long?)_ytDlp.Content.Length, true, saved), (file.Path, file.Name, file.Length, file.Done, file.Location));
        Assert.True(done.Progress.ContentComplete);
        Assert.Equal((long?)_ytDlp.Content.Length, done.Progress.Total);
        // Nothing is left in its folder
        Assert.False(Directory.Exists(Path.Combine(Work, job.Id)));

        // yt-dlp ran with the programs it needs, without the user's configuration, for this video only, the link last
        var arguments = Assert.Single(_ytDlp.Downloads);
        var engine = _engines.Single();
        Assert.Equal("bv*+ba/b", FakeYtDlp.ValueOf(arguments, "-f"));
        Assert.Equal("deno:" + engine.Tools.Deno, FakeYtDlp.ValueOf(arguments, "--js-runtimes"));
        Assert.Equal(engine.Tools.Ffmpeg, FakeYtDlp.ValueOf(arguments, "--ffmpeg-location"));
        Assert.Equal(Path.Combine(Work, job.Id), FakeYtDlp.ValueOf(arguments, "-P"));
        Assert.Contains("--ignore-config", arguments);
        Assert.Contains("--no-playlist", arguments);
        Assert.DoesNotContain("--limit-rate", arguments);
        Assert.Equal(["--", Clip.AbsoluteUri], arguments.TakeLast(2));
        // And says its version
        Assert.Equal("2026.12.12", Assert.Single(engine.Facts, fact => fact.Key == "version").Text);
    }

    [Fact]
    public async Task While_it_downloads_it_says_how_far_with_the_videos_title_and_pausing_stops_yt_dlp_until_resumed_with_its_limit()
    {
        _ytDlp.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var manager = await ManagerAsync();
        var job = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);
        await _ytDlp.Halfway.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);

        var running = await UntilAsync(manager, job.Id, JobState.Transferring, info => info.Progress.Transferred > 1024);
        Assert.Equal(_ytDlp.Content.Length * 2 / 3 / 2, running.Progress.Transferred);
        Assert.Equal((long?)_ytDlp.Content.Length, running.Progress.Total);
        Assert.Equal(1500.5, running.Progress.Rate);
        Assert.Equal("A clip", Assert.Single(running.Progress.Files).Name);

        await manager.PauseAsync(job.Id, Token);
        Assert.Equal(1, _ytDlp.Stopped);
        Assert.Equal(JobState.Paused, manager.Find(job.Id)!.State);

        _ytDlp.Hold.SetResult();
        await manager.SetJobLimitsAsync(job.Id, new JobLimits { MaxBytesPerSecond = 64_000 }, Token);
        await manager.ResumeAsync(job.Id, Token);
        await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(2, _ytDlp.Downloads.Count);
        Assert.Equal("64000", FakeYtDlp.ValueOf(_ytDlp.Downloads[^1], "--limit-rate"));
        Assert.Contains("--continue", _ytDlp.Downloads[^1]);
    }

    [Theory]
    [InlineData(WriteMode.KeepBoth, "A clip [abc123] (1).mp4", "earlier")]
    [InlineData(WriteMode.Overwrite, "A clip [abc123].mp4", null)]
    public async Task A_file_thats_there_is_kept_beside_or_replaced_as_the_transfer_says(WriteMode mode, string name, string? kept)
    {
        var there = Path.Combine(DownloadsFolder, "A clip [abc123].mp4");
        await File.WriteAllTextAsync(there, "earlier", Token);
        await using var manager = await ManagerAsync();

        var job = await manager.AddAsync(Clip, Downloads, writeMode: mode, cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.Equal(Path.Combine(DownloadsFolder, name), Assert.Single(done.Progress.Files).Location);
        Assert.Equal(_ytDlp.Content, await File.ReadAllBytesAsync(Path.Combine(DownloadsFolder, name), Token));
        if (kept != null)
        {
            Assert.Equal(kept, await File.ReadAllTextAsync(there, Token));
        }
    }

    [Fact]
    public async Task A_file_thats_there_fails_a_transfer_that_says_so_and_stays()
    {
        var there = Path.Combine(DownloadsFolder, "A clip [abc123].mp4");
        await File.WriteAllTextAsync(there, "earlier", Token);
        await using var manager = await ManagerAsync();

        var job = await manager.AddAsync(Clip, Downloads, writeMode: WriteMode.Fail, cancellationToken: Token);
        var failed = await UntilAsync(manager, job.Id, JobState.Failed);

        Assert.Equal(TransferErrorKind.AlreadyExists, failed.Error!.Kind);
        Assert.Equal("earlier", await File.ReadAllTextAsync(there, Token));
    }

    [Fact]
    public async Task Into_a_location_that_isnt_a_folder_it_copies_the_file_through_its_storage_and_deletes_it_there_too()
    {
        await using var manager = await ManagerAsync();

        var job = await manager.AddAsync(Clip, new Uri("location://cloud/films/"), cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        var saved = Path.Combine(CloudFolder, "films", "A clip [abc123].mp4");
        Assert.Equal(_ytDlp.Content, await File.ReadAllBytesAsync(saved, Token));
        Assert.Equal(saved, Assert.Single(done.Progress.Files).Location);
        Assert.False(Directory.Exists(Path.Combine(Work, job.Id)));

        await manager.RemoveAsync(job.Id, deleteData: true, Token);
        Assert.False(File.Exists(saved));
    }

    [Fact]
    public async Task Anywhere_else_is_refused_when_the_transfer_is_added_saying_why()
    {
        await using var manager = await ManagerAsync(localFiles: false);

        var refused = await Assert.ThrowsAsync<ArgumentException>(() => manager.AddAsync(Clip, new Uri(DownloadsFolder + "/"), cancellationToken: Token));

        Assert.Contains("only into locations", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("720", null, "bv*[height<=720]+ba/b[height<=720]/wv*+ba/w", false)]
    [InlineData("720", "audio", "ba/b", true)]
    [InlineData(null, "1080", "bv*[height<=1080]+ba/b[height<=1080]/wv*+ba/w", false)]
    public async Task The_quality_is_the_transfers_own_or_else_the_settings(string? setting, string? own, string format, bool audio)
    {
        if (setting != null)
        {
            _settings[YtDlpPlugin.QualitySetting] = setting;
        }
        await using var manager = await ManagerAsync();
        Dictionary<string, IReadOnlyDictionary<string, string>> settings = new(StringComparer.Ordinal);
        if (own != null)
        {
            settings[YtDlpEngine.EngineName] = new Dictionary<string, string> { [YtDlpEngine.QualitySetting] = own };
            // Another engine's settings aren't this transfer's
            settings["naqel"] = new Dictionary<string, string> { ["something"] = "else" };
        }

        var job = await manager.AddAsync(Clip, Downloads, engineSettings: settings, cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.Equal(own == null ? new Dictionary<string, string>() : new Dictionary<string, string> { [YtDlpEngine.QualitySetting] = own }, done.Settings);
        var arguments = Assert.Single(_ytDlp.Downloads);
        Assert.Equal(format, FakeYtDlp.ValueOf(arguments, "-f"));
        Assert.Equal(audio, arguments.Contains("--extract-audio"));
        Assert.EndsWith(audio ? ".m4a" : ".mp4", Assert.Single(done.Progress.Files).Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Asked_about_the_quality_it_offers_the_heights_the_video_has_and_keeps_the_answer()
    {
        _settings[YtDlpPlugin.QualitySetting] = VideoQuality.Ask;
        _ytDlp.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var manager = await ManagerAsync();
        var job = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);

        await Wait.UntilAsync(() => manager.Interactions.Pending.Count > 0, () => "it asks");
        var question = Assert.Single(manager.Interactions.Pending).Request;
        Assert.Equal((InteractionKind.Choice, "questions.quality", job.Id, "A clip"), (question.Kind, question.Key, question.JobId, question.Message));
        Assert.Equal(["best", "1080", "720", "360", "audio"], question.Choices);
        Assert.Equal(["Best", "1080p", "720p", "360p", "Audio only"], question.Choices.Select(choice => question.ChoiceTitles[choice]));
        Assert.True(manager.Interactions.Answer(manager.Interactions.Pending[0].Id, new InteractionAnswer("720")));

        // Paused and resumed, it doesn't ask again
        await _ytDlp.Halfway.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        await manager.PauseAsync(job.Id, Token);
        _ytDlp.Hold.SetResult();
        await manager.ResumeAsync(job.Id, Token);
        await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.Single(_ytDlp.Calls, call => call.Contains("--dump-single-json"));
        Assert.All(_ytDlp.Downloads, arguments => Assert.Equal(VideoQuality.FormatOf("720"), FakeYtDlp.ValueOf(arguments, "-f")));
        Assert.Equal(2, _ytDlp.Downloads.Count);
    }

    [Fact]
    public async Task A_quality_not_chosen_fails_the_transfer_saying_so()
    {
        _settings[YtDlpPlugin.QualitySetting] = VideoQuality.Ask;
        await using var manager = await ManagerAsync();
        var job = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);

        await Wait.UntilAsync(() => manager.Interactions.Pending.Count > 0, () => "it asks");
        manager.Interactions.Answer(manager.Interactions.Pending[0].Id, InteractionAnswer.Declined);
        var failed = await UntilAsync(manager, job.Id, JobState.Failed);

        Assert.Equal(("errors.noQuality", "No quality was chosen for the video"), (failed.Error!.Key, failed.Error.Message));
        Assert.Empty(_ytDlp.Downloads);
    }

    [Fact]
    public async Task What_yt_dlp_says_went_wrong_fails_the_transfer()
    {
        _ytDlp.Error = "[youtube] abc123: Video unavailable";
        await using var manager = await ManagerAsync();
        var job = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);

        var failed = await UntilAsync(manager, job.Id, JobState.Failed);

        Assert.Equal((TransferErrorKind.NotFound, "[youtube] abc123: Video unavailable"), (failed.Error!.Kind, failed.Error.Message));
        Assert.Empty(Directory.GetFiles(DownloadsFolder));
    }

    [Fact]
    public async Task The_engine_can_be_chosen_for_a_page_of_any_site()
    {
        await using var manager = await ManagerAsync();
        var page = new Uri("https://example.test/a-page-with-a-video");
        Assert.False(manager.Engines.Single().CanHandle(page));

        var job = await manager.AddAsync(page, Downloads, engine: YtDlpEngine.EngineName, cancellationToken: Token);

        Assert.Equal(YtDlpEngine.EngineName, job.Engine);
        await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(page.AbsoluteUri, Assert.Single(_ytDlp.Downloads)[^1]);
    }

    [Fact]
    public async Task A_whole_playlist_downloads_each_video_into_a_folder_of_its_name_and_goes_with_it()
    {
        _ytDlp.Playlist = ["One", "Two"];
        await using var manager = await ManagerAsync();
        var playlist = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            [YtDlpEngine.EngineName] = new Dictionary<string, string> { [YtDlpEngine.PlaylistSetting] = "true" }
        };

        var job = await manager.AddAsync(Clip, Downloads, engineSettings: playlist, cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        var folder = Path.Combine(DownloadsFolder, FakeYtDlp.PlaylistTitle);
        string[] names = ["One [v0].mp4", "Two [v1].mp4"];
        foreach (var name in names)
        {
            Assert.Equal(_ytDlp.Content, await File.ReadAllBytesAsync(Path.Combine(folder, name), Token));
        }
        Assert.Equal(names.Select(name => ($"{FakeYtDlp.PlaylistTitle}/{name}", name, true, (string?)Path.Combine(folder, name))),
            done.Progress.Files.Select(file => (file.Path, file.Name, file.Done, file.Location)));
        Assert.Equal((long?)(_ytDlp.Content.Length * 2), done.Progress.Total);
        Assert.Contains("--yes-playlist", Assert.Single(_ytDlp.Downloads));

        // Removed with its files, the playlist's folder goes too, but not the location's
        await manager.RemoveAsync(job.Id, deleteData: true, Token);
        Assert.False(Directory.Exists(folder));
        Assert.True(Directory.Exists(DownloadsFolder));
    }

    [Fact]
    public async Task Unless_the_transfer_says_so_a_video_in_a_playlist_is_downloaded_alone()
    {
        _ytDlp.Playlist = ["One", "Two"];
        await using var manager = await ManagerAsync();

        var job = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.Equal("A clip [abc123].mp4", Assert.Single(done.Progress.Files).Name);
        Assert.Contains("--no-playlist", Assert.Single(_ytDlp.Downloads));
        Assert.False(Directory.Exists(Path.Combine(DownloadsFolder, FakeYtDlp.PlaylistTitle)));
    }

    [Fact]
    public async Task Asked_about_a_playlists_quality_it_offers_its_first_videos_heights()
    {
        _settings[YtDlpPlugin.QualitySetting] = VideoQuality.Ask;
        _ytDlp.Playlist = ["One", "Two"];
        await using var manager = await ManagerAsync();
        var playlist = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            [YtDlpEngine.EngineName] = new Dictionary<string, string> { [YtDlpEngine.PlaylistSetting] = "true" }
        };
        var job = await manager.AddAsync(Clip, Downloads, engineSettings: playlist, cancellationToken: Token);

        await Wait.UntilAsync(() => manager.Interactions.Pending.Count > 0, () => "it asks");
        var question = Assert.Single(manager.Interactions.Pending).Request;
        Assert.Equal(FakeYtDlp.PlaylistTitle, question.Message);
        Assert.Equal(["best", "1080", "720", "360", "audio"], question.Choices);
        Assert.Equal("1", FakeYtDlp.ValueOf(Assert.Single(_ytDlp.Calls, call => call.Contains("--dump-single-json")), "--playlist-items"));
        manager.Interactions.Answer(manager.Interactions.Pending[0].Id, new InteractionAnswer("360"));

        var done = await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(2, done.Progress.Files.Count);
        Assert.Equal(VideoQuality.FormatOf("360"), FakeYtDlp.ValueOf(Assert.Single(_ytDlp.Downloads), "-f"));
    }

    [Fact]
    public async Task Removed_with_its_file_after_a_restart_the_file_is_deleted()
    {
        string id;
        await using (var manager = await ManagerAsync())
        {
            id = (await manager.AddAsync(Clip, Downloads, cancellationToken: Token)).Id;
            await UntilAsync(manager, id, JobState.Completed);
        }
        var saved = Path.Combine(DownloadsFolder, "A clip [abc123].mp4");
        Assert.True(File.Exists(saved));

        await using (var manager = await ManagerAsync())
        {
            Assert.Equal(JobState.Completed, manager.Find(id)!.State);
            await manager.RemoveAsync(id, deleteData: true, Token);
        }
        Assert.False(File.Exists(saved));
    }

    private YtDlpEngine Engine()
    {
        var tools = new YtDlpTools(Path.Combine(_temp, "plugin", "tools"), new HttpClient(new FakeReleases(ToolPlatform.Current)), _ytDlp, sources: FakeReleases.Sources);
        var engine = new YtDlpEngine(key => _settings.GetValueOrDefault(key), tools, _ytDlp, Work);
        _engines.Add(engine);
        return engine;
    }

    private async Task<JobManager> ManagerAsync(bool localFiles = true)
    {
        var locations = new StorageLocations();
        locations.Add("downloads", new FileStorage(DownloadsFolder));
        locations.Add("cloud", new Cloud(new FileStorage(CloudFolder)));
        var manager = new JobManager(new JobManagerOptions { Locations = locations, LocalFiles = localFiles, Store = _store, Engines = { Engine() } });
        await manager.StartAsync(Token);
        return manager;
    }

    private static async Task<JobInfo> UntilAsync(JobManager manager, string jobId, JobState state, Func<JobInfo, bool>? and = null)
    {
        await Wait.UntilAsync(() => manager.Find(jobId) is { } job && job.State == state && (and?.Invoke(job) ?? true),
            () => $"the job is {state}, not {manager.Find(jobId)?.State} ({manager.Find(jobId)?.Error?.Message})");
        return manager.Find(jobId)!;
    }

    // A storage that isn't a folder on disk to Naqel, such as a cloud drive, kept in one for the test
    private sealed class Cloud(FileStorage folder) : IStorage, IStorageDelete
    {
        public StorageCapabilities Capabilities => folder.Capabilities;

        public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) => folder.GetAsync(path, cancellationToken);

        public IAsyncEnumerable<StorageItem> ListAsync(string folderPath, bool recursive, CancellationToken cancellationToken) =>
            folder.ListAsync(folderPath, recursive, cancellationToken);

        public ITransferSource OpenRead(StorageItem file) => folder.OpenRead(file);

        public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => folder.OpenWrite(path, mode, info);

        public Task DeleteAsync(StorageItem item, CancellationToken cancellationToken) => folder.DeleteAsync(item, cancellationToken);
    }
}
