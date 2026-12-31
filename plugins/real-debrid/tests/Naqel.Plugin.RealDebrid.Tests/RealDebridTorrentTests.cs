using Naqel.Plugins;
using static Naqel.Plugin.RealDebrid.Tests.RealDebridRun;

namespace Naqel.Plugin.RealDebrid.Tests;

/// <summary>
/// Magnet links and torrent files through Real-Debrid: what New shows of them, waiting while Real-Debrid downloads them, and
/// keeping the account's list as it was.
/// </summary>
public sealed class RealDebridTorrentTests
{
    private const string Magnet = "magnet:?xt=urn:btih:C9E15763F722F23E98A29DECDFAE341B98D53056&dn=album";

    private static FakeTorrent Album(bool cached = true) => new("album", ("/cover.jpg", Content(100)), ("/one/track 1.flac", Content(3_000, 2)), ("/one/track 2.flac", Content(2_000, 3))) { Cached = cached };

    // The one torrent in the account
    private static (string Id, FakeTorrent Torrent) Only(RealDebridRun run)
    {
        var (id, torrent) = Assert.Single(run.Service.Torrents);
        return (id, torrent);
    }

    private static async Task<IReadOnlyList<ViewItem>> LookAsync(RealDebridRun run, string link)
    {
        var looking = run.InspectAsync(link);
        await run.AdvanceUntilAsync(() => looking.IsCompleted, "looked at");
        var view = (await looking)!;
        return Assert.Single(Assert.Single(view.Blocks.OfType<ItemsBlock>()).Items).Children;
    }

    [Fact]
    public async Task New_shows_a_torrents_files_and_leaves_none_in_the_account()
    {
        await using var run = await StartAsync("alice");
        run.Service.Swarm[Magnet] = Album() with { Conversion = 3 };

        var items = await LookAsync(run, Magnet);

        Assert.Equal(["one", "cover.jpg"], items.Select(item => item.Title));
        Assert.Equal([("track 1.flac", 3_000d), ("track 2.flac", 2_000d)], items[0].Children.Select(item => (item.Title, item.Facts.Single().Number!.Value)));
        Assert.Empty(run.Service.Torrents);
        Assert.DoesNotContain(run.Service.Asked, asked => asked.Path.StartsWith("torrents/selectFiles", StringComparison.Ordinal));

        // One nobody has is said to be still looked for, and doesn't stay either
        run.Service.Swarm[Magnet] = Album() with { Conversion = 1_000 };
        var looking = run.InspectAsync(Magnet);
        await run.AdvanceUntilAsync(() => looking.IsCompleted, "given up");
        Assert.Equal("Real-Debrid is retrieving the torrent's metadata", (await Assert.ThrowsAsync<TransferException>(() => looking)).Message);
        Assert.Empty(run.Service.Torrents);
    }

