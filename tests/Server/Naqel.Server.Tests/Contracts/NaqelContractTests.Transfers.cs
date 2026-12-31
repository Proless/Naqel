using System.Text.Json;
using Microsoft.Data.Sqlite;
using Naqel.Application;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Server.Tests;

// The contracts: adding transfers, what they do and say as they run, and several at once
public sealed partial class NaqelContractTests
{
    [Fact]
    public async Task A_file_added_as_a_transfer_lands_in_a_folder_location_and_the_events_tell_each_step()
    {
        var naqel = await StartAsync();
        await using var events = new EventRecorder(naqel);
        await FolderAsync(naqel, "downloads", Downloads);
        var file = WriteFile("in/a.txt", "hello");

        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(file)) { Destination = ToDownloads, Labels = ["docs"] }, Token);

        await events.WaitForAsync<TransferChanged>(e => e.Transfer.Id == transfer.Id && e.Kind == TransferEventKind.Completed, "the transfer completed");
        Assert.Equal("hello", File.ReadAllText(Path.Combine(Downloads, "a.txt")));
        var done = await naqel.Transfers.GetAsync(transfer.Id, Token);
        Assert.Equal(TransferStatus.Completed, done.State);
        Assert.Equal(["docs"], done.Labels);
        Assert.Equal([transfer.Id], (await naqel.Transfers.ListAsync(Token)).Select(j => j.Id));
        var kinds = events.Events.OfType<TransferChanged>().Where(e => e.Transfer.Id == transfer.Id).Select(e => e.Kind).ToList();
        Assert.Equal(TransferEventKind.Added, kinds[0]);
        Assert.Contains(TransferEventKind.Started, kinds);
        Assert.Single(events.Events.OfType<LocationsChanged>());
    }

    [Fact]
    public async Task A_running_transfers_progress_is_reported_a_few_times_a_second()
    {
        var slow = new SlowResolver();
        slow.Sources["big.bin"] = new SlowSource(new byte[256 * 1024], "big.bin", TimeSpan.FromMilliseconds(2));
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.slow", registry => registry.AddResolver(new TransferResolver { Sources = slow })));
        await using var events = new EventRecorder(naqel);
        await FolderAsync(naqel, "downloads", Downloads);

        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("slow:big.bin")) { Destination = ToDownloads }, Token);

        await events.WaitForAsync<TransfersProgressed>(e => e.Transfers.Any(p => p.TransferId == transfer.Id && p.Progress.Transferred > 0), "progress was reported");
        await CompletedAsync(naqel, transfer.Id);
        Assert.Equal(256 * 1024, new FileInfo(Path.Combine(Downloads, "big.bin")).Length);
    }

    [Fact]
    public async Task How_fast_the_transfers_went_together_is_kept_and_falls_to_nothing_when_the_last_one_goes()
    {
        var slow = new SlowResolver();
        slow.Sources["big.bin"] = new SlowSource(new byte[4 * 1024 * 1024], "big.bin", TimeSpan.FromMilliseconds(20));
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.slow", registry => registry.AddResolver(new TransferResolver { Sources = slow })));
        await FolderAsync(naqel, "downloads", Downloads);
        Assert.Empty(await naqel.Transfers.GetSpeedHistoryAsync(Token));

        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("slow:big.bin")) { Destination = ToDownloads }, Token);

        var moving = await SpeedAsync(naqel, speed => speed > 0);
        Assert.InRange(DateTimeOffset.UtcNow - moving.Time, TimeSpan.Zero, TimeSpan.FromMinutes(1));
        // Removed while it runs, it reports nothing any more
        await naqel.Transfers.RemoveAsync(transfer.Id, cancellationToken: Token);
        await SpeedAsync(naqel, speed => speed == 0);
    }

    // The last of the speeds, once it's as asked for
    private static async Task<SpeedSample> SpeedAsync(INaqel naqel, Func<double, bool> isIt)
    {
        while (true)
        {
            if ((await naqel.Transfers.GetSpeedHistoryAsync(Token)).LastOrDefault() is { } last && isIt(last.BytesPerSecond))
            {
                return last;
            }
            await Task.Delay(10, Token);
        }
    }

    [Fact]
    public async Task A_transfer_without_a_destination_goes_to_the_default_one_and_without_either_it_isnt_added()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var file = WriteFile("in/a.txt", "hello");

        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(file)), Token)));
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { DefaultDestination = ToDownloads }, Token);
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(file)), Token);

        Assert.Equal(ToDownloads, transfer.Destination);
        await CompletedAsync(naqel, transfer.Id);
    }

    [Fact]
    public async Task A_transfer_that_doesnt_say_how_many_connections_it_uses_gets_the_settings_and_keeps_them()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var plain = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = ToDownloads, Limits = new TransferLimits { MaxBytesPerSecond = 10 } }, Token);
        var own = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/b.txt", "b"))) { Destination = ToDownloads, Limits = new TransferLimits { MaxConnections = 1 } }, Token);
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { ConnectionsPerTransfer = 0 }, Token)));
        await naqel.Settings.SetAsync(new NaqelSettings { ConnectionsPerTransfer = 8 }, Token);
        var later = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/c.txt", "c"))) { Destination = ToDownloads }, Token);

        Assert.Equal((4, 10L), (plain.Limits.MaxConnections, plain.Limits.MaxBytesPerSecond));
        Assert.Equal(1, own.Limits.MaxConnections);
        Assert.Equal(8, later.Limits.MaxConnections);
        Assert.Equal(4, (await naqel.Transfers.GetAsync(plain.Id, Token)).Limits.MaxConnections);
    }

    [Fact]
    public async Task A_transfer_that_doesnt_say_what_to_do_with_a_file_thats_there_gets_the_setting_and_keeps_it()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        Directory.CreateDirectory(Downloads);
        File.WriteAllText(Path.Combine(Downloads, "a.txt"), "there");
        var file = new Uri(WriteFile("in/a.txt", "new"));
        Assert.Equal(TransferWriteMode.KeepBoth, (await naqel.Settings.GetAsync(Token)).WriteMode);

        var kept = await naqel.Transfers.AddAsync(new AddTransferRequest(file) { Destination = ToDownloads }, Token);
        await CompletedAsync(naqel, kept.Id);
        var replaced = await naqel.Transfers.AddAsync(new AddTransferRequest(file) { Destination = ToDownloads, WriteMode = TransferWriteMode.Overwrite }, Token);
        await CompletedAsync(naqel, replaced.Id);
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { WriteMode = (TransferWriteMode)7 }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(file) { Destination = ToDownloads, WriteMode = (TransferWriteMode)7 }, Token)));
        await naqel.Settings.SetAsync(new NaqelSettings { DefaultDestination = ToDownloads, WriteMode = TransferWriteMode.Fail }, Token);
        var failing = await naqel.Transfers.AddAsync(new AddTransferRequest(file), Token);
        await Eventually.Async(() => naqel.Transfers.GetAsync(failing.Id, Token).Result.State == TransferStatus.Failed, "the transfer failed");

        Assert.Equal((TransferWriteMode.KeepBoth, TransferWriteMode.Overwrite, TransferWriteMode.Fail), (kept.WriteMode, replaced.WriteMode, failing.WriteMode));
        Assert.Equal("new", File.ReadAllText(Path.Combine(Downloads, "a.txt")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(Downloads, "a (1).txt")));
        Assert.Equal(TransferErrorKind.AlreadyExists, (await naqel.Transfers.GetAsync(failing.Id, Token)).Error!.Kind);
    }

    [Fact]
    public async Task A_plugin_adds_transfers_of_its_own_which_say_so_and_hears_why_one_cant_be_added()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await naqel.Settings.SetAsync(new NaqelSettings { DefaultDestination = null, WriteMode = TransferWriteMode.Overwrite }, Token);

        var first = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:world")) { Destination = ToDownloads, Labels = ["repeat"] }, Token);
        await CompletedAsync(naqel, first.Id);

        await Eventually.Async(() => naqel.Transfers.ListAsync(Token).Result.Count == 2, "the plugin added a transfer");
        var added = (await naqel.Transfers.ListAsync(Token))[1];
        await CompletedAsync(naqel, added.Id);
        Assert.Equal(("greeting:repeated", ToDownloads, TransferWriteMode.Overwrite), (added.Source.OriginalString, added.Destination, added.WriteMode));
        Assert.Equal(["repeated"], added.Labels);
        Assert.Equal("Naqel.TestPlugin", added.AddedBy);
        Assert.Null(first.AddedBy);
        Assert.True(File.Exists(Path.Combine(Downloads, "repeated.txt")));

        var refused = Path.Combine(Data, "plugin-data", "Naqel.TestPlugin", "refused.txt");
        await Eventually.Async(() => File.Exists(refused) && LinesOf(refused).Length == 3, "the refused ones said why");
        Assert.Equal(["TransferException", "ArgumentException", "ArgumentException"], LinesOf(refused).Select(line => line.Split(':')[0]));
        Assert.Contains("Location missing doesn't exist", LinesOf(refused)[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sites_plugin_says_how_many_transfers_run_at_once_from_it_and_others_pass_those_that_wait()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var forever = new AddTransferRequest(new Uri("greeting:forever")) { Destination = ToDownloads };

        var running = await naqel.Transfers.AddAsync(forever, Token);
        var waiting = await naqel.Transfers.AddAsync(forever, Token);
        var other = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:world")) { Destination = ToDownloads }, Token);

        await CompletedAsync(naqel, other.Id);
        Assert.Equal(TransferStatus.Queued, (await naqel.Transfers.GetAsync(waiting.Id, Token)).State);
        await naqel.Transfers.PauseAsync(running.Id, Token);
        await Eventually.Async(() => naqel.Transfers.GetAsync(waiting.Id, Token).Result.State == TransferStatus.Transferring, "the next one runs");

        // The plugin's setting lifts its limit, at once
        await naqel.Transfers.ResumeAsync(running.Id, Token);
        Assert.Equal(TransferStatus.Queued, (await naqel.Transfers.GetAsync(running.Id, Token)).State);
        await naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = "all at once" }, Token);
        await Eventually.Async(() => naqel.Transfers.GetAsync(running.Id, Token).Result.State == TransferStatus.Transferring, "both run");
        await naqel.Transfers.PauseAsync(running.Id, Token);
        await naqel.Transfers.PauseAsync(waiting.Id, Token);
    }

    [Fact]
    public async Task A_transfer_asked_to_come_back_later_waits_saying_until_when_and_why_and_resuming_tries_it_at_once()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);

        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:later")) { Destination = ToDownloads }, Token);
        async Task<TransferInfo> WaitingAsync(DateTimeOffset after)
        {
            await Eventually.Async(() => naqel.Transfers.GetAsync(transfer.Id, Token).Result.WaitsUntil > after, "the transfer waits");
            return await naqel.Transfers.GetAsync(transfer.Id, Token);
        }

        var waiting = await WaitingAsync(DateTimeOffset.MinValue);
        Assert.Equal((TransferStatus.Queued, "Come back later", TimeSpan.FromHours(1)), (waiting.State, waiting.Error!.Message, waiting.Error.RetryDelay));
        Assert.InRange(waiting.WaitsUntil!.Value, DateTimeOffset.UtcNow.AddMinutes(50), DateTimeOffset.UtcNow.AddMinutes(70));

        await naqel.Transfers.ResumeAsync(transfer.Id, Token);
        await WaitingAsync(waiting.WaitsUntil.Value);
    }

    [Fact]
    public async Task A_running_transfer_shows_what_its_engine_sees_now_each_time_its_asked()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("idle:watched")) { Destination = ToDownloads }, Token);
        Assert.Equal("idle-naqel.testplugin", transfer.Engine);
        Assert.True(Assert.Single(await naqel.Engines.ListAsync(Token), engine => engine.Name == transfer.Engine).Capabilities.TransferViews);
        await Eventually.Async(() => naqel.Transfers.GetAsync(transfer.Id, Token).Result.State == TransferStatus.Transferring, "the transfer runs");

        // Its blocks, a group with a table in it, and its facts, new each time
        var view = (await naqel.Transfers.GetViewAsync(transfer.Id, Token)).View!;
        var group = Assert.IsType<GroupBlock>(Assert.Single(view.Blocks));
        Assert.Equal(("peers", "Peers"), (group.Key, group.Title));
        var table = Assert.IsType<TableBlock>(Assert.Single(group.Blocks));
        Assert.Equal(("peers", "No peers yet"), (table.Key, table.Empty));
        Assert.Equal([("address", FactKind.Text), ("progress", FactKind.Percent)], table.Columns.Select(column => (column.Key, column.Kind)));
        var row = Assert.Single(table.Rows);
        Assert.Equal(("one", "10.0.0.1:6881", null, 0.5), (row.Id, row.Cells[0].Text, row.Cells[0].Number, row.Cells[1].Number));
        Assert.Equal(Fact.NumberOf("asked", "Asked", FactKind.Count, 1), Assert.Single(view.Facts));
        Assert.Equal(2, Assert.Single((await naqel.Transfers.GetViewAsync(transfer.Id, Token)).View!.Facts).Number);

        // The links it gets its files from too, just as they are
        var links = Assert.Single(await naqel.Transfers.GetLinksAsync(transfer.Id, Token));
        Assert.Equal(("a.bin", "a.bin"), (links.Path, links.Name));
        Assert.Equal(("https://files.test/a.bin?key=1%2F2", true), (Assert.Single(links.Links).Link.OriginalString, links.Links[0].IsDirect));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Transfers.GetLinksAsync("nothing", Token)));

        // Naqel's own engine has none to show, and a transfer that isn't there is not found
        var file = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/a.txt", "content"))) { Destination = ToDownloads }, Token);
        Assert.Null((await naqel.Transfers.GetViewAsync(file.Id, Token)).View);
        var missing = await Assert.ThrowsAsync<NaqelException>(() => naqel.Transfers.GetViewAsync("nothing", Token));
        Assert.Equal((NaqelErrorCode.NotFound, "transfers.notFound"), (missing.Code, missing.Key));
        await naqel.Transfers.RemoveAsync(transfer.Id, cancellationToken: Token);
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Transfers.GetViewAsync(transfer.Id, Token)));
    }

    [Fact]
    public async Task Several_transfers_are_added_in_one_step_and_one_that_cant_be_says_why()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);

        var results = await naqel.Transfers.AddManyAsync(
        [
            new AddTransferRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = ToDownloads, Labels = ["docs"] },
            new AddTransferRequest(new Uri("nothing://handles/this")) { Destination = ToDownloads },
            new AddTransferRequest(new Uri("relative", UriKind.Relative)) { Destination = ToDownloads },
            new AddTransferRequest(new Uri(WriteFile("in/b.txt", "b"))) { Destination = new Uri("location://nowhere/") },
            new AddTransferRequest(new Uri(WriteFile("in/c.txt", "c"))) { Destination = ToDownloads }
        ], Token);

        Assert.Equal([null, NaqelErrorCode.UnsupportedLink, NaqelErrorCode.InvalidArgument, NaqelErrorCode.InvalidArgument, null], results.Select(result => result.Error?.Code));
        Assert.Equal("transfers.linkNotAbsolute", results[2].Error!.Key);
        Assert.Equal("nowhere", results[3].Error!.Arguments["name"]);
        Assert.All(results, result => Assert.Equal(result.Error == null, result.Transfer != null));
        Assert.Equal("docs", Assert.Single(results[0].Transfer!.Labels));
        Assert.Equal([results[0].Transfer!.Id, results[4].Transfer!.Id], (await naqel.Transfers.ListAsync(Token)).Select(transfer => transfer.Id));
        await CompletedAsync(naqel, results[0].Transfer!.Id);
        await CompletedAsync(naqel, results[4].Transfer!.Id);
        Assert.Equal("c", await File.ReadAllTextAsync(Path.Combine(Downloads, "c.txt"), Token));

        // Cancelled before they're added, none is
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            naqel.Transfers.AddManyAsync([new AddTransferRequest(new Uri(WriteFile("in/d.txt", "d"))) { Destination = ToDownloads }], cancelled.Token));
        Assert.Empty(await naqel.Transfers.AddManyAsync([], Token));
        Assert.Equal(2, (await naqel.Transfers.ListAsync(Token)).Count);
    }

    [Fact]
    public async Task Several_transfers_are_paused_resumed_and_removed_in_one_step_saying_which_couldnt_be()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var results = await naqel.Transfers.AddManyAsync(
            [.. "ab".Select(name => new AddTransferRequest(new Uri(WriteFile($"in/{name}.txt", $"{name}"))) { Destination = ToDownloads })], Token);
        string[] ids = [.. results.Select(result => result.Transfer!.Id)];
        foreach (var id in ids)
        {
            await CompletedAsync(naqel, id);
        }

        var paused = await naqel.Transfers.PauseManyAsync([ids[0], "missing"], Token);
        var resumed = await naqel.Transfers.ResumeManyAsync([ids[1]], Token);

        Assert.Equal([(ids[0], NaqelErrorCode.InvalidState), ("missing", NaqelErrorCode.NotFound)], paused.Select(failure => (failure.TransferId, failure.Error.Code)));
        Assert.All(paused, failure => Assert.NotEmpty(failure.Error.Message));
        Assert.Equal([(ids[1], NaqelErrorCode.InvalidState)], resumed.Select(failure => (failure.TransferId, failure.Error.Code)));

        Assert.Empty(await naqel.Transfers.RemoveManyAsync([ids[0]], cancellationToken: Token));
        Assert.True(File.Exists(Path.Combine(Downloads, "a.txt")));
        Assert.Empty(await naqel.Transfers.RemoveManyAsync([ids[1]], deleteData: true, Token));
        Assert.False(File.Exists(Path.Combine(Downloads, "b.txt")));
        Assert.Empty(await naqel.Transfers.ListAsync(Token));
        Assert.Empty(await naqel.Transfers.PauseManyAsync([], Token));
    }

    [Fact]
    public async Task What_cant_be_done_fails_with_a_code_that_says_why()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = ToDownloads }, Token);
        await CompletedAsync(naqel, transfer.Id);

        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Transfers.GetAsync("missing", Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Transfers.PauseAsync("missing", Token)));
        Assert.Equal(NaqelErrorCode.InvalidState, await CodeOfAsync(() => naqel.Transfers.ResumeAsync(transfer.Id, Token)));
        Assert.Equal(NaqelErrorCode.UnsupportedLink, await CodeOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("nothing://handles/this")) { Destination = ToDownloads }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("relative", UriKind.Relative)) { Destination = ToDownloads }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/b.txt", "b"))) { Destination = new Uri("location://nowhere/") }, Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Prompts.RespondAsync("missing", new PromptResponse("x"), Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Accounts.SignInAsync("nobody", cancellationToken: Token)));
    }
}
