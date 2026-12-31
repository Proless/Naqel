using Naqel.Plugins;
using static Naqel.Plugin.RealDebrid.Tests.RealDebridRun;

namespace Naqel.Plugin.RealDebrid.Tests;

/// <summary>
/// The page of the account at Real-Debrid: its torrents and its downloads, each once, whether they were added to Naqel, adding
/// them as transfers, which leaves the account as it is, and deleting them there.
/// </summary>
public sealed class AccountPageTests
{
    private const string Link = "https://hoster.test/film";
    private const string Magnet = "magnet:?xt=urn:btih:C9E15763F722F23E98A29DECDFAE341B98D53056&dn=album";

    private static FakeTorrent Album(bool cached = true) => new("album", ("/cover.jpg", Content(100)), ("/one/track 1.flac", Content(3_000, 2)), ("/one/track 2.flac", Content(2_000, 3))) { Cached = cached };

    private static List<TableBlock> TablesOf(PageResponse page) => [.. page.View!.Blocks.OfType<GroupBlock>().SelectMany(group => group.Blocks.OfType<TableBlock>())];

    // Each entry as its row says it, by its column's key: the torrents, then the downloads
    private static List<Dictionary<string, object?>> RowsOf(PageResponse page) =>
        [.. TablesOf(page).SelectMany(table => table.Rows.Select(row => table.Columns.Zip(row.Cells).ToDictionary(cell => cell.First.Key, cell => cell.Second.Text ?? (object?)cell.Second.Number)))];

    private static IEnumerable<(object?, object?)> NamesOf(PageResponse page) => RowsOf(page).Select(row => (row["name"], row["state"]));

    // Whether each was added to Naqel
    private static IEnumerable<(object?, object?)> AddedOf(PageResponse page) => RowsOf(page).Select(row => (row["name"], row["naqel"]));

    private static string RowOf(PageResponse page, string name) => TablesOf(page).SelectMany(table => table.Rows).Single(row => row.Cells[0].Text == name).Id;

    // What the lists say, in the place of a table or below it
    private static List<string> TextsOf(PageResponse page) => [.. page.View!.Blocks.OfType<GroupBlock>().SelectMany(group => group.Blocks.OfType<TextBlock>()).Select(text => text.Text)];

    // What the page hands to New becomes a transfer, as New adds it
    private static async Task<TransferInfo> AddFromPageAsync(RealDebridRun run, string name, string? files = null)
    {
        var response = await run.ShowPageAsync(AccountPage.AddAction, [RowOf(await run.ShowPageAsync(), name)]);
        Assert.Equal(("real-debrid", null), (response.Resolver, response.View));
        return await run.AddAsync(Assert.Single(response.Links).AbsoluteUri, resolver: response.Resolver, files: files);
    }

    private static Task CompletedAsync(RealDebridRun run, TransferInfo transfer) => run.AdvanceUntilAsync(() => run.Manager.Find(transfer.Id)!.State == TransferStatus.Completed, "completed");

