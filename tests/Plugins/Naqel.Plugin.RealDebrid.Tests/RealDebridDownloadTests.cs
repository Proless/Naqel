using Naqel.Plugins;
using static Naqel.Plugin.RealDebrid.Tests.RealDebridRun;

namespace Naqel.Plugin.RealDebrid.Tests;

/// <summary>
/// File hosts' links through Real-Debrid: which it takes, what New shows of them, and their jobs, with everything that can
/// go wrong in between.
/// </summary>
public sealed class RealDebridDownloadTests
{
    private const string Link = "https://hoster.test/abc123";
    private const string FolderLink = "https://hoster.test/folder/42/Holiday%20photos.html";

    [Theory]
    [InlineData("https://hoster.test/abc", true)]
    [InlineData("http://www.hoster.test/abc", true)]
    [InlineData("https://hoster.test/folder/42", true)]
    [InlineData("https://noscheme.test/dl/1", true)]
    [InlineData("https://example.test/links/some.DLC", true)]
    [InlineData("https://example.test/file.zip", false)]
    [InlineData("https://example.test/?go=https://hoster.test/abc", false)]
    [InlineData("magnet:?xt=urn:btih:abc", true)]
    [InlineData("https://example.test/some.torrent", true)]
    [InlineData("location://downloads/some.torrent", true)]
    [InlineData("location://downloads/some.dlc", false)]
    [InlineData("https://video.excluded.test/some.dlc", false)]
    public async Task It_takes_the_links_real_debrid_lists_while_theres_an_account(string link, bool taken)
    {
        await using var run = await StartAsync();
        run.Settings["excluded"] = "excluded.test";
        Assert.False(run.Resolver.HandlesAutomatically!(new Uri(link)));

        await run.SignInAsync("alice");

        Assert.Equal(taken, run.Resolver.Sources!.CanResolve(new Uri(link)) && run.Resolver.HandlesAutomatically(new Uri(link)));
    }

    [Fact]
    public async Task New_shows_a_files_name_and_size_and_a_folders_files_without_fetching_any()
    {
        await using var run = await StartAsync("alice");
        run.Service.Files[Link] = ("film.mkv", Content(3_000));
        run.Service.Files["https://hoster.test/1"] = ("a.jpg", Content(100));
        run.Service.Files["https://hoster.test/2"] = ("a.jpg", Content(200));
        run.Service.Folders[FolderLink] = ["https://hoster.test/1", "https://hoster.test/2", "https://hoster.test/gone.jpg.html", "https://elsewhere.test/3"];

        var file = (await run.InspectAsync(Link))!;
        Assert.Equal("film.mkv", file.Title);
        Assert.Equal(EngineFact.NumberOf("size", "Size", FactKind.Bytes, 3_000), Assert.Single(file.Facts));

        // Two of the same name each have their own, and one that's gone is there by its link, to be left out
        var folder = (await run.InspectAsync(FolderLink))!;
        Assert.Equal("Holiday photos", folder.Title);
        var files = Assert.Single(Assert.Single(folder.Blocks.OfType<ItemsBlock>()).Items).Children;
        Assert.Equal([("3", null), ("a (1).jpg", 200d), ("a.jpg", 100d), ("gone.jpg", null)], files.Select(item => (item.Title, item.Facts.SingleOrDefault()?.Number)));
        // Each by its own link too, but one Real-Debrid wouldn't take alone, into the folder's
        Assert.Equal([null, "https://hoster.test/2", "https://hoster.test/1", "https://hoster.test/gone.jpg.html"], files.Select(item => item.Link?.AbsoluteUri));
        Assert.All(files, item => Assert.Equal("Holiday photos", item.Folder));

        var gone = await Assert.ThrowsAnyAsync<TransferException>(() => run.InspectAsync("https://hoster.test/gone"));
        Assert.Equal((TransferErrorKind.NotFound, "The file is no longer available on hoster.test"), (gone.Kind, gone.Message));
        Assert.Equal(0, run.Service.CountOf("unrestrict/link"));
    }

