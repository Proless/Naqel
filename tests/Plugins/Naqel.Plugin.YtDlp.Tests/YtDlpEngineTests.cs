using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Manager;
using Naqel.Manager.Tests.Fakes;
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
    private readonly FakePictures _pictures = new();
    private readonly FakeEntries _entries = new();
    private readonly MemoryJobStore _store = new();
    private readonly Dictionary<string, string> _settings = new(StringComparer.Ordinal) { [YtDlpPlugin.AutoUpdateSetting] = "false" };
    private readonly List<YtDlpEngine> _engines = [];
    private readonly UploadLinks _links = new();
    private readonly RemoteStorage _server;

    public YtDlpEngineTests() => _server = new RemoteStorage(ServerFolder);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string DownloadsFolder => Path.Combine(_temp, "downloads");

    private string CloudFolder => Path.Combine(_temp, "cloud");

    // Of a storage on a server that can go on with a file, such as one over SMB
    private string ServerFolder => Path.Combine(_temp, "server");

    private string Work => Path.Combine(_temp, "work");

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
    [InlineData("https://www.youtube.com/watch?v=jNQXAC9IVRw", true)]
    [InlineData("https://m.youtube.com/watch?v=jNQXAC9IVRw", true)]
    [InlineData("http://youtu.be/jNQXAC9IVRw", true)]
    [InlineData("https://artist.bandcamp.com/track/song", true)]
    [InlineData("https://x.com/someone/status/1234567890", true)]
    [InlineData("https://notyoutube.com/watch?v=jNQXAC9IVRw", false)]
    [InlineData("https://example.test/film.mp4", false)]
    [InlineData("https://releases.ubuntu.com/24.04/ubuntu-24.04-desktop-amd64.iso", false)]
    [InlineData("https://www.dropbox.com/s/nelirfsxnmcfbfh/clip.mp4?dl=0", false)]
    [InlineData("https://app.box.com/s/mlnhfzicq48gwf2p4okhwm8yhjk1ot2a/file/510727257538", false)]
    [InlineData("ftp://youtube.com/watch?v=jNQXAC9IVRw", false)]
    [InlineData("location://downloads/youtube.com", false)]
    [InlineData("magnet:?xt=urn:btih:abc", false)]
    public void It_takes_links_to_the_sites_yt_dlp_knows_but_not_to_cloud_drives(string link, bool takes)
    {
        Assert.Equal(takes, Engine().CanHandle(new Uri(link)));
    }

    [Fact]
    public void Domains_left_out_dont_go_to_it_and_more_ones_do()
    {
        _settings[YtDlpPlugin.ExcludedSetting] = "youtube.com\nwww.vimeo.com";
        _settings[YtDlpPlugin.SitesSetting] = "example.test\nplayer.vimeo.com\ndropbox.com";
        var engine = Engine();

        Assert.False(engine.CanHandle(Clip));
        Assert.False(engine.CanHandle(new Uri("https://vimeo.com/76979871")));
        // One added wins over one left out
        Assert.True(engine.CanHandle(new Uri("https://player.vimeo.com/video/76979871")));
        Assert.True(engine.CanHandle(new Uri("https://cdn.example.test/film")));
        Assert.True(engine.CanHandle(new Uri("https://www.dropbox.com/s/nelirfsxnmcfbfh/clip.mp4?dl=0")));
        Assert.True(engine.CanHandle(new Uri("https://www.arte.tv/en/videos/088501-000-A/mexico/")));
    }

    [Fact]
    public async Task A_new_yt_dlp_says_the_sites_it_knows_once_with_the_first_transfer_or_as_its_updated()
    {
        var added = new Uri("https://new.test/42");
        await using var manager = await ManagerAsync();
        var engine = _engines.Single();
        Assert.False(engine.CanHandle(added));
        _ytDlp.Version = "2099.01.01";

        foreach (var link in new[] { Clip, new Uri("https://www.youtube.com/watch?v=second") })
        {
            await UntilAsync(manager, (await manager.AddAsync(link, Downloads, resolver: YtDlpEngine.EngineName, cancellationToken: Token)).Id, JobState.Completed);
        }

        await Wait.UntilAsync(() => engine.CanHandle(added), () => "the new site is known");
        Assert.Equal((1, "2099.01.01"), (_ytDlp.SitesAsked, engine.Sites.Version));
        Assert.False(engine.CanHandle(Clip));

        _ytDlp.Version = "2099.02.02";
        _ytDlp.Sites = """[{"name": "newer", "patterns": ["https://newer\\.test/"]}]""";
        Assert.Equal("2099.02.02", await engine.UpdateAsync(Token));
        Assert.True(engine.CanHandle(new Uri("https://newer.test/")));
    }

    [Fact]
    public async Task One_that_cant_say_its_sites_is_asked_once_not_with_every_transfer()
    {
        await using var manager = await ManagerAsync();
        _ytDlp.Version = "2099.01.01";
        _ytDlp.Sites = "[]";

        await UntilAsync(manager, (await manager.AddAsync(Clip, Downloads, cancellationToken: Token)).Id, JobState.Completed);
        await Wait.UntilAsync(() => _ytDlp.SitesAsked > 0, () => "it's asked for its sites");
        await UntilAsync(manager, (await manager.AddAsync(new Uri("https://www.youtube.com/watch?v=second"), Downloads, cancellationToken: Token)).Id, JobState.Completed);

        Assert.Equal(1, _ytDlp.SitesAsked);
        Assert.True(_engines.Single().CanHandle(Clip));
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
        Assert.Equal("4", FakeYtDlp.ValueOf(arguments, "--concurrent-fragments"));
        Assert.Equal(["--", Clip.AbsoluteUri], arguments.TakeLast(2));
        // And says its version
        Assert.Equal(_ytDlp.Version, Assert.Single(engine.Facts, fact => fact.Key == "version").Text);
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
        await manager.SetJobLimitsAsync(job.Id, new JobLimits { MaxBytesPerSecond = 64_000, MaxConnections = 2 }, Token);
        await manager.ResumeAsync(job.Id, Token);
        await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(2, _ytDlp.Downloads.Count);
        // yt-dlp limits each connection, so each gets its part
        Assert.Equal(("2", "32000"), (FakeYtDlp.ValueOf(_ytDlp.Downloads[^1], "--concurrent-fragments"), FakeYtDlp.ValueOf(_ytDlp.Downloads[^1], "--limit-rate")));
        Assert.Contains("--continue", _ytDlp.Downloads[^1]);
    }

    [Fact]
    public async Task A_running_transfers_limits_change_by_running_yt_dlp_anew_where_it_stopped()
    {
        _ytDlp.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var manager = await ManagerAsync();
        var job = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);
        await _ytDlp.Halfway.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);

        await manager.SetJobLimitsAsync(job.Id, new JobLimits { MaxBytesPerSecond = 8_000, MaxConnections = 8 }, Token);
        await Wait.UntilAsync(() => _ytDlp.Downloads.Count == 2, () => "it runs again");
        Assert.Equal((1, "1000"), (_ytDlp.Stopped, FakeYtDlp.ValueOf(_ytDlp.Downloads[1], "--limit-rate")));
        Assert.Equal(JobState.Transferring, manager.Find(job.Id)!.State);

        // The same again changes nothing
        await manager.SetJobLimitsAsync(job.Id, new JobLimits { MaxBytesPerSecond = 8_000, MaxConnections = 8 }, Token);
        _ytDlp.Hold.SetResult();
        await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(2, _ytDlp.Downloads.Count);
    }

    [Fact]
    public async Task The_overall_limit_is_shared_by_the_transfers_that_download_and_shared_anew_as_they_change()
    {
        _ytDlp.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var manager = await ManagerAsync();
        var limits = new JobLimits { MaxConnections = 1 };
        string[] Rates(Uri link) => [.. _ytDlp.Downloads.Where(call => call[^1] == link.AbsoluteUri).Select(call => call.Contains("--limit-rate") ? FakeYtDlp.ValueOf(call, "--limit-rate") : "none")];
        var other = new Uri("https://www.youtube.com/watch?v=other");
        await manager.AddAsync(Clip, Downloads, limits: limits, cancellationToken: Token);
        var second = await manager.AddAsync(other, Downloads, limits: limits with { MaxBytesPerSecond = 20_000 }, cancellationToken: Token);
        await Wait.UntilAsync(() => _ytDlp.Downloads.Count == 2, () => "both download");

        // Half for each, but no more than its own
        await manager.SetEngineLimitsAsync(new EngineLimits { MaxBytesPerSecond = 100_000 }, Token);
        await Wait.UntilAsync(() => Rates(Clip).Length == 2, () => "it's shared");
        Assert.Equal(["none", "50000"], Rates(Clip));
        Assert.Equal(["20000"], Rates(other));

        // All of it for the one left
        await manager.PauseAsync(second.Id, Token);
        await Wait.UntilAsync(() => Rates(Clip).Length == 3, () => "it's shared anew");
        await manager.SetEngineLimitsAsync(EngineLimits.None, Token);
        await Wait.UntilAsync(() => Rates(Clip).Length == 4, () => "the limit is lifted");
        Assert.Equal(["none", "50000", "100000", "none"], Rates(Clip));
        Assert.True(manager.Engines[0].Capabilities.EngineLimits);
    }

    [Fact]
    public async Task A_site_that_says_its_asked_too_much_has_the_transfer_wait()
    {
        _ytDlp.Error = "[youtube] abc123: Unable to download webpage: HTTP Error 429: Too Many Requests";
        await using var manager = await ManagerAsync();
        var job = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);

        var waiting = await UntilAsync(manager, job.Id, JobState.Queued, info => info.WaitsUntil != null);

        Assert.Equal((TransferErrorKind.RateLimited, _ytDlp.Error), (waiting.Error!.Kind, waiting.Error.Message));
        Assert.InRange(waiting.WaitsUntil!.Value - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(15), YtDlpOutput.RateLimitDelay);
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
        // Where the user had it saved stays
        Assert.Equal(["films"], Directory.GetFileSystemEntries(CloudFolder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Anywhere_else_is_refused_when_the_transfer_is_added_saying_why()
    {
        await using var manager = await ManagerAsync(localFiles: false);

        var refused = await Assert.ThrowsAsync<ArgumentException>(() => manager.AddAsync(Clip, new Uri(DownloadsFolder + "/"), cancellationToken: Token));

        Assert.Contains("yt-dlp can't save to file:///", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("720p", null, "bv*[height<=720]+ba/b[height<=720]/wv*+ba/w", false)]
    [InlineData("720p", "audio", "ba/b", true)]
    [InlineData(null, "1080p", "bv*[height<=1080]+ba/b[height<=1080]/wv*+ba/w", false)]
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

        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: settings, cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.Equal(own == null ? new Dictionary<string, string>() : new Dictionary<string, string> { [YtDlpEngine.QualitySetting] = own }, done.Settings);
        var arguments = Assert.Single(_ytDlp.Downloads);
        Assert.Equal(format, FakeYtDlp.ValueOf(arguments, "-f"));
        Assert.Equal(audio, arguments.Contains("--extract-audio"));
        Assert.EndsWith(audio ? ".m4a" : ".mp4", Assert.Single(done.Progress.Files).Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Prompting_for_the_quality_it_offers_the_heights_the_video_has_and_keeps_the_response()
    {
        _settings[YtDlpPlugin.QualitySetting] = VideoQuality.Ask;
        _ytDlp.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var manager = await ManagerAsync();
        var job = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);

        await Wait.UntilAsync(() => manager.Prompts.Pending.Count > 0, () => "it asks");
        var prompt = Assert.Single(manager.Prompts.Pending).Request;
        Assert.Equal(("prompts.quality", job.Id, "A clip"), (prompt.Key, prompt.JobId, prompt.View.Title));
        // The video with its picture and facts, and its qualities, the best first, each with how big it is
        Assert.Equal("image/jpeg", prompt.View.ImageType);
        Assert.Contains(prompt.View.Facts, fact => fact.Key == "duration");
        var quality = Assert.Single(Assert.IsType<FieldsBlock>(prompt.View.Blocks[0]).Fields);
        Assert.Equal((YtDlpEngine.QualitySetting, "best", true), (quality.Key, quality.Default, quality.Required));
        Assert.Equal(["best", "1080p", "720p", "360p", "audio"], quality.Choices);
        Assert.Equal(new Dictionary<string, string> { ["best"] = "Best", ["audio"] = "Audio only" }, quality.ChoiceTitles);
        Assert.Contains(quality.ChoiceFacts["720p"], fact => fact.Kind == FactKind.Bytes);
        Assert.Equal([("download", ActionKind.Primary)], prompt.Responses.Select(button => (button.Key, button.Kind)));
        Assert.True(manager.Prompts.Respond(manager.Prompts.Pending[0].Id, Download("720p")));

        // Paused and resumed, it doesn't ask again
        await _ytDlp.Halfway.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        await manager.PauseAsync(job.Id, Token);
        _ytDlp.Hold.SetResult();
        await manager.ResumeAsync(job.Id, Token);
        await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.Single(_ytDlp.Calls, call => call.Contains("--dump-single-json"));
        Assert.All(_ytDlp.Downloads, arguments => Assert.Equal(new DownloadChoices("720p").Format, FakeYtDlp.ValueOf(arguments, "-f")));
        Assert.Equal(2, _ytDlp.Downloads.Count);
    }

    // Declined, or responded to with a quality the video doesn't have, or none
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "480p")]
    [InlineData(false, null)]
    public async Task A_quality_not_chosen_fails_the_transfer_saying_so(bool declined, string? quality)
    {
        _settings[YtDlpPlugin.QualitySetting] = VideoQuality.Ask;
        await using var manager = await ManagerAsync();
        var job = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);

        await Wait.UntilAsync(() => manager.Prompts.Pending.Count > 0, () => "it asks");
        manager.Prompts.Respond(manager.Prompts.Pending[0].Id, declined ? PromptResponse.Declined : Download(quality));
        var failed = await UntilAsync(manager, job.Id, JobState.Failed);

        Assert.Equal(("errors.noQuality", "No video quality selected"), (failed.Error!.Key, failed.Error.Message));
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
        Assert.False(manager.Engines[0].CanHandle(page));

        var job = await manager.AddAsync(page, Downloads, resolver: YtDlpEngine.EngineName, cancellationToken: Token);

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

        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: playlist, cancellationToken: Token);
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
    public async Task A_video_of_a_playlist_that_cant_be_had_is_named_once_the_others_are_saved_and_only_it_is_tried_again()
    {
        _ytDlp.Playlist = ["One", "Two", "Three"];
        _ytDlp.Broken[1] = "Private video";
        await using var manager = await ManagerAsync();
        var job = await manager.AddAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), Downloads, cancellationToken: Token);
        var failed = await UntilAsync(manager, job.Id, JobState.Failed);

        var folder = Path.Combine(DownloadsFolder, FakeYtDlp.PlaylistTitle);
        // First, as it says why where it failed for something else
        Assert.Equal("1 of 3 videos couldn't be downloaded: [fake] v1: Private video", failed.Error!.Message);
        Assert.Equal(["One [v0].mp4", "Three [v2].mp4"], NamesIn(folder));
        Assert.Equal((TransferErrorKind.Unauthorized, "errors.missing", "1", "3", "[fake] v1: Private video"),
            (failed.Error.Kind, failed.Error.Key, failed.Error.Arguments["count"], failed.Error.Arguments["total"], failed.Error.Arguments["reason"]));
        Assert.Equal([true, true], failed.Progress.Files.Select(file => file.Done));

        // Still not there, it says the same, having asked for nothing else
        await manager.ResumeAsync(job.Id, Token);
        await Wait.UntilAsync(() => _ytDlp.Downloads.Count == 2 && manager.Find(job.Id)!.State == JobState.Failed, () => "it failed again");
        Assert.Equal(failed.Error.Message, manager.Find(job.Id)!.Error!.Message);
        Assert.Equal(["fake v0", "fake v2"], _ytDlp.Archives[1]);

        // Once it is, the job is whole, and goes with all its files
        _ytDlp.Broken.Clear();
        await manager.ResumeAsync(job.Id, Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(["One [v0].mp4", "Three [v2].mp4", "Two [v1].mp4"], done.Progress.Files.Select(file => file.Name).Order(StringComparer.Ordinal));
        Assert.Equal((long?)(_ytDlp.Content.Length * 3), done.Progress.Total);
        Assert.False(Directory.Exists(Path.Combine(Work, job.Id)));
        await manager.RemoveAsync(job.Id, deleteData: true, Token);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task A_playlists_videos_are_saved_as_they_finish_and_a_restart_goes_on_with_the_rest()
    {
        _ytDlp.Playlist = ["One", "Two"];
        _ytDlp.HoldAt = 1;
        _ytDlp.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var folder = Path.Combine(CloudFolder, FakeYtDlp.PlaylistTitle);
        string id;
        await using (var manager = await ManagerAsync())
        {
            id = (await manager.AddAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), new Uri("location://cloud/"), cancellationToken: Token)).Id;
            // The second is known a moment before it says how much of it is there
            var running = await UntilAsync(manager, id, JobState.Transferring, info => info.Progress is { Files: [{ Done: true }, { Done: false }] } progress && progress.Transferred > _ytDlp.Content.Length);
            Assert.Equal(["One [v0].mp4"], NamesIn(folder));
            Assert.Equal(("One [v0].mp4", "Two"), (running.Progress.Files[0].Name, running.Progress.Files[1].Name));
            Assert.Equal(_ytDlp.Content.Length + 1024, running.Progress.Transferred);
            Assert.Equal((long?)(_ytDlp.Content.Length * 2), running.Progress.Total);
        }

        _ytDlp.Hold.SetResult();
        await using (var manager = await ManagerAsync())
        {
            var done = await UntilAsync(manager, id, JobState.Completed);
            Assert.Equal(["fake v0"], _ytDlp.Archives[^1]);
            Assert.Equal(["One [v0].mp4", "Two [v1].mp4"], NamesIn(folder));
            Assert.Equal(["One [v0].mp4", "Two [v1].mp4"], done.Progress.Files.Select(file => file.Name));
            await manager.RemoveAsync(id, deleteData: true, Token);
            // With the playlist's folder
            Assert.Empty(Directory.GetFileSystemEntries(CloudFolder));
        }
    }

    [Fact]
    public async Task A_playlists_video_that_cant_be_saved_stops_the_rest()
    {
        _ytDlp.Playlist = ["One", "Two"];
        _ytDlp.HoldAt = 1;
        _ytDlp.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var folder = Path.Combine(DownloadsFolder, FakeYtDlp.PlaylistTitle);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "One [v0].mp4"), "earlier", Token);
        await using var manager = await ManagerAsync();

        var job = await manager.AddAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), Downloads, writeMode: WriteMode.Fail, cancellationToken: Token);
        var failed = await UntilAsync(manager, job.Id, JobState.Failed);

        Assert.Equal(TransferErrorKind.AlreadyExists, failed.Error!.Kind);
        await Wait.UntilAsync(() => _ytDlp.Stopped == 1, () => "yt-dlp is stopped");
        Assert.Equal("earlier", await File.ReadAllTextAsync(Path.Combine(folder, "One [v0].mp4"), Token));
    }

    [Theory]
    [InlineData(true)]
    // Then it has to be downloaded again
    [InlineData(false)]
    public async Task A_video_that_couldnt_be_saved_is_saved_when_its_tried_again_without_asking_its_site(bool stillThere)
    {
        _server.Asked = (what, _) =>
        {
            if (what == "complete")
            {
                throw new TransferException("Nothing more is taken", TransferErrorKind.Unauthorized);
            }
        };
        await using var manager = await ManagerAsync();
        var job = await manager.AddAsync(Clip, new Uri("location://server/"), cancellationToken: Token);
        var failed = await UntilAsync(manager, job.Id, JobState.Failed);
        // Not that it wants a sign-in to the site
        Assert.Equal(("Nothing more is taken", null), (failed.Error!.Message, failed.Error.Key));
        var made = Path.Combine(Work, job.Id, "A clip [abc123].mp4");
        Assert.Equal(_ytDlp.Content, await File.ReadAllBytesAsync(made, Token));
        var calls = _ytDlp.Calls.Count;
        if (!stillThere)
        {
            File.Delete(made);
        }

        _server.Asked = null;
        await manager.ResumeAsync(job.Id, Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.Equal(stillThere ? 0 : 1, _ytDlp.Calls.Skip(calls).Count(call => call[^1] == Clip.AbsoluteUri));
        Assert.Equal(stillThere, _ytDlp.Calls.Count == calls);
        Assert.Equal(["A clip [abc123].mp4"], NamesIn(ServerFolder));
        Assert.Equal(("A clip [abc123].mp4", (long?)_ytDlp.Content.Length), (Assert.Single(done.Progress.Files).Name, done.Progress.Total));
        Assert.False(Directory.Exists(Path.Combine(Work, job.Id)));
    }

    [Fact]
    public async Task Videos_on_their_way_into_a_storage_go_on_after_a_restart_and_yt_dlp_isnt_run_again()
    {
        _ytDlp.Playlist = ["One", "Two"];
        var folder = Path.Combine(ServerFolder, FakeYtDlp.PlaylistTitle);
        var all = _ytDlp.Content.Length * 2;
        string id;
        await using (var manager = await ManagerAsync())
        {
            // Both are downloaded long before the first is saved
            id = (await manager.AddAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), new Uri("location://server/"), limits: new JobLimits { MaxBytesPerSecond = 50_000 }, cancellationToken: Token)).Id;
            var saving = await UntilAsync(manager, id, JobState.Saving, info => info.Progress.Saved > 0);
            Assert.Equal((all, (long?)all), (saving.Progress.Transferred, saving.Progress.Total));
            Assert.InRange(saving.Progress.Saved!.Value, 1, all - 1);
            Assert.Equal([("One", false), ("Two", false)], saving.Progress.Files.Select(file => (file.Name, file.Done)));
            Assert.DoesNotContain(NamesIn(folder), name => name!.EndsWith(".mp4", StringComparison.Ordinal));
        }
        var calls = _ytDlp.Calls.Count;

        await using (var manager = await ManagerAsync())
        {
            await manager.SetJobLimitsAsync(id, JobLimits.None, Token);
            var done = await UntilAsync(manager, id, JobState.Completed);

            Assert.Equal(calls, _ytDlp.Calls.Count);
            Assert.Equal(["One [v0].mp4", "Two [v1].mp4"], NamesIn(folder));
            Assert.All(NamesIn(folder), name => Assert.Equal(_ytDlp.Content, File.ReadAllBytes(Path.Combine(folder, name!))));
            Assert.Equal(["One [v0].mp4", "Two [v1].mp4"], done.Progress.Files.Select(file => file.Name));
            Assert.Equal((null, null), (done.Progress.Saved, done.Progress.Checked));
        }
    }

    [Fact]
    public async Task A_video_that_was_just_saved_as_Naqel_stopped_isnt_saved_once_more()
    {
        _ytDlp.Playlist = ["One", "Two"];
        _ytDlp.HoldAt = 1;
        _ytDlp.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var folder = Path.Combine(ServerFolder, FakeYtDlp.PlaylistTitle);
        string id;
        await using (var manager = await ManagerAsync())
        {
            id = (await manager.AddAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), new Uri("location://server/"), cancellationToken: Token)).Id;
            await UntilAsync(manager, id, JobState.Transferring, info => info.Progress.Files is [{ Done: true }, { Done: false }]);
        }
        // As if it hadn't come to forgetting what it made of it, nor to deleting that
        var path = $"{FakeYtDlp.PlaylistTitle}/One [v0].mp4";
        var file = new MadeFile(path, _ytDlp.Content.Length, "fake v0", new Dictionary<string, string>(), InPlaylist: true, [new MadePart(path, ".mp4", _ytDlp.Content.Length)]);
        await _store.SetEngineStateAsync(id, MadeFiles.Key, JsonSerializer.Serialize(new { IsAll = false, Files = new[] { file } }), Token);
        await File.WriteAllBytesAsync(Path.Combine(Work, id, path), _ytDlp.Content, Token);

        _ytDlp.Hold.SetResult();
        await using (var manager = await ManagerAsync())
        {
            var done = await UntilAsync(manager, id, JobState.Completed);
            Assert.Equal(["fake v0"], _ytDlp.Archives[^1]);
            Assert.Equal(["One [v0].mp4", "Two [v1].mp4"], NamesIn(folder));
            Assert.Equal((long?)(_ytDlp.Content.Length * 2), done.Progress.Total);
        }
    }

    [Theory]
    [InlineData(300_000, 2)]
    // Each alone, where nothing says how large they are
    [InlineData(null, 1)]
    public async Task A_playlist_larger_than_the_work_folder_goes_through_it(int? needs, int atOnce)
    {
        const long limit = 700_000;
        _ytDlp.Playlist = ["One", "Two", "Three", "Four"];
        _ytDlp.Needs = _ => needs;
        var saves = HoldSaving();
        var largest = 0L;
        await using var manager = await ManagerAsync(limit: limit);
        _ytDlp.Made = () => largest = Math.Max(largest, manager.MeasureWorkFolder());

        var job = await manager.AddAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), new Uri("location://server/"), cancellationToken: Token);
        // It asks for the next, and waits until one of those before is saved
        await Wait.UntilAsync(() => _ytDlp.Asked == atOnce + 1, () => $"{atOnce} are downloaded");
        await Task.Delay(200, Token);
        Assert.Equal((atOnce + 1, JobState.Transferring), (_ytDlp.Asked, manager.Find(job.Id)!.State));
        Assert.Equal(atOnce, Directory.GetFiles(Path.Combine(Work, job.Id, FakeYtDlp.PlaylistTitle)).Length);
        saves.Set();
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.Equal(["Four [v3].mp4", "One [v0].mp4", "Three [v2].mp4", "Two [v1].mp4"], NamesIn(Path.Combine(ServerFolder, FakeYtDlp.PlaylistTitle)));
        Assert.Equal((4, (long?)(_ytDlp.Content.Length * 4)), (done.Progress.Files.Count, done.Progress.Total));
        Assert.Single(_ytDlp.Downloads);
        Assert.InRange(largest, _ytDlp.Content.Length, limit);
    }

    [Fact]
    public async Task While_a_video_waits_for_room_other_limits_and_a_pause_leave_what_is_there_to_be_saved()
    {
        _ytDlp.Playlist = ["One", "Two", "Three"];
        var saves = HoldSaving();
        await using var manager = await ManagerAsync(limit: 400_000);
        // Just as the first is whole, too
        _ytDlp.Made = () =>
        {
            _ytDlp.Made = null;
            manager.SetJobLimitsAsync(Assert.Single(manager.Jobs).Id, new JobLimits { MaxConnections = 2 }, Token).GetAwaiter().GetResult();
            Thread.Sleep(100);
        };
        var job = await manager.AddAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), new Uri("location://server/"), cancellationToken: Token);
        await Wait.UntilAsync(() => _ytDlp.Asked == 3, () => "the second asks for room again, run anew");
        await manager.SetJobLimitsAsync(job.Id, new JobLimits { MaxConnections = 3 }, Token);
        await Wait.UntilAsync(() => _ytDlp.Asked == 4, () => "it asks once more");
        Assert.Equal(["fake v0"], _ytDlp.Archives[^1]);
        saves.Set();
        await Wait.UntilAsync(() => NamesIn(Path.Combine(ServerFolder, FakeYtDlp.PlaylistTitle)).Any(), () => "the first is saved");
        await manager.PauseAsync(job.Id, Token);
        await manager.ResumeAsync(job.Id, Token);

        await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(["One [v0].mp4", "Three [v2].mp4", "Two [v1].mp4"], NamesIn(Path.Combine(ServerFolder, FakeYtDlp.PlaylistTitle)));
    }

    [Fact]
    public async Task One_whose_own_videos_fill_the_work_folder_goes_on_with_those_after_they_couldnt_be_saved()
    {
        _ytDlp.Playlist = ["One", "Two"];
        _server.Asked = (what, _) =>
        {
            if (what == "complete")
            {
                // Once the next has found no room beside it
                Assert.True(SpinWait.SpinUntil(() => _ytDlp.Asked == 2, TimeSpan.FromSeconds(30)));
                Thread.Sleep(100);
                throw new TransferException("Nothing more is taken", TransferErrorKind.Unauthorized);
            }
        };
        await using var manager = await ManagerAsync(limit: 400_000);
        var job = await manager.AddAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), new Uri("location://server/"), cancellationToken: Token);
        Assert.Equal("Nothing more is taken", (await UntilAsync(manager, job.Id, JobState.Failed)).Error!.Message);

        _server.Asked = null;
        await manager.ResumeAsync(job.Id, Token);

        await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(["One [v0].mp4", "Two [v1].mp4"], NamesIn(Path.Combine(ServerFolder, FakeYtDlp.PlaylistTitle)));
    }

    [Fact]
    public async Task While_others_have_the_room_a_video_waits_in_the_queue()
    {
        _ytDlp.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var manager = await ManagerAsync(limit: 500_000);
        var first = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);
        await _ytDlp.Halfway.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);

        var second = await manager.AddAsync(Clip, Downloads, cancellationToken: Token);
        var waiting = await UntilAsync(manager, second.Id, JobState.Queued, info => info.Error != null);
        Assert.Equal((WorkFolderErrors.FullKey, "300000", "200000", 1),
            (waiting.Error!.Key, waiting.Error.Arguments["needed"], waiting.Error.Arguments["available"], _ytDlp.Stopped));

        _ytDlp.Hold.SetResult();
        await UntilAsync(manager, first.Id, JobState.Completed);
        await UntilAsync(manager, second.Id, JobState.Completed);
        Assert.Equal(2, NamesIn(DownloadsFolder).Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_video_larger_than_the_work_folder_is_passed_over_saying_so(bool playlist)
    {
        const string reason = "Not enough space in the work folder: 2 MB needed, 1 MB at most";
        _ytDlp.Playlist = playlist ? ["One", "Two", "Three"] : null;
        _ytDlp.Needs = place => place == (playlist ? 1 : 0) ? 2_000_000 : 300_000;
        await using var manager = await ManagerAsync(limit: 1_000_000);

        var job = await manager.AddAsync(playlist ? new Uri("https://www.youtube.com/playlist?list=PL1") : Clip, Downloads, cancellationToken: Token);
        var failed = await UntilAsync(manager, job.Id, JobState.Failed);

        var error = failed.Error!;
        Assert.Equal((TransferErrorKind.InsufficientStorage, false), (error.Kind, error.IsTransient));
        if (playlist)
        {
            Assert.Equal(("errors.missing", "1", "3", reason), (error.Key, error.Arguments["count"], error.Arguments["total"], error.Arguments["reason"]));
            Assert.Equal(["One [v0].mp4", "Three [v2].mp4"], NamesIn(Path.Combine(DownloadsFolder, FakeYtDlp.PlaylistTitle)));
            Assert.Equal(["One [v0].mp4", "Three [v2].mp4"], failed.Progress.Files.Select(file => file.Name));
        }
        else
        {
            Assert.Equal((WorkFolderErrors.TooLargeKey, reason, "2000000", "1000000"), (error.Key, error.Message, error.Arguments["needed"], error.Arguments["most"]));
            Assert.Empty(NamesIn(DownloadsFolder));
        }
    }

    // Has the server take no more than a file's content, until it's set
    private ManualResetEventSlim HoldSaving()
    {
        var saves = new ManualResetEventSlim();
        _server.Asked = (what, _) =>
        {
            if (what == "complete")
            {
                saves.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
            }
        };
        return saves;
    }

    [Fact]
    public async Task While_its_saved_and_read_back_it_says_how_far()
    {
        var states = new States();
        await using var manager = await ManagerAsync(check: true, observer: states);
        // Slowly enough that yt-dlp has long ended
        var job = await manager.AddAsync(Clip, new Uri("location://cloud/"), limits: new JobLimits { MaxBytesPerSecond = 200_000 }, cancellationToken: Token);
        await UntilAsync(manager, job.Id, JobState.Completed);

        // Observers hear of a state only after the job has it
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Token);
        patience.CancelAfter(TimeSpan.FromSeconds(10));
        while (!states.Seen.Contains(JobState.Completed))
        {
            await Task.Delay(10, patience.Token);
        }
        Assert.Equal([JobState.Transferring, JobState.Saving, JobState.Checking, JobState.Finishing, JobState.Completed], states.Seen);
    }

    private sealed class States : IJobObserver
    {
        public ConcurrentQueue<JobState> Seen { get; } = new();

        public Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
        {
            if (jobEvent.Kind is JobEventKind.StateChanged or JobEventKind.Completed)
            {
                Seen.Enqueue(jobEvent.Job.State);
            }
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_video_is_uploaded_to_a_link()
    {
        await using var manager = await ManagerAsync();
        var link = new Uri("https://files.test/in/clip.mp4?key=1");

        var job = await manager.AddAsync(Clip, link, cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        var (to, upload) = Assert.Single(_links.Uploads);
        Assert.Equal((link, "clip.mp4"), (to, Assert.Single(done.Progress.Files).Name));
        Assert.Equal(_ytDlp.Content, upload.Session.Data);
        Assert.False(Directory.Exists(Path.Combine(Work, job.Id)));
    }

    [Fact]
    public async Task A_link_to_a_playlist_itself_goes_into_a_folder_of_its_name_without_being_told()
    {
        _ytDlp.Playlist = ["One", "Two"];
        await using var manager = await ManagerAsync();

        var job = await manager.AddAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), Downloads, cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.Equal([$"{FakeYtDlp.PlaylistTitle}/One [v0].mp4", $"{FakeYtDlp.PlaylistTitle}/Two [v1].mp4"], done.Progress.Files.Select(file => file.Path));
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
    public async Task Asked_about_a_playlists_quality_it_offers_any_as_its_videos_arent_looked_at()
    {
        _settings[YtDlpPlugin.QualitySetting] = VideoQuality.Ask;
        _ytDlp.Playlist = ["One", "Two"];
        await using var manager = await ManagerAsync();
        var playlist = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            [YtDlpEngine.EngineName] = new Dictionary<string, string> { [YtDlpEngine.PlaylistSetting] = "true" }
        };
        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: playlist, cancellationToken: Token);

        await Wait.UntilAsync(() => manager.Prompts.Pending.Count > 0, () => "it asks");
        var prompt = Assert.Single(manager.Prompts.Pending).Request;
        Assert.Equal(FakeYtDlp.PlaylistTitle, prompt.View.Title);
        Assert.Equal(["best", "2160p", "1440p", "1080p", "720p", "480p", "audio"], Assert.Single(Assert.IsType<FieldsBlock>(prompt.View.Blocks[0]).Fields).Choices);
        Assert.Equal("1:100", FakeYtDlp.ValueOf(Assert.Single(_ytDlp.Calls, call => call.Contains("--dump-single-json")), "--playlist-items"));
        manager.Prompts.Respond(manager.Prompts.Pending[0].Id, Download("480p"));

        var done = await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(2, done.Progress.Files.Count);
        Assert.Equal(new DownloadChoices("480p").Format, FakeYtDlp.ValueOf(Assert.Single(_ytDlp.Downloads), "-f"));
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

    [Theory]
    [InlineData("downloads")]
    [InlineData("cloud")]
    public async Task Files_the_user_moved_are_shown_and_deleted_where_they_are_also_after_a_restart(string location)
    {
        var folder = location == "cloud" ? CloudFolder : DownloadsFolder;
        const string Name = "A clip [abc123].mp4";
        async Task MoveAsync(JobManager manager, string from, string to) => await manager.MoveFilesAsync(new ItemMove(location, from, to), deleting: false, () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, to))!);
            Directory.Move(Path.Combine(folder, from), Path.Combine(folder, to));
            return Task.FromResult((true, to));
        }, Token);
        string id;
        await using (var manager = await ManagerAsync())
        {
            id = (await manager.AddAsync(Clip, new Uri($"location://{location}/new/"), cancellationToken: Token)).Id;
            await UntilAsync(manager, id, JobState.Completed);
            await MoveAsync(manager, "new", "films/2026");
            Assert.Equal(new Uri($"location://{location}/films/2026/"), manager.Find(id)!.Destination);
            Assert.Equal(Path.Combine(folder, "films", "2026", Name), manager.Find(id)!.Progress.Files[0].Location);
        }

        await using (var manager = await ManagerAsync())
        {
            await MoveAsync(manager, "films/2026/" + Name, "kept.mp4");
            Assert.Equal(Path.Combine(folder, "kept.mp4"), manager.Find(id)!.Progress.Files[0].Location);
            await manager.RemoveAsync(id, deleteData: true, Token);
        }
        Assert.Empty(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task What_a_transfer_chooses_of_a_video_is_what_yt_dlp_is_told()
    {
        await using var manager = await ManagerAsync();
        var own = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            [YtDlpEngine.EngineName] = new Dictionary<string, string>
            {
                [YtDlpEngine.QualitySetting] = VideoQuality.Formats,
                [YtDlpEngine.VideoFormatSetting] = "137",
                [YtDlpEngine.AudioFormatSetting] = "140",
                [YtDlpEngine.ContainerSetting] = "mkv",
                [YtDlpEngine.SubtitlesSetting] = "de,en"
            }
        };

        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: own, cancellationToken: Token);
        await UntilAsync(manager, job.Id, JobState.Completed);

        var arguments = Assert.Single(_ytDlp.Downloads);
        Assert.Equal("bv*[format_id=137]+ba[format_id=140]", FakeYtDlp.ValueOf(arguments, "-f"));
        Assert.Equal("mkv", FakeYtDlp.ValueOf(arguments, "--remux-video"));
        Assert.Equal("de,en", FakeYtDlp.ValueOf(arguments, "--sub-langs"));
    }

    [Fact]
    public async Task A_choice_yt_dlp_would_take_for_an_expression_fails_the_transfer_before_it_runs()
    {
        await using var manager = await ManagerAsync();
        var own = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            [YtDlpEngine.EngineName] = new Dictionary<string, string> { [YtDlpEngine.SubtitlesSetting] = "all,.*" }
        };

        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: own, cancellationToken: Token);
        var failed = await UntilAsync(manager, job.Id, JobState.Failed);

        Assert.Equal(("“.*” isn't a valid language code. Example: en", "messages.notALanguage"), (failed.Error!.Message, failed.Error.Key));
        Assert.Empty(_ytDlp.Downloads);
    }

    [Fact]
    public async Task Looking_at_a_link_says_what_the_video_is_and_offers_only_what_it_has()
    {
        var engine = Engine();

        var found = (await engine.InspectAsync(Clip, new Dictionary<string, string>(), Token))!;

        Assert.Equal("A clip", found.Title);
        // The smallest picture that's wide enough, which Naqel gets
        Assert.Equal(("image/jpeg", "/medium.jpg"), (found.ImageType, System.Text.Encoding.UTF8.GetString(found.Image.Span)));
        Assert.Equal([EngineFact.NumberOf("duration", "Duration", FactKind.Duration, 100), EngineFact.TextOf("channel", "Channel", "A channel")], found.Facts);
        Assert.Equal(["preset", "audioLanguage", "options"], found.RefreshOn);
        Assert.Equal(["preset", "quality", "videoFormat", "audioFormat", "container", "audioFile", "subtitles"], MainOf(found));
        // Behind those, what most leave as it is; the fake's site isn't YouTube, and its video has no chapters
        Assert.Equal(["from", "to", "codec", "name", "sdr", "cover", "details", "beside", "options"], Fields(found).Where(setting => setting.Advanced).Select(setting => setting.Key));
        Assert.All(Fields(found), setting => Assert.Contains(engine.JobSettings, own => own.Key == setting.Key));

        // Each height once, with how big it is with the best sound, unless it has its own, and how fast where it's fast
        var quality = Field(found, "quality");
        Assert.Equal(["best", "1080p", "720p", "360p", "audio", "formats"], quality.Choices);
        Assert.Equal("best", quality.Default);
        Assert.Equal(["60 fps", "52000000"], quality.ChoiceFacts["1080p"].Select(Said));
        Assert.Equal(["12000000"], quality.ChoiceFacts["720p"].Select(Said));
        Assert.Equal(["5000000"], quality.ChoiceFacts["360p"].Select(Said));
        Assert.Equal(["2000000"], quality.ChoiceFacts["audio"].Select(Said));
        Assert.False(quality.ChoiceFacts.ContainsKey("best"));

        // Every format by its id, best first, but for storyboards and ids that aren't plain
        var video = Field(found, "videoFormat");
        Assert.Equal(["303", "137", "136", "18"], video.Choices);
        Assert.Equal(("303", "1080p · webm · vp9 · 303", "360p · mp4 · avc1+mp4a · 18"), (video.Default, video.ChoiceTitles["303"], video.ChoiceTitles["18"]));
        Assert.Equal(["formats"], video.VisibleWhen!.Values);
        var audio = Field(found, "audioFormat");
        Assert.Equal(["251", "140"], audio.Choices);
        Assert.Equal(("251", "m4a · mp4a · 130 kbps · en · 140"), (audio.Default, audio.ChoiceTitles["140"]));
        Assert.Equal(["formats", "audio"], audio.VisibleWhen!.Values);

        Assert.Equal(["auto", "mp4", "mkv", "webm"], Field(found, "container").Choices);
        Assert.Equal(["best", "1080p", "720p", "360p", "formats"], Field(found, "container").VisibleWhen!.Values);
        Assert.Equal(["audio"], Field(found, "audioFile").VisibleWhen!.Values);
        // Its subtitles, by their languages' own names, and the one made from the sound; no chat, translation or expression
        var subtitles = Field(found, "subtitles");
        Assert.True(subtitles.Multiple);
        Assert.Equal(["de", "en", "en-orig", "x-house"], subtitles.Choices);
        Assert.Equal(["Deutsch", "English", "English (Original)", "House style"], subtitles.Choices.Select(choice => subtitles.ChoiceTitles[choice]));

        // Nothing was downloaded
        Assert.Empty(_ytDlp.Downloads);
        Assert.False(Directory.Exists(Work));
    }

    [Theory]
    [InlineData("720p", "720p")]
    [InlineData("2160p", "1080p")]
    [InlineData("480p", "360p")]
    [InlineData("audio", "audio")]
    [InlineData("ask", "best")]
    public async Task The_quality_starts_from_the_settings_or_the_nearest_the_video_has(string setting, string quality)
    {
        _settings[YtDlpPlugin.QualitySetting] = setting;

        var found = await Engine().InspectAsync(Clip, new Dictionary<string, string>(), Token);

        Assert.Equal(quality, Field(found, "quality").Default);
    }

    [Fact]
    public async Task A_setting_lower_than_anything_the_video_has_starts_from_its_smallest()
    {
        _settings[YtDlpPlugin.QualitySetting] = "480p";
        _ytDlp.Video = """{"title": "TITLE", "formats": [{"format_id": "1", "ext": "mp4", "vcodec": "avc1", "acodec": "aac", "height": 720}, {"format_id": "2", "ext": "mp4", "vcodec": "avc1", "acodec": "aac", "height": 1080}]}""";

        var found = await Engine().InspectAsync(Clip, new Dictionary<string, string>(), Token);

        Assert.Equal("720p", Field(found, "quality").Default);
        // With no sound apart, no subtitles and nothing in WebM, none of them is offered
        Assert.Equal(["preset", "quality", "videoFormat", "container", "audioFile"], MainOf(found));
        Assert.Equal(["auto", "mp4", "mkv"], Field(found, "container").Choices);
        Assert.Null(found!.ImageType);
    }

    [Fact]
    public async Task Only_sound_offers_only_sound()
    {
        _ytDlp.Video = """{"title": "TITLE", "formats": [{"format_id": "mp3", "ext": "mp3", "vcodec": "none", "acodec": "mp3"}], "subtitles": {"en": [{"ext": "lrc"}]}}""";

        var found = await Engine().InspectAsync(Clip, new Dictionary<string, string>(), Token);

        Assert.Equal(["preset", "quality", "audioFormat", "audioFile"], MainOf(found));
        Assert.DoesNotContain(Fields(found), setting => setting.Key is "codec" or "sdr");
        Assert.Equal(["audio"], Field(found, "quality").Choices);
        Assert.Equal("audio", Field(found, "quality").Default);
    }

    // What a look at a link offers to fill in
    private static IReadOnlyList<SettingDefinition> Fields(PluginView? view) => Assert.Single(view!.Blocks.OfType<FieldsBlock>()).Fields;

    private static IEnumerable<string> MainOf(PluginView? view) => Fields(view).Where(setting => !setting.Advanced).Select(setting => setting.Key);

    private static SettingDefinition Field(PluginView? view, string key) => Fields(view).Single(setting => setting.Key == key);

    [Fact]
    public async Task A_preset_has_the_form_start_from_what_it_says_without_asking_the_site_again()
    {
        var time = new ManualTime(DateTimeOffset.UnixEpoch);
        var engine = Engine(time);
        _entries.Presets.Add(User("tv", "For the TV", ("quality", "720p"), ("container", "mkv"), ("subtitles", "en, fr"), ("default", "true")));

        var first = await engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);
        var music = await LookAsync("music");
        var archive = await LookAsync("archive");
        var none = await LookAsync("none");

        // Naqel's own by their names, then the user's; one for every transfer is where it starts
        var presets = Field(first, "preset");
        Assert.Equal(["none", "music", "anywhere", "archive", "tv"], presets.Choices);
        Assert.Equal("tv", presets.Default);
        Assert.Equal(["None", "Music", "Maximum compatibility", "Archive", "For the TV"], presets.Choices.Select(choice => presets.ChoiceTitles[choice]));
        Assert.Equal(("720p", "mkv", "en"), (Field(first, "quality").Default, Field(first, "container").Default, Field(first, "subtitles").Default));
        // A preset says whether it's the video or its sound
        Assert.Equal(["best", "1080p", "720p", "360p", "formats"], Field(first, "quality").Choices);
        Assert.Equal(["preset", "quality", "audioFormat", "audioFile"], MainOf(music));
        Assert.Equal(["audio"], Field(music, "quality").Choices);
        // The sound that needn't be converted comes first
        Assert.Equal(("music", "audio", "m4a", "140"), (Field(music, "preset").Default, Field(music, "quality").Default, Field(music, "audioFile").Default, Field(music, "audioFormat").Default));
        Assert.Equal(("best", "mkv", "de,en,x-house"), (Field(archive, "quality").Default, Field(archive, "container").Default, Field(archive, "subtitles").Default));
        Assert.Equal(("none", "best", "auto", null), (Field(none, "preset").Default, Field(none, "quality").Default, Field(none, "container").Default, Field(none, "subtitles").Default));
        Assert.Contains("audio", Field(none, "quality").Choices);
        Assert.Equal(first!.Image.ToArray(), music!.Image.ToArray());
        Assert.Equal(1, _ytDlp.Calls.Count(call => call.Contains("--dump-single-json")));

        // Not for long, and not where it's looked at afresh
        time.Now += TimeSpan.FromMinutes(6);
        await LookAsync("music");
        await engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);
        Assert.Equal(3, _ytDlp.Calls.Count(call => call.Contains("--dump-single-json")));
        await Assert.ThrowsAsync<ArgumentException>(() => LookAsync("gone"));

        Task<PluginView?> LookAsync(string preset) => engine.InspectAsync(Clip, new Dictionary<string, string> { ["preset"] = preset }, Token);
    }

    [Fact]
    public async Task A_transfer_is_downloaded_and_named_as_its_preset_says_and_as_it_chooses_itself()
    {
        _entries.Presets.Add(User("own", "Mine", ("quality", "720p"), ("container", "mkv"), ("subtitles", "de"), ("cover", "true"), ("name", "{channel}/{date} {title}")));
        await using var manager = await ManagerAsync();

        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("preset", "own"), ("container", "mp4")), cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        var arguments = Assert.Single(_ytDlp.Downloads);
        Assert.StartsWith("bv*[height<=720]", FakeYtDlp.ValueOf(arguments, "-f"), StringComparison.Ordinal);
        Assert.Equal(("mp4", "de(-.*)?"), (FakeYtDlp.ValueOf(arguments, "--remux-video"), FakeYtDlp.ValueOf(arguments, "--sub-langs")));
        Assert.Contains("--embed-thumbnail", arguments);
        var saved = Path.Combine(DownloadsFolder, "A channel", "2024-01-31 A clip.mp4");
        Assert.True(File.Exists(saved));
        Assert.Equal(("A channel/2024-01-31 A clip.mp4", saved), (Assert.Single(done.Progress.Files).Path, done.Progress.Files[0].Location));

        // Removed with it, the folder made for it goes too
        await manager.RemoveAsync(job.Id, deleteData: true, Token);
        Assert.Empty(Directory.GetFileSystemEntries(DownloadsFolder));
    }

    [Fact]
    public async Task A_video_the_rules_place_goes_into_a_folder_of_its_channel_without_asking_the_site_again()
    {
        var rules = new ByChannel();
        await using var manager = await ManagerAsync(placement: rules);

        var job = await manager.AddAsync(Clip, Downloads, data: new Dictionary<string, string> { [JobData.ByRules] = "true" }, cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.Equal(["A channel/A clip [abc123].mp4"], Saved());
        Assert.Equal(new Uri("location://downloads/A%20channel/"), done.Destination);
        Assert.EndsWith(".mp4", Assert.Single(Assert.Single(rules.Asked).Files).Name, StringComparison.Ordinal);
        Assert.Single(_ytDlp.Downloads);
        await manager.RemoveAsync(job.Id, deleteData: true, Token);
        Assert.Empty(Saved());
    }

    // The rules, with one that says videos go into a folder of their channel
    private sealed class ByChannel : IJobPlacement
    {
        public List<JobContent> Asked { get; } = [];

        public Uri? Place(JobInfo job, ITransferEngine engine, JobContent content)
        {
            Asked.Add(content);
            return new Uri(job.Destination, Uri.EscapeDataString(content.Values["channel"]) + "/");
        }
    }

    [Fact]
    public async Task A_playlists_videos_are_named_by_its_preset_in_the_playlists_folder_one_of_the_same_name_beside_the_other()
    {
        _entries.Presets.Add(User("own", "Mine", ("name", "{number} - {title}")));
        _entries.Presets.Add(User("same", "Same", ("name", "{title}")));
        _ytDlp.Playlist = ["One", "Two", "Two"];
        await using var manager = await ManagerAsync();

        await UntilAsync(manager, (await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("preset", "own"), ("playlist", "true")), cancellationToken: Token)).Id, JobState.Completed);
        Assert.Equal(["01 - One.mp4", "02 - Two.mp4", "03 - Two.mp4"], Names());
        Directory.Delete(Path.Combine(DownloadsFolder, FakeYtDlp.PlaylistTitle), recursive: true);

        await UntilAsync(manager, (await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("preset", "same"), ("playlist", "true")), cancellationToken: Token)).Id, JobState.Completed);
        Assert.Equal(["One.mp4", "Two (1).mp4", "Two.mp4"], Names());

        string[] Names() => [.. Directory.GetFiles(Path.Combine(DownloadsFolder, FakeYtDlp.PlaylistTitle)).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public async Task A_transfer_goes_on_with_the_preset_it_started_with()
    {
        _entries.Presets.Add(User("own", "Mine", ("quality", "720p"), ("name", "{title}")));
        _ytDlp.Hold = new TaskCompletionSource();
        await using var manager = await ManagerAsync();
        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("preset", "own")), cancellationToken: Token);
        await _ytDlp.Halfway.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        await manager.PauseAsync(job.Id, Token);

        _entries.Presets.Clear();
        _ytDlp.Hold = null;
        await manager.ResumeAsync(job.Id, Token);
        await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.All(_ytDlp.Downloads, arguments => Assert.Contains("[height<=720]", FakeYtDlp.ValueOf(arguments, "-f"), StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(DownloadsFolder, "A clip.mp4")));
        // Another can't be added with it any more
        Assert.NotNull(manager.Resolvers.All[0].ValidateSettings(new Dictionary<string, string> { ["preset"] = "own" }));
    }

    [Fact]
    public async Task One_whose_preset_is_gone_before_it_starts_fails_saying_so_and_the_users_default_is_for_those_that_choose_none()
    {
        _entries.Presets.Add(User("own", "Mine", ("quality", "audio"), ("default", "true")));
        await using var manager = await ManagerAsync();
        await UntilAsync(manager, (await manager.AddAsync(Clip, Downloads, cancellationToken: Token)).Id, JobState.Completed);
        await UntilAsync(manager, (await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("preset", "none")), cancellationToken: Token)).Id, JobState.Completed);
        Assert.Equal(["ba/b", "bv*+ba/b"], _ytDlp.Downloads.Select(arguments => FakeYtDlp.ValueOf(arguments, "-f")));

        // Chosen, then removed while it waits for yt-dlp
        _ytDlp.Hold = new TaskCompletionSource();
        _entries.Vanishing = "own";
        var gone = await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("preset", "own")), cancellationToken: Token);
        var failed = await UntilAsync(manager, gone.Id, JobState.Failed);
        Assert.Equal(("messages.noPreset", "The preset no longer exists"), (failed.Error!.Key, failed.Error.Message));
    }

    [Fact]
    public async Task A_part_of_a_video_is_cut_out_and_a_time_that_isnt_one_fails_saying_so()
    {
        await using var manager = await ManagerAsync();
        _ytDlp.Hold = new TaskCompletionSource();
        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("from", "1:30"), ("to", "1:02:03.5")), cancellationToken: Token);
        await _ytDlp.Halfway.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        // yt-dlp says how big all of it is
        await Wait.UntilAsync(() => manager.Find(job.Id)!.Progress.Transferred > 1024, () => "it's halfway");
        Assert.Null(manager.Find(job.Id)!.Progress.Total);
        _ytDlp.Hold.SetResult();
        await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal("*90-3723.5", FakeYtDlp.ValueOf(Assert.Single(_ytDlp.Downloads), "--download-sections"));

        var wrong = await UntilAsync(manager, (await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("from", "soon")), cancellationToken: Token)).Id, JobState.Failed);
        Assert.Equal(("messages.notATime", "soon", "“soon” isn't a valid time. Example: 1:30"), (wrong.Error!.Key, wrong.Error.Arguments["time"], wrong.Error.Message));
    }

    [Fact]
    public async Task The_plugins_settings_are_for_a_transfer_without_a_preset_which_can_say_otherwise()
    {
        foreach (var (key, value) in new[] { ("codec", "av01"), ("container", "mkv"), ("subtitles", "de"), ("cover", "true"), ("details", "true"), ("name", "{title}"), ("options", "--proxy http://proxy.test --retries 3"), ("audioLanguage", "de") })
        {
            _settings[key] = value;
        }
        await using var manager = await ManagerAsync();
        var form = (await _engines[0].InspectAsync(Clip, new Dictionary<string, string>(), Token))!;
        Assert.Equal(("mkv", "de", "av01", "true", "{title}", "--proxy http://proxy.test --retries 3"),
            (Field(form, "container").Default, Field(form, "subtitles").Default, Field(form, "codec").Default, Field(form, "cover").Default, Field(form, "name").Default, Field(form, "options").Default));

        // As they are, changed by the transfer, and with a preset, which leaves open only the language and the options
        await DownloadAsync();
        await DownloadAsync(("codec", "vp9"), ("cover", "false"), ("name", "{id}"), ("options", ""));
        await DownloadAsync(("preset", "music"));

        var (plain, own, music) = (_ytDlp.Downloads[0], _ytDlp.Downloads[1], _ytDlp.Downloads[2]);
        Assert.Equal(("vcodec:av01", "mkv"), (FakeYtDlp.ValueOf(plain, "-S"), FakeYtDlp.ValueOf(plain, "--remux-video")));
        Assert.StartsWith("bv*+ba[language~='^de(-|$)']/bv*+ba", FakeYtDlp.ValueOf(plain, "-f"), StringComparison.Ordinal);
        Assert.Subset(plain.ToHashSet(), new HashSet<string> { "--embed-thumbnail", "--embed-metadata", "--proxy=http://proxy.test", "--retries=3" });
        Assert.Equal("vcodec:vp9", FakeYtDlp.ValueOf(own, "-S"));
        Assert.DoesNotContain("--embed-thumbnail", own);
        Assert.Contains("--embed-metadata", own);
        Assert.DoesNotContain(own, argument => argument.StartsWith("--proxy", StringComparison.Ordinal));
        Assert.DoesNotContain("-S", music);
        Assert.Contains("--proxy=http://proxy.test", music);
        Assert.Contains("[language~='^de(-|$)']", FakeYtDlp.ValueOf(music, "-f"), StringComparison.Ordinal);
        Assert.Equal(["A clip.m4a", "A clip.mp4", "abc123.mp4"], Saved());

        async Task DownloadAsync(params (string, string)[] settings) =>
            await UntilAsync(manager, (await manager.AddAsync(Clip, Downloads, resolverSettings: Own(settings), cancellationToken: Token)).Id, JobState.Completed);
    }

    [Fact]
    public async Task Options_that_reach_a_site_are_for_its_look_too_and_those_left_out_are_named()
    {
        await using var manager = await ManagerAsync();
        var engine = _engines[0];
        await engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);

        var view = (await engine.InspectAsync(Clip, new Dictionary<string, string> { ["options"] = "--proxy http://proxy.test --exec 'rm -rf /' --retries 9 -o /etc/passwd" }, Token))!;

        // Looked at anew, as the site may say something else through it
        Assert.Equal(2, _ytDlp.Calls.Count(call => call.Contains("--dump-single-json")));
        var look = _ytDlp.Calls[^1];
        Assert.Contains("--proxy=http://proxy.test", look);
        Assert.DoesNotContain(look, argument => argument.StartsWith("--retries", StringComparison.Ordinal) || argument.Contains("rm -rf", StringComparison.Ordinal) || argument.Contains("passwd", StringComparison.Ordinal));
        var notice = Assert.Single(view.Blocks.OfType<NoticeBlock>());
        Assert.Equal((NoticeTone.Warning, "--exec: can run other programs. -o: can access other files."), (notice.Tone, notice.Text));

        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("options", "--exec 'rm -rf /' --retries 9")), cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);
        var arguments = Assert.Single(_ytDlp.Downloads);
        Assert.Contains("--retries=9", arguments);
        Assert.DoesNotContain(arguments, argument => argument.Contains("exec", StringComparison.Ordinal));
        Assert.Equal("--exec", Assert.Single(done.Progress.Facts, fact => fact.Key == "leftOut").Text);
    }

    [Fact]
    public async Task What_is_kept_beside_a_video_is_saved_and_removed_with_it_and_only_what_was_asked_for()
    {
        await using var manager = await ManagerAsync();
        // Subtitles put into the file are left behind by yt-dlp all the same
        var embedded = await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("subtitles", "de"), ("beside", "info"), ("name", "{channel}/{title}")), cancellationToken: Token);
        await UntilAsync(manager, embedded.Id, JobState.Completed);
        Assert.Equal(["A channel/A clip.info.json", "A channel/A clip.mp4"], Saved());
        await manager.RemoveAsync(embedded.Id, deleteData: true, Token);
        Assert.Empty(Saved());

        var beside = await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("beside", "subtitles,thumbnail,description")), cancellationToken: Token);
        var done = await UntilAsync(manager, beside.Id, JobState.Completed);
        Assert.Equal(["A clip [abc123].de.vtt", "A clip [abc123].description", "A clip [abc123].jpg", "A clip [abc123].mp4"], Saved());
        Assert.Equal(4, done.Progress.Files.Count);
        await manager.RemoveAsync(beside.Id, deleteData: true, Token);

        // Through yt-dlp's own options too; and named as the destination names the video
        var named = await manager.AddAsync(Clip, new Uri("location://downloads/mine.mkv"), resolverSettings: Own(("options", "--write-info-json")), cancellationToken: Token);
        await UntilAsync(manager, named.Id, JobState.Completed);
        Assert.Equal(["mine.info.json", "mine.mkv"], Saved());
    }

    [Fact]
    public async Task A_file_for_each_chapter_is_instead_of_the_video_in_a_folder_of_its_name()
    {
        await using var manager = await ManagerAsync();
        _ytDlp.Chapters = ["001 Intro", "002 Song"];
        await UntilAsync(manager, (await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("split", "true"), ("name", "{title}")), cancellationToken: Token)).Id, JobState.Completed);
        Assert.Equal(["A clip/001 Intro.mp4", "A clip/002 Song.mp4"], Saved());
        Directory.Delete(Path.Combine(DownloadsFolder, "A clip"), recursive: true);

        // One without chapters is saved whole
        _ytDlp.Chapters = [];
        await UntilAsync(manager, (await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("split", "true")), cancellationToken: Token)).Id, JobState.Completed);
        Assert.Equal(["A clip [abc123].mp4"], Saved());
    }

    [Fact]
    public async Task A_playlists_missing_videos_are_counted_without_what_is_beside_the_others()
    {
        await using var manager = await ManagerAsync();
        _ytDlp.Playlist = ["One", "Two", "Three"];
        _ytDlp.Broken[1] = "Video unavailable";
        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("playlist", "true"), ("beside", "info,thumbnail")), cancellationToken: Token);
        var failed = await UntilAsync(manager, job.Id, JobState.Failed);
        Assert.Equal(("1", "3"), (failed.Error!.Arguments["count"], failed.Error.Arguments["total"]));

        _ytDlp.Broken.Clear();
        await manager.ResumeAsync(job.Id, Token);
        await UntilAsync(manager, job.Id, JobState.Completed);
        Assert.Equal(["fake v0", "fake v2"], _ytDlp.Archives[^1]);
        Assert.Equal(9, Saved().Length);
    }

    [Theory]
    [InlineData(101, true)]
    [InlineData(1, false)]
    public async Task Having_enough_isnt_failing(int exitCode, bool completes)
    {
        await using var manager = await ManagerAsync();
        _ytDlp.ExitCode = exitCode;
        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("options", "--max-downloads 1")), cancellationToken: Token);
        await UntilAsync(manager, job.Id, completes ? JobState.Completed : JobState.Failed);
    }

    [Fact]
    public async Task A_file_yt_dlp_names_outside_its_folder_is_never_taken()
    {
        await using var manager = await ManagerAsync();
        var secret = Path.Combine(_temp, "naqel.db");
        await File.WriteAllTextAsync(secret, "secret", Token);
        _ytDlp.Says = secret;

        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: Own(("options", "--parse-metadata 'title:%(filepath)s'")), cancellationToken: Token);
        await UntilAsync(manager, job.Id, JobState.Failed);

        Assert.True(File.Exists(secret));
        Assert.Empty(Saved());
    }

    [Fact]
    public async Task A_video_with_its_sound_in_several_languages_offers_them_and_youtubes_what_its_viewers_reported()
    {
        _settings["audioLanguage"] = "de";
        _ytDlp.Video = """
            {"title": "TITLE", "extractor_key": "Youtube", "chapters": [{"title": "One"}], "formats": [
             {"format_id": "1", "ext": "mp4", "vcodec": "avc1", "acodec": "none", "height": 720},
             {"format_id": "2", "ext": "m4a", "vcodec": "none", "acodec": "mp4a", "language": "de-DE"},
             {"format_id": "3", "ext": "webm", "vcodec": "none", "acodec": "opus", "language": "en"}]}
            """;
        var engine = Engine();

        var found = await engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);

        var language = Field(found, "audioLanguage");
        Assert.Equal(["any", "de-DE", "en"], language.Choices);
        Assert.Equal(("de-DE", "Default", "Deutsch (Deutschland)", "English"), (language.Default, language.ChoiceTitles["any"], language.ChoiceTitles["de-DE"], language.ChoiceTitles["en"]));
        // Its own sound first, though the other is better
        Assert.Equal(["2", "3"], Field(found, "audioFormat").Choices);
        Assert.Subset(Fields(found).Select(setting => setting.Key).ToHashSet(), new HashSet<string> { "chapters", "split", "segments", "segmentKinds" });
        Assert.Equal(["mark", "remove"], Field(found, "segmentKinds").VisibleWhen!.Values);
    }

    [Fact]
    public async Task Options_can_be_tried_without_downloading_anything()
    {
        await using var engine = Engine();

        Assert.Equal("The options are valid.", await engine.TryOptionsAsync("--retries 3", Token));
        Assert.Equal("The options are valid. Ignored: -P: can access other files.", await engine.TryOptionsAsync("--retries 3 -P /etc", Token));
        Assert.Equal(["--ignore-config", "--simulate", "--retries=3", "--", "naqel:nothing"], _ytDlp.Calls[^1].Where((argument, i) => i is 0 or > 2));
        Assert.Equal("No valid options.", await engine.TryOptionsAsync(" ", Token));

        _ytDlp.WrongOption = "invalid retry count: \"many\"";
        var wrong = await Assert.ThrowsAsync<TransferException>(() => engine.TryOptionsAsync("--retries many", Token));
        Assert.Equal("invalid retry count: \"many\"", wrong.Message);
    }

    // What's in the downloads, by their paths there
    private string[] Saved() => [.. Directory.GetFiles(DownloadsFolder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(DownloadsFolder, file).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    private static PluginEntry User(string id, string name, params (string Key, string Value)[] values) =>
        new(id, name, values.ToDictionary(value => value.Key, value => value.Value));

    private static Dictionary<string, IReadOnlyDictionary<string, string>> Own(params (string Key, string Value)[] settings) =>
        new() { [YtDlpEngine.EngineName] = settings.ToDictionary(setting => setting.Key, setting => setting.Value) };

    [Fact]
    public async Task A_video_in_a_playlist_offers_all_of_it_and_is_looked_at_again_once_thats_chosen()
    {
        _ytDlp.Playlist = ["One", "Two"];
        var engine = Engine();

        var video = (await engine.InspectAsync(Clip, new Dictionary<string, string>(), Token))!;
        var playlist = (await engine.InspectAsync(Clip, new Dictionary<string, string> { [YtDlpEngine.PlaylistSetting] = "true" }, Token))!;

        Assert.Equal(("A clip", "false"), (video.Title, Fields(video).Single(setting => setting.Key == YtDlpEngine.PlaylistSetting).Default));
        Assert.Equal(["preset", "audioLanguage", "options", "playlist"], video.RefreshOn);
        // The playlist, whose videos' formats aren't known, as looking at any would ask its site for more
        Assert.Equal((FakeYtDlp.PlaylistTitle, "true"), (playlist.Title, Fields(playlist).Single(setting => setting.Key == YtDlpEngine.PlaylistSetting).Default));
        Assert.Equal(["preset", "audioLanguage", "options", "playlist"], playlist.RefreshOn);
        Assert.Equal([EngineFact.NumberOf("videos", "Videos", FactKind.Count, 2), EngineFact.TextOf("channel", "Channel", "Someone")], playlist.Facts);
        Assert.Equal(["preset", "quality", "container", "audioFile", "languages", "playlist"], MainOf(playlist));
        Assert.Equal(["best", "2160p", "1440p", "1080p", "720p", "480p", "audio"], Field(playlist, "quality").Choices);
        Assert.Equal("Up to 1080p", Field(playlist, "quality").ChoiceTitles["1080p"]);
        Assert.Empty(Field(playlist, "quality").ChoiceFacts);
        // Once each, and no further than what's shown
        Assert.Equal(2, _ytDlp.Calls.Count(call => call.Contains("--dump-single-json")));
        Assert.All(_ytDlp.Calls.Where(call => call.Contains("--dump-single-json")), call => Assert.Equal("1:100", FakeYtDlp.ValueOf(call, "--playlist-items")));
        Assert.Empty(video.Blocks.OfType<ItemsBlock>());
        var videos = Assert.Single(playlist.Blocks.OfType<ItemsBlock>());
        Assert.Equal((YtDlpEngine.VideosSetting, "Videos"), (videos.Key, videos.Title));
        Assert.Equal([("1", "One"), ("2", "Two")], videos.Items.Select(item => (item.Id, item.Title)));
        Assert.Equal(EngineFact.NumberOf("duration", "Duration", FactKind.Duration, 61), Assert.Single(videos.Items[0].Facts));
        Assert.All(videos.Items, item => Assert.True(item.Chosen));
        Assert.Contains(engine.JobSettings, setting => setting.Key == YtDlpEngine.VideosSetting && setting is { Kind: SettingKind.Choice, Multiple: true, Choices.Count: 0 });
    }

    [Fact]
    public async Task Only_the_videos_of_a_playlist_chosen_are_downloaded()
    {
        _ytDlp.Playlist = ["One", "Two", "Three"];
        await using var manager = await ManagerAsync();
        var chosen = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            [YtDlpEngine.EngineName] = new Dictionary<string, string> { [YtDlpEngine.PlaylistSetting] = "true", [YtDlpEngine.VideosSetting] = "1,3" }
        };

        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: chosen, cancellationToken: Token);
        var done = await UntilAsync(manager, job.Id, JobState.Completed);

        Assert.Equal("1,3", FakeYtDlp.ValueOf(Assert.Single(_ytDlp.Downloads), "--playlist-items"));
        Assert.Equal(["One [v0].mp4", "Three [v2].mp4"], done.Progress.Files.Select(file => file.Name));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1,x")]
    [InlineData("2-5")]
    public async Task Videos_that_arent_places_in_the_playlist_fail_the_transfer_before_it_runs(string videos)
    {
        _ytDlp.Playlist = ["One", "Two"];
        await using var manager = await ManagerAsync();
        var chosen = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            [YtDlpEngine.EngineName] = new Dictionary<string, string> { [YtDlpEngine.PlaylistSetting] = "true", [YtDlpEngine.VideosSetting] = videos }
        };

        var job = await manager.AddAsync(Clip, Downloads, resolverSettings: chosen, cancellationToken: Token);
        var failed = await UntilAsync(manager, job.Id, JobState.Failed);

        Assert.Contains("places of videos", failed.Error!.Message, StringComparison.Ordinal);
        Assert.Empty(_ytDlp.Downloads);
    }

    [Fact]
    public async Task A_channels_newest_videos_are_listed_once_and_its_parts_are_chosen_between()
    {
        _ytDlp.Listing = Listing(100, null);
        var engine = Engine();
        var channel = new Uri("https://www.youtube.com/@someone");

        var found = (await engine.InspectAsync(channel, new Dictionary<string, string>(), Token))!;

        // Its videos, not every one of its parts, and no more than are shown
        var look = Assert.Single(_ytDlp.Calls, call => call.Contains("--dump-single-json"));
        Assert.Equal(("https://www.youtube.com/@someone/videos", "1:100"), (look[^1], FakeYtDlp.ValueOf(look, "--playlist-items")));
        Assert.Equal(["preset", "quality", "container", "audioFile", "languages", "tabs", "first", "leaveOut"], MainOf(found));
        Assert.Equal(["videos", "shorts", "live"], Field(found, "tabs").Choices);
        Assert.Equal(("videos", "100"), (Field(found, "tabs").Default, Field(found, "first").Default));
        Assert.Contains(Fields(found), setting => setting is { Key: "since", Advanced: true });
        Assert.Contains("tabs", found.RefreshOn);
        // Each can have a transfer of its own, without what's about the list, of which there may be more
        var block = Assert.Single(found.Blocks.OfType<ItemsBlock>());
        Assert.Equal((true, "playlist,tabs,first,leaveOut,since"), (block.HasMore, string.Join(',', block.ListSettings)));
        Assert.Equal(("https://www.youtube.com/watch?v=v1", "Someone - Videos"), (block.Items[0].Link!.AbsoluteUri, block.Items[0].Folder));
        // One that hasn't begun, or is private, isn't chosen
        var items = block.Items;
        Assert.Equal((100, "2,3"), (items.Count, string.Join(',', items.Where(item => !item.Chosen).Select(item => item.Id))));

        await engine.InspectAsync(channel, new Dictionary<string, string> { ["tabs"] = "shorts" }, Token);
        Assert.Equal("https://www.youtube.com/@someone/shorts", _ytDlp.Calls[^1][^1]);
        // Several have no one list
        var several = await engine.InspectAsync(channel, new Dictionary<string, string> { ["tabs"] = "videos,live" }, Token);
        Assert.Empty(several!.Blocks.OfType<ItemsBlock>());
        Assert.Equal(2, _ytDlp.Calls.Count(call => call.Contains("--dump-single-json")));
    }

    [Theory]
    [InlineData(100, 250, true)]
    [InlineData(100, 100, false)]
    [InlineData(40, 40, false)]
    public async Task A_long_playlist_isnt_downloaded_whole_unless_its_asked_for(int listed, int count, bool longer)
    {
        _ytDlp.Listing = Listing(listed, count);

        var found = await Engine().InspectAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), new Dictionary<string, string>(), Token);

        Assert.Equal(longer ? "100" : null, Fields(found).SingleOrDefault(setting => setting.Key == "first")?.Default);
        Assert.DoesNotContain(Fields(found), setting => setting.Key == "tabs");
        Assert.Contains(Fields(found), setting => setting.Key == "leaveOut");
    }

    [Fact]
    public async Task A_songs_link_starts_with_music_unless_the_user_has_another_for_every_transfer()
    {
        var engine = Engine();
        var song = new Uri("https://music.youtube.com/watch?v=abc123");
        Assert.Equal("music", Field(await engine.InspectAsync(song, new Dictionary<string, string>(), Token), "preset").Default);
        Assert.Equal("none", Field(await engine.InspectAsync(Clip, new Dictionary<string, string>(), Token), "preset").Default);

        _entries.Presets.Add(User("own", "Mine", ("default", "true")));
        Assert.Equal("own", Field(await engine.InspectAsync(song, new Dictionary<string, string>(), Token), "preset").Default);
        // All of its hosts are one site
        Assert.Equal(["youtube.com", "youtube.com", null], new[] { "https://youtu.be/a", "https://music.youtube.com/watch?v=a", "https://vimeo.com/1" }.Select(link => engine.HostOf(new Uri(link))?.Name));
    }

    [Fact]
    public async Task A_playlist_is_downloaded_as_far_as_was_chosen_and_nothing_left_of_it_says_so()
    {
        await using var manager = await ManagerAsync();
        _ytDlp.Playlist = ["One", "Two", "Three"];
        var list = new Uri("https://www.youtube.com/playlist?list=PL1");
        await UntilAsync(manager, (await manager.AddAsync(list, Downloads, resolverSettings: Own(("first", "2"), ("languages", "en, de")), cancellationToken: Token)).Id, JobState.Completed);
        Assert.Equal(["A list/One [v0].mp4", "A list/Two [v1].mp4"], Saved());
        Assert.Equal("en(-.*)?,de(-.*)?", FakeYtDlp.ValueOf(_ytDlp.Downloads[0], "--sub-langs"));
        Assert.Equal("sleep", FakeYtDlp.ValueOf(_ytDlp.Downloads[0], "--preset-alias"));

        _settings[YtDlpPlugin.EasySetting] = "false";
        _ytDlp.Playlist = [];
        var none = await UntilAsync(manager, (await manager.AddAsync(list, Downloads, resolverSettings: Own(("since", "2099-01-01")), cancellationToken: Token)).Id, JobState.Failed);
        Assert.Equal(("messages.noneLeft", "No videos match the selection"), (none.Error!.Key, none.Error.Message));
        Assert.DoesNotContain("--preset-alias", _ytDlp.Downloads[1]);
    }

    [Fact]
    public async Task A_playlists_videos_have_transfers_of_their_own_only_where_each_has_a_link_to_it()
    {
        // One on another site, one with what only yt-dlp reads in its link, and one that's described already, on the same page
        _ytDlp.Listing = """
            {"_type": "playlist", "title": "A/B: \"C\"?", "entries": [
              {"_type": "url_transparent", "id": "75206121", "url": "https://soundcloud.com/someone/a-song"},
              {"_type": "url", "title": "Two", "url": "https://example.test/2#__youtubedl_smuggle=%7B%7D"},
              {"title": "Three", "id": "3", "webpage_url": "https://example.test/page", "url": "https://cdn.example.test/3.mp4"}]}
            """;

        var block = Assert.Single((await Engine().InspectAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), new Dictionary<string, string>(), Token))!.Blocks.OfType<ItemsBlock>());

        Assert.Equal(["https://soundcloud.com/someone/a-song", null, null], block.Items.Select(item => item.Link?.AbsoluteUri));
        // SoundCloud's list has no titles, but its links say more than an id
        Assert.Equal(["a-song", "Two", "Three"], block.Items.Select(item => item.Title));
        // Named as yt-dlp names the playlist's folder, with look-alikes of what a disk can't have
        Assert.All(block.Items, item => Assert.Equal("A\u29F8B\uFF1A \uFF02C\uFF02\uFF1F", item.Folder));
        Assert.False(block.HasMore);
    }

    [Theory]
    // As the real yt-dlp names them
    [InlineData("A/B: \"C\"? <d>|e* f\\g.", "A\u29F8B\uFF1A \uFF02C\uFF02\uFF1F \uFF1Cd\uFF1E\uFF5Ce\uFF0A f\u29F9g#")]
    [InlineData("Ends with dots...", "Ends with dots..#")]
    [InlineData("..", ".#")]
    [InlineData("It's 100% & more", "It's 100% & more")]
    [InlineData(null, "")]
    public void A_playlists_folder_is_named_as_yt_dlp_names_it(string? title, string folder)
    {
        Assert.Equal(folder, VideoName.FolderOf(title));
        Assert.True(RelativePath.IsValid(folder));
    }

    [Fact]
    public async Task Many_transfers_from_YouTube_in_a_short_while_pause_as_a_playlist_does()
    {
        await using var manager = await ManagerAsync();
        for (var i = 0; i <= YtDlpEngine.AskedAtOnce; i++)
        {
            await UntilAsync(manager, (await manager.AddAsync(Clip, Downloads, cancellationToken: Token)).Id, JobState.Completed);
        }
        Assert.Equal([false, false, false, false, false, true], _ytDlp.Downloads.Select(call => call.Contains("--preset-alias")));

        // Those of a while ago don't count
        var time = new ManualTime(DateTimeOffset.UnixEpoch);
        var engine = Engine(time);
        Assert.Equal([false, false, false, false, false, true, true], Enumerable.Range(0, YtDlpEngine.AskedAtOnce + 2).Select(_ => engine.IsOneOfMany()));
        time.Now += TimeSpan.FromMinutes(11);
        Assert.False(engine.IsOneOfMany());
    }

    // A quick list as YouTube's playlists and channels have it, its second not begun yet and its third private
    private static string Listing(int listed, int? count) => System.Text.Json.JsonSerializer.Serialize(new
    {
        _type = "playlist",
        extractor_key = "YoutubeTab",
        id = "UC1",
        title = "Someone - Videos",
        channel = "Someone",
        playlist_count = count,
        entries = Enumerable.Range(1, listed).Select(i => new
        {
            _type = "url",
            ie_key = "Youtube",
            id = $"v{i}",
            url = $"https://www.youtube.com/watch?v=v{i}",
            title = i == 3 ? "[Private video]" : $"Video {i}",
            duration = i == 2 ? (int?)null : 60 + i,
            live_status = i == 2 ? "is_upcoming" : null
        })
    });

    [Fact]
    public async Task A_link_to_a_playlist_itself_has_nothing_to_choose_between()
    {
        _ytDlp.Playlist = ["One", "Two"];

        var found = (await Engine().InspectAsync(new Uri("https://www.youtube.com/playlist?list=PL1"), new Dictionary<string, string>(), Token))!;

        Assert.Equal(FakeYtDlp.PlaylistTitle, found.Title);
        Assert.DoesNotContain(Fields(found), setting => setting.Key == YtDlpEngine.PlaylistSetting);
        Assert.Equal(["preset", "audioLanguage", "options"], found.RefreshOn);
    }

    [Fact]
    public async Task A_link_yt_dlp_cant_read_says_why()
    {
        _ytDlp.Error = "Unsupported URL: https://example.test/";
        var refused = await Assert.ThrowsAsync<TransferException>(() => Engine().InspectAsync(new Uri("https://example.test/"), new Dictionary<string, string>(), Token));

        Assert.Equal((TransferErrorKind.Unsupported, "Unsupported URL: https://example.test/"), (refused.Kind, refused.Message));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "image/jpeg", 10)]
    [InlineData(HttpStatusCode.OK, "text/html", 10)]
    [InlineData(HttpStatusCode.OK, "image/jpeg", 2_000_001)]
    public async Task Without_a_picture_it_can_show_the_rest_is_still_there(HttpStatusCode status, string type, int length)
    {
        (_pictures.Status, _pictures.Type, _pictures.Content) = (status, type, new byte[length]);

        var found = await Engine().InspectAsync(Clip, new Dictionary<string, string>(), Token);

        Assert.Equal(("A clip", null, 0), (found!.Title, found.ImageType, found.Image.Length));
        Assert.Single(_pictures.Requests);
    }

    private static IEnumerable<string?> NamesIn(string folder) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal) : [];

    // The quality prompt's response that downloads a quality, or one with none
    private static PromptResponse Download(string? quality) => new("download")
    {
        Values = quality == null ? new Dictionary<string, string>() : new Dictionary<string, string> { [YtDlpEngine.QualitySetting] = quality }
    };

    private static string Said(EngineFact fact) => fact.Text ?? Wait.Text((long)fact.Number!.Value);

    private YtDlpEngine Engine(TimeProvider? time = null)
    {
        var tools = new YtDlpTools(Path.Combine(_temp, "plugin", "tools"), new HttpClient(new FakeReleases(ToolPlatform.Current)), _ytDlp, sources: FakeReleases.Sources);
        var engine = new YtDlpEngine(key => _settings.GetValueOrDefault(key), tools, _ytDlp, Path.Combine(_temp, "plugin"), new HttpClient(_pictures), new LateAccounts(), _entries, new Localizer(), new Browsers(new Dictionary<string, IReadOnlyList<string>>()), time) { SharingDelay = TimeSpan.FromMilliseconds(50) };
        _engines.Add(engine);
        return engine;
    }

    private async Task<JobManager> ManagerAsync(bool localFiles = true, IJobPlacement? placement = null, bool check = false, IJobObserver? observer = null, long? limit = null)
    {
        var locations = new StorageLocations();
        locations.Add("downloads", new FileStorage(DownloadsFolder));
        // Slow to read what it was given
        locations.Add("cloud", new CloudStorage(new FileStorage(CloudFolder)) { Wrap = target => new ReadBackTarget(target, _ => { Thread.Sleep(300); return null; }) });
        locations.Add("server", _server);
        var options = new JobManagerOptions { Locations = locations, LocalFiles = localFiles, WorkFolder = Work, WorkFolderLimit = limit, CheckSavedFiles = check, Store = _store, Placement = placement, Engines = { Engine(), new NaqelEngine(new NaqelEngineOptions { TargetResolvers = { _links } }) } };
        if (observer != null)
        {
            options.Observers.Add(observer);
        }
        var manager = new JobManager(options);
        await manager.StartAsync(Token);
        return manager;
    }

    private static async Task<JobInfo> UntilAsync(JobManager manager, string jobId, JobState state, Func<JobInfo, bool>? and = null)
    {
        await Wait.UntilAsync(() => manager.Find(jobId) is { } job && job.State == state && (and?.Invoke(job) ?? true),
            () => $"the job is {state}, not {manager.Find(jobId)?.State} ({manager.Find(jobId)?.Error?.Message})");
        return manager.Find(jobId)!;
    }
}