    [Fact]
    public async Task What_was_added_on_the_site_is_listed_once_and_becomes_a_transfer_that_leaves_the_account_as_it_is()
    {
        await using var run = await StartAsync("alice");
        var torrent = run.Service.AddOnSite("alice", Album(), 1, 3);
        // A file of it the user downloaded with the browser, and one of a file host
        run.Service.HandOut("alice", run.Service.Torrents[torrent].Links[0]);
        run.Service.Files[Link] = ("film.mkv", Content(4_000));
        run.Service.HandOut("alice", Link);

        var page = await run.ShowPageAsync();

        Assert.Equal([("torrents", "Torrents"), ("downloads", "Downloads")], page.View!.Blocks.OfType<GroupBlock>().Select(group => (group.Key, group.Title)));
        Assert.Equal([("album", "Ready", 2_100d), ("film.mkv", "Ready", 4_000d)], RowsOf(page).Select(row => ((string)row["name"]!, (string)row["state"]!, (double)row["size"]!)));
        Assert.All(TablesOf(page), table => Assert.Equal(["name", "size", "added", "state", "naqel"], table.Columns.Select(column => column.Key)));
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 10, 1, 0, TimeSpan.Zero).ToUnixTimeSeconds(), (double)RowsOf(page)[0]["added"]!);
        Assert.Equal([("account", null, "alice"), ("premium", new DateTimeOffset(2027, 3, 4, 10, 20, 30, TimeSpan.Zero).ToUnixTimeSeconds(), null), ("active", 0d, null)],
            Assert.Single(page.View!.Blocks.OfType<FactsBlock>()).Facts.Select(fact => (fact.Key, fact.Number, fact.Text)));

        var both = await run.ShowPageAsync(AccountPage.AddAction, [RowOf(page, "film.mkv"), RowOf(page, "album")]);
        Assert.Equal([Link, $"real-debrid://real-debrid.com/torrents/{torrent}/album"], both.Links.Select(link => link.AbsoluteUri));
        var film = await AddFromPageAsync(run, "film.mkv");
        await CompletedAsync(run, film);
        var album = await AddFromPageAsync(run, "album");
        await CompletedAsync(run, album);

        Assert.Equal(["album/cover.jpg", "album/one/track 2.flac", "film.mkv"], run.Saved.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["No matching torrents", "No matching downloads"], TextsOf(await run.ShowPageAsync(filter: "notAdded")));
        foreach (var filter in new[] { "all", "added" })
        {
            Assert.Equal([("album", "Added"), ("film.mkv", "Added")], AddedOf(await run.ShowPageAsync(filter: filter)));
        }
        // What it is at Real-Debrid stays there to see
        Assert.Equal([("album", "Ready"), ("film.mkv", "Ready")], NamesOf(await run.ShowPageAsync()));

        // Nothing was taken out of the account, also not once the transfers are removed, which counts them as not added again
        await run.Manager.RemoveAsync(film.Id, cancellationToken: Token);
        await run.Manager.RemoveAsync(album.Id, cancellationToken: Token);
        run.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal([("album", "Not added"), ("film.mkv", "Not added")], AddedOf(await run.ShowPageAsync(filter: "notAdded")));
        Assert.Equal(["No matching torrents", "No matching downloads"], TextsOf(await run.ShowPageAsync(filter: "added")));
        Assert.DoesNotContain(run.Service.Asked, asked => asked.Path.Contains("delete", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_files_of_a_torrent_count_as_added_for_as_long_as_its_transfer_is_there()
    {
        await using var run = await StartAsync("alice");
        run.Service.Swarm[Magnet] = Album();
        var transfer = await run.AddAsync(Magnet);
        await CompletedAsync(run, transfer);
        await UntilAsync(() => run.Service.Torrents.IsEmpty, "its torrent is out of the account");

        // Its files stay in the account's downloads, with links that no transfer has
        Assert.Equal(3, run.Service.Downloads.Count);
        Assert.Equal(["No torrents", "No matching downloads"], TextsOf(await run.ShowPageAsync(filter: "notAdded")));
        await run.RestartAsync();
        var all = await run.ShowPageAsync();
        Assert.Equal(["No torrents"], TextsOf(all));
        Assert.Equal(3, AddedOf(all).Count(row => row.Item2 is "Added"));

        await run.Manager.RemoveAsync(transfer.Id, cancellationToken: Token);
        Assert.Equal(["cover.jpg", "track 1.flac", "track 2.flac"], NamesOf(await run.ShowPageAsync(filter: "notAdded")).Select(row => (string)row.Item1!).Order(StringComparer.Ordinal));
        // Not opened, as on Windows a file someone reads can't be replaced
        await UntilAsync(() => new FileInfo(Path.Combine(run.Data, "handed-out.txt")).Length == 0, "which files were for it is forgotten");
    }

    [Fact]
    public async Task A_torrent_added_by_its_magnet_link_on_the_site_too_counts_as_added()
    {
        await using var run = await StartAsync("alice");
        run.Service.Swarm[Magnet] = Album(cached: false);
        await run.AddAsync(Magnet);
        await run.AdvanceUntilAsync(() => run.Service.Torrents.Values.Any(torrent => torrent.State == "downloading"), "Naqel's is there");
        run.Service.AddOnSite("alice", Album(), 1);

        Assert.Equal(["No matching torrents", "No downloads"], TextsOf(await run.ShowPageAsync(filter: "notAdded")));
        Assert.Equal(2, RowsOf(await run.ShowPageAsync()).Count);
    }

    [Fact]
    public async Task What_the_site_handed_out_of_a_torrent_is_the_torrents_and_one_file_however_often_it_was_handed_out()
    {
        await using var run = await StartAsync("alice");
        var torrent = run.Service.AddOnSite("alice", Album(), 1);
        var link = run.Service.Torrents[torrent].Links[0];
        run.Service.HandOutOnSite("alice", link);
        run.Service.HandOutOnSite("alice", link);
        Assert.Equal([("album", "Not added")], AddedOf(await run.ShowPageAsync()));

        // The torrent was deleted there, and its file is still among the downloads, as one
        run.Service.Torrents.TryRemove(torrent, out _);
        run.Time.Advance(TimeSpan.FromMinutes(1));
        var page = await run.ShowPageAsync();
        Assert.Equal([("cover.jpg", "Not added")], AddedOf(page));
        await CompletedAsync(run, await AddFromPageAsync(run, "cover.jpg"));
        Assert.Equal([("cover.jpg", "Added")], AddedOf(await run.ShowPageAsync()));

        await run.ShowPageAsync(AccountPage.DeleteAction, [RowOf(page, "cover.jpg")]);
        Assert.Empty(run.Service.Downloads);
    }

    [Fact]
    public async Task A_torrents_magnet_link_and_where_a_download_can_be_had_are_there_to_copy()
    {
        await using var run = await StartAsync("alice");
        run.Service.Files[Link] = ("film.mkv", Content(4_000));
        run.Service.HandOut("alice", Link);
        run.Service.AddOnSite("alice", Album() with { Name = "Album & more" }, 1);

        var tables = TablesOf(await run.ShowPageAsync()).ToList();
        Assert.Equal([["add", "copyMagnetLink", "delete"], ["add", "copyDownloadLink", "delete"]], tables.Select(table => table.Actions.Select(action => action.Key)));
        Assert.All(tables, table => Assert.Equal([false, true, false], table.Actions.Select(action => action.Copies)));
        Assert.Equal([$"magnet:?xt=urn:btih:{Album().Hash}&dn=Album%20%26%20more", $"https://s0.download.test/d?of={Uri.EscapeDataString(Link)}"],
            tables.Select(table => Assert.Single(Assert.Single(table.Rows).CopyTexts).Value));
    }

    [Fact]
    public async Task What_another_resolver_transfers_isnt_added()
    {
        await using var run = await StartAsync("alice");
        run.Service.Files[Link] = ("film.mkv", Content(4_000));
        run.Service.HandOut("alice", Link);

        var transfer = await run.AddAsync(Link, resolver: "naqel");
        Assert.Equal([("film.mkv", "Not added")], AddedOf(await run.ShowPageAsync(filter: "notAdded")));
        await run.Manager.RemoveAsync(transfer.Id, cancellationToken: Token);
        await run.AddAsync(Link, resolver: "real-debrid");
        Assert.Equal([("film.mkv", "Added")], AddedOf(await run.ShowPageAsync(filter: "added")));
    }

    [Fact]
    public async Task A_transfer_goes_on_after_the_user_deleted_its_torrent_there()
    {
        await using var run = await StartAsync("alice");
        var torrent = run.Service.AddOnSite("alice", new FakeTorrent("disc", ("/disc.iso", Content(200_000))) { Cached = true }, 1);
        run.Service.Delay = TimeSpan.FromMilliseconds(2);
        var transfer = await AddFromPageAsync(run, "disc");
        await UntilAsync(() => run.Manager.Find(transfer.Id)!.Progress.Transferred > 20_000, "some of it arrived");
        await run.Manager.PauseAsync(transfer.Id, Token);

        var deleted = await run.ShowPageAsync(AccountPage.DeleteAction, [RowOf(await run.ShowPageAsync(), "disc")]);
        Assert.Equal("Deleted from Real-Debrid", deleted.Message);
        Assert.Equal(["No torrents", "No downloads"], TextsOf(deleted));
        Assert.False(run.Service.Torrents.ContainsKey(torrent));

        await run.RestartAsync();
        run.Service.Delay = TimeSpan.Zero;
        await run.Manager.ResumeAsync(transfer.Id, Token);
        await CompletedAsync(run, transfer);
        Assert.Equal(Content(200_000), run.Saved["disc.iso"]);

        // One that's added again after it was deleted there says so
        var gone = await Assert.ThrowsAsync<TransferException>(() => run.InspectAsync($"real-debrid://real-debrid.com/torrents/{torrent}/disc", "real-debrid"));
        Assert.Equal("The torrent no longer exists in the Real-Debrid account", gone.Message);
    }

    [Fact]
    public async Task One_whose_files_arent_selected_there_gets_those_chosen_in_naqel()
    {
        await using var run = await StartAsync("alice");
        var torrent = run.Service.AddOnSite("alice", Album());
        var page = await run.ShowPageAsync();
        Assert.Equal([("album", "Awaiting file selection")], NamesOf(page));

        var view = (await run.InspectAsync($"real-debrid://real-debrid.com/torrents/{torrent}/album", "real-debrid"))!;
        var files = Assert.Single(Assert.Single(view.Blocks.OfType<ItemsBlock>()).Items).Children;
        Assert.Equal(["one", "cover.jpg"], files.Select(file => file.Title));
        var transfer = await AddFromPageAsync(run, "album", files: files[1].Id);
        await CompletedAsync(run, transfer);

        Assert.Equal([1], run.Service.Torrents[torrent].Selected);
        Assert.Equal([Content(100)], run.Saved.Values);
    }

    [Fact]
    public async Task One_real_debrid_is_still_downloading_says_how_far_it_is_and_its_transfer_waits_for_it()
    {
        await using var run = await StartAsync("alice");
        var torrent = run.Service.AddOnSite("alice", Album(cached: false), 1, 2);
        run.Service.Torrents[torrent].Progress = 45;
        run.Service.Files[Link] = ("film.mkv", Content(4_000));
        run.Service.HandOut("alice", Link);

        var page = await run.ShowPageAsync();
        Assert.Equal([("album", "Downloading", 0.45), ("film.mkv", "Ready", null)], RowsOf(page).Select(row => ((string)row["name"]!, (string)row["state"]!, (double?)row.GetValueOrDefault("progress"))));
        Assert.Equal([true, false], TablesOf(page).Select(table => table.Columns.Any(column => column.Key == "progress")));
        Assert.Equal(1, page.View!.Blocks.OfType<FactsBlock>().Single().Facts.Single(fact => fact.Key == "active").Number);

        var transfer = await AddFromPageAsync(run, "album");
        await run.AdvanceUntilAsync(() => run.Manager.Find(transfer.Id) is { State: TransferStatus.Queued, WaitsUntil: not null }, "waiting");
        Assert.Equal("Downloading on Real-Debrid: 45%", run.Manager.Find(transfer.Id)!.Error!.Message);
        run.Service.Finish(torrent);
        await CompletedAsync(run, transfer);
        Assert.Equal(["album/cover.jpg", "album/one/track 1.flac"], run.Saved.Keys.Order(StringComparer.Ordinal));
        Assert.True(run.Service.Torrents.ContainsKey(torrent));
    }

    [Fact]
    public async Task Each_file_of_one_thats_ready_can_be_a_transfer_of_its_own_and_all_of_them_are_the_torrent()
    {
        await using var run = await StartAsync("alice");
        var torrent = run.Service.AddOnSite("alice", Album(), 1, 3);

        var view = (await run.InspectAsync($"real-debrid://real-debrid.com/torrents/{torrent}/album", "real-debrid"))!;
        var links = Leaves(Assert.Single(view.Blocks.OfType<ItemsBlock>()).Items).Select(item => item.Link!.AbsoluteUri).ToList();
        Assert.Equal(run.Service.Torrents[torrent].Links.Order(StringComparer.Ordinal), links.Order(StringComparer.Ordinal));

        await run.AddAsync(links[0], resolver: "real-debrid");
        Assert.Equal([("album", "Not added")], AddedOf(await run.ShowPageAsync()));
        await run.AddAsync(links[1], resolver: "real-debrid");
        Assert.Equal([("album", "Added")], AddedOf(await run.ShowPageAsync()));

        static IEnumerable<ViewItem> Leaves(IEnumerable<ViewItem> items) => items.SelectMany(item => item.Children.Count > 0 ? Leaves(item.Children) : [item]);
    }

    [Fact]
    public async Task Deleting_takes_a_torrent_and_its_files_off_and_nothing_else_and_says_what_couldnt_be()
    {
        await using var run = await StartAsync("alice");
        var torrent = run.Service.AddOnSite("alice", Album(), 1, 3);
        foreach (var link in run.Service.Torrents[torrent].Links)
        {
            run.Service.HandOut("alice", link);
        }
        run.Service.Files[Link] = ("film.mkv", Content(4_000));
        run.Service.Files[Link + "2"] = ("other.mkv", Content(4_000));
        var film = run.Service.HandOut("alice", Link);
        var other = run.Service.HandOut("alice", Link + "2");
        run.Service.KeptBack[film] = 25;

        var page = await run.ShowPageAsync();
        Assert.All(TablesOf(page), table => Assert.True(table.Selectable));
        Assert.All(TablesOf(page), table => Assert.NotNull(table.Actions.Single(action => action.Key == AccountPage.DeleteAction).Confirm));
        var refused = await Assert.ThrowsAsync<TransferException>(() => run.ShowPageAsync(AccountPage.DeleteAction, [RowOf(page, "album"), RowOf(page, "film.mkv")]));

        Assert.StartsWith("Some items couldn't be deleted: ", refused.Message, StringComparison.Ordinal);
        Assert.Empty(run.Service.Torrents);
        Assert.Equal([film, other], run.Service.Downloads.Keys.Order(StringComparer.Ordinal));
        // What's left shows at once
        Assert.Equal(["other.mkv", "film.mkv"], NamesOf(await run.ShowPageAsync()).Select(row => row.Item1));

        run.Service.KeptBack.Clear();
        Assert.Equal([("other.mkv", "Ready")], NamesOf(await run.ShowPageAsync(AccountPage.DeleteAction, [RowOf(page, "film.mkv")])));
        Assert.Equal("The item no longer exists in the Real-Debrid account", (await Assert.ThrowsAsync<ArgumentException>(() => run.ShowPageAsync(AccountPage.AddAction, [RowOf(page, "film.mkv")]))).Message);
        Assert.Equal("Unknown action: empty", (await Assert.ThrowsAsync<ArgumentException>(() => run.ShowPageAsync("empty"))).Message);
    }

    [Fact]
    public async Task Real_debrid_is_asked_only_now_and_then_while_the_page_is_open()
    {
        await using var run = await StartAsync("alice");
        for (var i = 0; i < 10; i++)
        {
            await run.ShowPageAsync();
            run.Time.Advance(TimeSpan.FromSeconds(2));
        }
        Assert.Equal((1, 1), (run.Service.CountOf("torrents"), run.Service.CountOf("downloads")));
        run.Service.AddOnSite("alice", Album(), 1);
        run.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal([("album", "Ready")], NamesOf(await run.ShowPageAsync()));

        // One that's down is asked again sooner, but not each time
        run.Service.AccountRefusals["alice"] = 25;
        run.Time.Advance(TimeSpan.FromSeconds(30));
        await Assert.ThrowsAnyAsync<TransferException>(() => run.ShowPageAsync());
        await Assert.ThrowsAnyAsync<TransferException>(() => run.ShowPageAsync());
        Assert.Equal(3, run.Service.CountOf("torrents"));
        run.Service.AccountRefusals.Clear();
        run.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.Single(RowsOf(await run.ShowPageAsync()));
    }

    [Fact]
    public async Task Several_accounts_are_listed_together_and_one_that_cant_be_read_says_why()
    {
        await using var run = await StartAsync("alice", "bob");
        run.Service.AddOnSite("alice", Album(), 1);
        var theirs = run.Service.AddOnSite("bob", Album() with { Name = "disc", Hash = "other" }, 1);

        var page = await run.ShowPageAsync();
        Assert.Equal([("disc", "bob"), ("album", "alice")], RowsOf(page).Select(row => ((string)row["name"]!, (string)row["account"]!)));
        await run.ShowPageAsync(AccountPage.DeleteAction, [RowOf(page, "disc")]);
        Assert.False(run.Service.Torrents.ContainsKey(theirs));

        run.Service.AccountRefusals["bob"] = 14;
        run.Time.Advance(TimeSpan.FromSeconds(30));
        page = await run.ShowPageAsync();
        var notice = Assert.Single(page.View!.Blocks.OfType<NoticeBlock>());
        Assert.Equal(("Couldn't load the account bob", "The Real-Debrid account is locked or not activated"), (notice.Title, notice.Text));
        Assert.Equal(["album"], RowsOf(page).Select(row => row["name"]));
    }

    [Fact]
    public async Task Of_many_the_newest_show_and_the_others_are_found_by_name()
    {
        await using var run = await StartAsync("alice");
        for (var i = 0; i < 201; i++)
        {
            run.Service.AddOnSite("alice", new FakeTorrent($"Episode {i}.mkv", ($"/Episode {i}.mkv", Content(10))) { Cached = true }, 1);
        }
        // What was handed out of the first is its own, on whichever page of the service's list it is
        run.Service.HandOutOnSite("alice", run.Service.Torrents["T1"].Links[0]);

        var page = await run.ShowPageAsync();
        Assert.Equal((200, "Episode 200.mkv"), (RowsOf(page).Count, RowsOf(page)[0]["name"]));
        Assert.Equal(["Showing the newest 200 of 201. Filter by name to find older items.", "No downloads"], TextsOf(page));

        Assert.Equal(["Episode 0.mkv"], RowsOf(await run.ShowPageAsync(name: " episode 0.")).Select(row => row["name"]));
        page = await run.ShowPageAsync(name: "season");
        Assert.Equal(["No matching torrents", "No downloads"], TextsOf(page));
        Assert.Equal(["all", "season"], Assert.Single(page.View!.Blocks.OfType<FieldsBlock>()).Fields.Select(field => field.Default));
    }

    [Fact]
    public async Task What_new_only_looks_at_isnt_the_users_and_without_an_account_theres_nothing_to_show()
    {
        await using var run = await StartAsync("alice");
        run.Service.Swarm[Magnet] = Album() with { Conversion = 1_000 };
        var looking = run.InspectAsync(Magnet);
        await UntilAsync(() => !run.Service.Torrents.IsEmpty, "it's there to be looked at");

        Assert.Empty(RowsOf(await run.ShowPageAsync()));
        await run.AdvanceUntilAsync(() => looking.IsCompleted, "given up");
        await Assert.ThrowsAsync<TransferException>(() => looking);

        var alice = Assert.Single(run.Manager.Accounts.OfService("real-debrid"));
        await run.Manager.Accounts.SignOutAsync(alice.Service, alice.Id, Token);
        Assert.Equal("Not signed in to Real-Debrid. Sign in under Accounts", (await Assert.ThrowsAsync<TransferException>(() => run.ShowPageAsync())).Message);
    }
}