    [Fact]
    public async Task A_file_is_downloaded_from_real_debrid_without_the_accounts_token_and_over_the_connections_it_allows()
    {
        await using var run = await StartAsync("alice");
        var content = Content(100_000);
        run.Service.Files[Link] = ("film.mkv", content);
        run.Service.Chunks = 2;
        run.Service.Delay = TimeSpan.FromMilliseconds(1);

        var job = await run.AddAsync(Link, connections: 8);
        var done = await run.StateAsync(job.Id, JobState.Completed);

        Assert.Equal(content, Assert.Single(run.Saved, file => file.Key == "film.mkv").Value);
        Assert.Equal("film.mkv", Assert.Single(done.Progress.Files).Name);
        var links = Assert.Single(await run.Manager.GetLinksAsync(job.Id, Token)).Links;
        Assert.Equal([(Link, false), ("s1.download.test", true)], links.Select(link => (link.IsDirect ? link.Link.Host : link.Link.AbsoluteUri, link.IsDirect)));
        // Asked for once, whatever the parts, and never told who's asking
        Assert.Equal(1, run.Service.CountOf("unrestrict/link"));
        Assert.Single(run.Service.Reads.Select(read => read.Link.Host).Distinct());
        Assert.All(run.Service.Reads, read => Assert.Null(read.Authorization));
        Assert.Equal(2, run.Service.MostAtOnce);
        Assert.DoesNotContain(run.Service.Asked, asked => asked.Form.ContainsKey("remote"));
    }

    [Fact]
    public async Task A_paused_download_goes_on_where_it_stopped_though_its_link_and_server_are_new()
    {
        await using var run = await StartAsync("alice");
        var content = Content(200_000);
        run.Service.Files[Link] = ("film.mkv", content);
        run.Service.Delay = TimeSpan.FromMilliseconds(2);
        var job = await run.AddAsync(Link);
        await UntilAsync(() => run.Manager.Find(job.Id)!.Progress.Transferred > 20_000, "some of it arrived");

        await run.RestartAsync();
        run.Service.Delay = TimeSpan.Zero;
        await run.StateAsync(job.Id, JobState.Completed);

        Assert.Equal(content, run.Saved["film.mkv"]);
        var last = run.Service.Reads[^1];
        Assert.NotEqual(run.Service.Reads[0].Link.Host, last.Link.Host);
        Assert.True(last.From >= 19_000, $"Continued from {last.From}");
    }