    [Fact]
    public async Task Only_the_files_chosen_are_downloaded_by_it_and_from_it_and_the_account_is_left_as_it_was()
    {
        await using var run = await StartAsync("alice");
        run.Settings["remote"] = "true";
        run.Service.RefusesAddress = true;
        run.Service.Swarm[Magnet] = Album();
        var items = await LookAsync(run, Magnet);

        var transfer = await run.AddAsync(Magnet, files: $"{items[1].Id},{items[0].Children[1].Id}");
        await run.AdvanceUntilAsync(() => run.Manager.Find(transfer.Id)!.State == TransferStatus.Completed, "completed");

        Assert.Equal("real-debrid", run.Manager.Find(transfer.Id)!.Resolver);
        Assert.Equal(["album/cover.jpg", "album/one/track 2.flac"], run.Saved.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(Content(2_000, 3), run.Saved["album/one/track 2.flac"]);
        Assert.Equal("1,3", Assert.Single(run.Service.Asked, asked => asked.Path.StartsWith("torrents/selectFiles", StringComparison.Ordinal)).Form["files"]);
        Assert.All(run.Service.Asked.Where(asked => asked.Path == "unrestrict/link"), asked => Assert.Equal("1", asked.Form["remote"]));
        await UntilAsync(() => run.Service.Torrents.IsEmpty, "the torrent is out of the account");
    }

    [Fact]
    public async Task One_real_debrid_has_to_download_first_waits_in_the_queue_saying_how_far_it_is_also_after_a_restart()
    {
        await using var run = await StartAsync("alice");
        run.Service.Swarm[Magnet] = Album(cached: false);
        var transfer = await run.AddAsync(Magnet);
        await UntilAsync(() => run.Service.Torrents.Count == 1, "added");
        await run.AdvanceUntilAsync(() => Only(run).Torrent.State == "downloading", "selected");
        Only(run).Torrent.Progress = 45;

        await run.AdvanceUntilAsync(() => run.Manager.Find(transfer.Id) is { State: TransferStatus.Queued, WaitsUntil: not null }, "waiting");
        var waiting = run.Manager.Find(transfer.Id)!;
        Assert.Equal("Downloading on Real-Debrid: 45%", waiting.Error!.Message);
        // What's in it shows already
        Assert.Equal((3, 5_100L), (waiting.Progress.Files.Count, waiting.Progress.Total));

        await run.RestartAsync();
        var (id, _) = Only(run);
        run.Service.Finish(id);
        await run.AdvanceUntilAsync(() => run.Manager.Find(transfer.Id)!.State == TransferStatus.Completed, "completed");

        Assert.Equal(3, run.Saved.Count);
        Assert.Equal(1, run.Service.CountOf("torrents/addMagnet"));
    }

    [Fact]
    public async Task A_torrent_file_is_handed_over_and_a_file_that_isnt_one_is_not()
    {
        await using var run = await StartAsync("alice");
        run.Service.Swarm["d4:infod4:name3:isoee"] = new FakeTorrent("some.iso", ("/some.iso", Content(5_000))) { Cached = true };
        var file = Path.Combine(run.Folder, "some.torrent");
        await File.WriteAllTextAsync(file, "d4:infod4:name3:isoee", Token);

        Assert.Equal("some.iso", (await run.InspectAsync(file, "real-debrid"))!.Title);
        var transfer = await run.AddAsync(file, resolver: "real-debrid");
        await run.StateAsync(transfer.Id, TransferStatus.Completed);
        Assert.Equal(Content(5_000), run.Saved["some.iso"]);

        // Its magnet link, Real-Debrid's own and the one it was downloaded from can be copied
        var links = Assert.Single(await run.Manager.GetLinksAsync(transfer.Id, Token));
        Assert.Equal("some.iso", links.Name);
        Assert.Equal([("magnet", false), ("https://real-debrid.com", false), ("https://s1.download.test", true)],
            links.Links.Select(link => (link.Link.Scheme == "magnet" ? "magnet" : link.Link.GetLeftPart(UriPartial.Authority), link.IsDirect)));

        // They stay with the transfer after a restart, and go with it
        await run.RestartAsync();
        Assert.Equal(links.Links, Assert.Single(await run.Manager.GetLinksAsync(transfer.Id, Token)).Links);
        Assert.True(run.KeepsLinksOf(transfer.Id));
        await run.Manager.RemoveAsync(transfer.Id, cancellationToken: Token);
        Assert.False(run.KeepsLinksOf(transfer.Id));

        await File.WriteAllTextAsync(file, "<html>Sign in first</html>", Token);
        var refused = await Assert.ThrowsAsync<TransferException>(() => run.InspectAsync(file, "real-debrid"));
        Assert.Equal((TransferErrorKind.Unsupported, "Invalid or unsupported torrent"), (refused.Kind, refused.Message));
        Assert.Equal(2, run.Service.CountOf("torrents/addTorrent"));
    }

    [Theory]
    [InlineData("dead", "Real-Debrid can't download the torrent: no seeds")]
    [InlineData("virus", "Real-Debrid detected a virus in the torrent")]
    [InlineData("error", "Real-Debrid couldn't download the torrent")]
    public async Task One_it_cant_download_fails_saying_why_and_is_added_anew_when_its_retried(string state, string why)
    {
        await using var run = await StartAsync("alice");
        run.Service.Swarm[Magnet] = Album(cached: false);
        var transfer = await run.AddAsync(Magnet);
        await UntilAsync(() => run.Service.Torrents.Count == 1, "added");
        await run.AdvanceUntilAsync(() => Only(run).Torrent.State == "downloading", "selected");
        Only(run).Torrent.State = state;

        await run.AdvanceUntilAsync(() => run.Manager.Find(transfer.Id)!.State == TransferStatus.Failed, "failed");
        Assert.Equal(why, run.Manager.Find(transfer.Id)!.Error!.Message);
        Assert.Empty(run.Service.Torrents);

        run.Service.Swarm[Magnet] = Album();
        await run.Manager.ResumeAsync(transfer.Id, Token);
        await run.AdvanceUntilAsync(() => run.Manager.Find(transfer.Id)!.State == TransferStatus.Completed, "completed");
        Assert.Equal(3, run.Saved.Count);
    }

    [Fact]
    public async Task One_the_user_took_out_of_the_account_is_added_anew_and_a_transfer_removed_takes_its_own_out()
    {
        await using var run = await StartAsync("alice");
        run.Service.Swarm[Magnet] = Album(cached: false);
        var transfer = await run.AddAsync(Magnet);
        await run.AdvanceUntilAsync(() => run.Manager.Find(transfer.Id)!.WaitsUntil != null, "waiting");
        run.Service.Torrents.Clear();
        run.Service.Torrents["MINE"] = Album();

        await run.Manager.ResumeAsync(transfer.Id, Token);
        await run.AdvanceUntilAsync(() => run.Service.CountOf("torrents/addMagnet") == 2 && run.Manager.Find(transfer.Id)!.WaitsUntil != null, "waiting again");
        await run.Manager.RemoveAsync(transfer.Id, cancellationToken: Token);

        await UntilAsync(() => run.Service.Torrents.Count == 1, "its torrent is out of the account");
        Assert.True(run.Service.Torrents.ContainsKey("MINE"));
    }

    [Fact]
    public async Task One_the_user_has_in_the_account_already_is_never_taken_out()
    {
        await using var run = await StartAsync("alice");
        run.Service.AnswersKnown = true;
        run.Service.Swarm[Magnet] = Album();
        run.Service.Torrents["MINE"] = Album() with { State = "downloading", Selected = [1, 2, 3] };
        run.Service.Finish("MINE");

        await LookAsync(run, Magnet);
        Assert.True(run.Service.Torrents.ContainsKey("MINE"));

        var transfer = await run.AddAsync(Magnet);
        await run.AdvanceUntilAsync(() => run.Manager.Find(transfer.Id)!.State == TransferStatus.Completed, "completed");
        // Its observer hears of the next transfer after this one's end
        await run.Manager.RemoveAsync(transfer.Id, cancellationToken: Token);
        run.Service.Swarm[Magnet + "&next"] = Album() with { Hash = "next" };
        var next = await run.AddAsync(Magnet + "&next");
        await run.AdvanceUntilAsync(() => run.Manager.Find(next.Id)!.State == TransferStatus.Completed && run.Service.Torrents.Count == 1, "the next one's is out");
        Assert.True(run.Service.Torrents.ContainsKey("MINE"));
    }

    [Fact]
    public async Task Files_that_come_packed_in_one_are_saved_as_that_one()
    {
        await using var run = await StartAsync("alice");
        run.Service.Swarm[Magnet] = Album() with { Packed = true };

        var transfer = await run.AddAsync(Magnet);
        await run.AdvanceUntilAsync(() => run.Manager.Find(transfer.Id)!.State == TransferStatus.Completed, "completed");

        Assert.Equal(["album/album.rar"], run.Saved.Keys);
        Assert.Equal(5_100, run.Saved["album/album.rar"].Length);
    }

    [Fact]
    public async Task Chosen_without_an_account_it_says_that_it_needs_one()
    {
        await using var run = await StartAsync();

        var refused = await Assert.ThrowsAsync<TransferException>(() => run.InspectAsync(Magnet, "real-debrid"));

        Assert.Equal((TransferErrorKind.Unauthorized, "Not signed in to Real-Debrid. Sign in under Accounts"), (refused.Kind, refused.Message));
        Assert.False(run.Resolver.Sources!.CanResolve(new Uri("https://hoster.test/abc")));
        Assert.Empty(run.Service.Asked);
    }
}