    [Fact]
    public async Task A_folders_files_go_into_a_folder_and_one_thats_gone_is_named_once_the_others_are_saved()
    {
        await using var run = await StartAsync("alice");
        run.Service.Files["https://hoster.test/1"] = ("a.jpg", Content(100, 1));
        run.Service.Files["https://hoster.test/3"] = ("c/d.jpg", Content(300, 3));
        run.Service.Folders[FolderLink] = ["https://hoster.test/1", "https://hoster.test/2", "https://hoster.test/3"];

        var job = await run.AddAsync(FolderLink);
        var failed = await run.StateAsync(job.Id, JobState.Failed);

        Assert.Equal("2: The file is no longer available on hoster.test", failed.Error!.Message);
        Assert.Equal(["Holiday photos/a.jpg", "Holiday photos/c_d.jpg"], run.Saved.Keys.Order(StringComparer.Ordinal));

        // Back at its host, only it is fetched, under its own name
        run.Service.Files["https://hoster.test/2"] = ("b.jpg", Content(200, 2));
        await run.Manager.ResumeAsync(job.Id, Token);
        await run.StateAsync(job.Id, JobState.Completed);
        Assert.Equal(["Holiday photos/a.jpg", "Holiday photos/b.jpg", "Holiday photos/c_d.jpg"], run.Saved.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(1, run.Service.Asked.Count(asked => asked.Path == "unrestrict/link" && asked.Form["link"] == "https://hoster.test/1"));
    }

    [Fact]
    public async Task What_looks_like_a_folder_but_has_no_links_is_a_file_and_a_container_is_read()
    {
        await using var run = await StartAsync("alice");
        run.Service.Files["https://hoster.test/folder/track"] = ("song.mp3", Content(50));
        run.Service.Containers["https://example.test/links.dlc"] = ["https://hoster.test/folder/track"];

        Assert.Equal("song.mp3", (await run.InspectAsync("https://hoster.test/folder/track"))!.Title);
        var job = await run.AddAsync("https://example.test/links.dlc");
        await run.StateAsync(job.Id, JobState.Completed);

        Assert.Equal(["links/song.mp3"], run.Saved.Keys);
        Assert.Equal("Real-Debrid found no links", (await Assert.ThrowsAnyAsync<TransferException>(() => run.InspectAsync("https://example.test/none.dlc"))).Message);
    }

    [Fact]
    public async Task On_an_address_it_refuses_real_debrid_downloads_only_over_remote_traffic()
    {
        await using var run = await StartAsync("alice");
        run.Service.RefusesAddress = true;
        run.Service.Files[Link] = ("film.mkv", Content(1_000));
        run.Service.Files["https://hoster.test/1"] = ("a.jpg", Content(100));
        run.Service.Folders[FolderLink] = ["https://hoster.test/1", Link];

        var refused = await Assert.ThrowsAnyAsync<TransferException>(() => run.InspectAsync(Link));
        Assert.Contains("Turn on remote traffic", refused.Message, StringComparison.Ordinal);
        var failed = await run.StateAsync((await run.AddAsync(FolderLink)).Id, JobState.Failed);
        Assert.Contains("Turn on remote traffic", failed.Error!.Message, StringComparison.Ordinal);

        // With it, it still says nothing of a link beforehand, so each file has its name once it's fetched
        run.Settings["remote"] = "true";
        Assert.Null(await run.InspectAsync(Link));
        Assert.Equal(["1", "abc123"], Assert.Single(Assert.Single((await run.InspectAsync(FolderLink))!.Blocks.OfType<ItemsBlock>()).Items).Children.Select(item => item.Title));
        await run.StateAsync((await run.AddAsync(Link)).Id, JobState.Completed);
        await run.StateAsync((await run.AddAsync(FolderLink)).Id, JobState.Completed);

        Assert.Equal(["Holiday photos/a.jpg", "Holiday photos/film.mkv", "film.mkv"], run.Saved.Keys.Order(StringComparer.Ordinal));
        Assert.All(run.Service.Asked.Where(asked => asked.Path == "unrestrict/link"), asked => Assert.Equal("1", asked.Form["remote"]));
    }

    [Theory]
    [InlineData(23, 60, "The Real-Debrid limit for hoster.test has been reached")]
    [InlineData(19, 15, "hoster.test is currently unavailable on Real-Debrid")]
    [InlineData(21, 5, "Too many requests to Real-Debrid")]
    public async Task A_limit_or_a_host_thats_down_has_the_job_wait_and_is_tried_again(int code, int minutes, string why)
    {
        await using var run = await StartAsync("alice");
        run.Service.Files[Link] = ("film.mkv", Content(1_000));
        run.Service.Refusals[Link] = code;

        var job = await run.AddAsync(Link);
        await UntilAsync(() => run.Manager.Find(job.Id)!.WaitsUntil != null, "the job waits");
        var waiting = run.Manager.Find(job.Id)!;
        Assert.Equal((JobState.Queued, run.Time.GetUtcNow() + TimeSpan.FromMinutes(minutes), why), (waiting.State, waiting.WaitsUntil, waiting.Error!.Message));

        run.Service.Refusals.Clear();
        run.Time.Advance(TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(1));
        await run.StateAsync(job.Id, JobState.Completed);
    }

    [Theory]
    [InlineData(20, TransferErrorKind.AccessDenied, "This download requires a Real-Debrid Premium account")]
    [InlineData(35, TransferErrorKind.NotFound, "The file isn't available through Real-Debrid")]
    [InlineData(16, TransferErrorKind.Unsupported, "Real-Debrid doesn't support hoster.test")]
    [InlineData(29, TransferErrorKind.Unsupported, "The file exceeds Real-Debrid's size limit")]
    [InlineData(27, TransferErrorKind.Protocol, "Real-Debrid returned an error: refused_for_a_test")]
    public async Task What_trying_again_cant_help_fails_the_job_saying_why(int code, TransferErrorKind kind, string why)
    {
        await using var run = await StartAsync("alice");
        run.Service.Files[Link] = ("film.mkv", Content(1_000));
        run.Service.Refusals[Link] = code;

        var failed = await run.StateAsync((await run.AddAsync(Link)).Id, JobState.Failed);

        Assert.Equal((kind, why), (failed.Error!.Kind, failed.Error.Message));
    }

    [Fact]
    public async Task Another_account_is_used_where_the_first_cant()
    {
        await using var run = await StartAsync("free", "alice");
        run.Service.Files[Link] = ("film.mkv", Content(1_000));
        run.Service.AccountRefusals["free"] = 20;

        await run.StateAsync((await run.AddAsync(Link)).Id, JobState.Completed);

        // One that's about the file, not the account, isn't asked of the other
        var asked = run.Service.CountOf("unrestrict/check");
        run.Service.AccountRefusals.Clear();
        await Assert.ThrowsAnyAsync<TransferException>(() => run.InspectAsync("https://hoster.test/gone"));
        Assert.Equal(asked + 1, run.Service.CountOf("unrestrict/check"));
    }

    [Fact]
    public async Task Only_as_many_run_at_once_as_its_setting_says_whatever_the_host()
    {
        await using var run = await StartAsync("alice");
        run.Settings["atOnce"] = "1";
        run.Service.Delay = TimeSpan.FromMilliseconds(5);
        run.Service.Files[Link] = ("one.bin", Content(50_000));
        run.Service.Files["https://noscheme.test/dl2"] = ("two.bin", Content(1_000));

        var first = await run.AddAsync(Link);
        var second = await run.AddAsync("https://noscheme.test/dl2");
        await UntilAsync(() => run.Manager.Find(first.Id)!.Progress.Transferred > 0, "the first runs");
        Assert.Equal(JobState.Queued, run.Manager.Find(second.Id)!.State);

        await run.StateAsync(first.Id, JobState.Completed);
        await run.StateAsync(second.Id, JobState.Completed);
    }

    [Fact]
    public async Task The_hosts_are_known_from_the_start_and_asked_for_anew_each_day()
    {
        await using var run = await StartAsync("alice");
        Assert.Equal(1, run.Service.CountOf("hosts/regex"));

        // After a restart they're known without asking, also when they can't be had a day later
        await run.RestartAsync();
        bool CanHandle() => run.Resolver.Sources!.CanResolve(new Uri(Link));
        Assert.True(CanHandle());
        Assert.Equal(1, run.Service.CountOf("hosts/regex"));
        run.Service.Down = true;
        run.Time.Advance(TimeSpan.FromHours(25));
        Assert.True(CanHandle());
        await UntilAsync(() => run.Service.CountOf("hosts/regex") == 2, "it was asked again");
        Assert.True(CanHandle());

        run.Service.Down = false;
        await UntilAsync(() =>
        {
            run.Time.Advance(TimeSpan.FromMinutes(61));
            return CanHandle() && run.Service.CountOf("hosts/regexFolder") == 2;
        }, "it had them again");
    }

    [Fact]
    public async Task Requests_are_kept_below_what_real_debrid_takes_in_a_minute()
    {
        var time = new Naqel.Manager.Tests.Fakes.ManualTime();
        var pace = new Pace(3, TimeSpan.FromMinutes(1), time);
        await pace.WaitAsync(Token);
        time.Advance(TimeSpan.FromSeconds(20));
        await pace.WaitAsync(Token);
        await pace.WaitAsync(Token);

        var fourth = pace.WaitAsync(Token);
        time.Advance(TimeSpan.FromSeconds(39));
        Assert.False(fourth.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(2));
        await fourth.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.False(pace.WaitAsync(Token).IsCompleted);
    }
}
