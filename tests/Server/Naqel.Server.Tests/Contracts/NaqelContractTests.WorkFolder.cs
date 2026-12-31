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

// The contracts: where Naqel works before it saves, and shares that are not there
public sealed partial class NaqelContractTests
{
    [Fact]
    public async Task A_location_whose_share_isnt_mounted_keeps_transfers_waiting_and_saves_nothing_below_until_its_used_without()
    {
        WriteFile("in/a.txt", "content");
        var naqel = await StartAsync();
        await FolderAsync(naqel, "in", Path.Combine(_temp, "in"));
        await naqel.Locations.AddAsync(new AddLocationRequest("nas", NaqelApp.FolderKind) { Title = "Films", Settings = new Dictionary<string, string> { ["path"] = Downloads } }, Token);
        Assert.Null((await naqel.Locations.GetDetailsAsync("nas", Token)).Missing);
        await StopAsync(naqel);
        // It was on a share when Naqel last saw it, which this folder isn't on
        var was = JsonSerializer.Serialize(new FolderMounts.HeldBy(new FileStorage(Downloads).Root, "/mnt/nas", "nas:/films", "nfs4", Apart: true));
        Assert.Single(await DatabaseColumnAsync($"UPDATE Settings SET Value = '{was}' WHERE Scope = 'naqel.mounts' AND Key = 'nas' RETURNING Key"));

        naqel = await StartAsync();
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("location://in/a.txt")) { Destination = new Uri("location://nas/") }, Token);
        await Eventually.Async(() => naqel.Transfers.GetAsync(transfer.Id, Token).Result.Error != null, "the transfer says what it waits for");

        var waiting = await naqel.Transfers.GetAsync(transfer.Id, Token);
        Assert.Equal((TransferStatus.Queued, null, "naqel.locations.missing"), (waiting.State, waiting.WaitsUntil, waiting.Error!.Key));
        Assert.Equal("Location Films is unavailable: nas:/films isn't mounted", waiting.Error.Message);
        Assert.Equal(new Dictionary<string, string> { ["backend"] = "nas:/films", ["name"] = "Films" }, waiting.Error.Arguments);
        var details = await naqel.Locations.GetDetailsAsync("nas", Token);
        Assert.Equal(("nas:/films", false, null), (details.Missing, details.Silent, details.Available));
        Assert.Equal("locations.missing", await KeyOfAsync(() => naqel.Locations.BrowseAsync("nas", cancellationToken: Token)));
        Assert.Equal("locations.missing", await KeyOfAsync(() => naqel.Locations.TestAsync("nas", Token)));
        Assert.False(Directory.Exists(Downloads));

        // The user goes on with the folder as it is
        details = await naqel.Locations.UseWithoutMountAsync("nas", Token);

        Assert.Null(details.Missing);
        Assert.NotNull(details.Available);
        await CompletedAsync(naqel, transfer.Id);
        Assert.Equal("content", await File.ReadAllTextAsync(Path.Combine(Downloads, "a.txt"), Token));
    }

    // An engine that works in a folder, as yt-dlp does, whose transfers go on after a restart
    private readonly FakeEngine _videos = new("videos", "video") { Needs = StorageNeeds.LocalFolder };

    private BuiltInPlugin Videos => new("test.videos", registry => registry.AddEngine(_videos));

    private string Work => Path.Combine(Data, "work");

    // What each Naqel has a folder of its own in, in a work folder the user names
    private const string NaqelsOwn = ".naqel-work";

    private static async Task<string> VideoAsync(INaqel naqel) =>
        (await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri($"video:{Guid.NewGuid():N}")) { Destination = ToDownloads }, Token)).Id;

    // Where a video's transfer works, with what it has written there
    private async Task<string> DownloadAsync(string transfer)
    {
        await Eventually.Async(() => _videos.Transfers.Any(each => each.Request.TransferId == transfer), "the engine has the transfer");
        var files = await _videos.Host!.OpenFilesAsync(_videos.Transfer(transfer).Request, Token);
        using (await files.ReserveAsync(4, Token))
        {
            await File.WriteAllTextAsync(Path.Combine(files.WorkFolder, "part"), "part", Token);
        }
        return files.WorkFolder;
    }

    [Fact]
    public async Task Another_work_folder_is_tried_and_kept_for_new_transfers_while_those_before_finish_where_they_are()
    {
        var disk = Path.Combine(_temp, "disk");
        var others = Directory.CreateDirectory(Path.Combine(disk, NaqelsOwn, "another"));
        var naqel = await StartAsync(builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);
        var info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((Work, WorkFolderSource.Default, 10_000_000_000, 0, null), (info.Path, info.Source, info.Limit, info.Used, info.Problem));
        Assert.Equal((Work, 10_000_000_000), (info.StartedWith, info.LimitStartedWith));
        Assert.True(info.Available > 0 && info.Total >= info.Available);
        var first = await VideoAsync(naqel);
        Assert.Equal(Path.Combine(Work, first), await DownloadAsync(first));

        var tried = await naqel.Settings.TestWorkFolderAsync(disk + Path.DirectorySeparatorChar, Token);

        Assert.Equal((disk, null), (tried.Path, tried.Missing));
        Assert.True(tried.Available > 0 && tried.Total >= tried.Available);
        Assert.Equal([others.FullName], Directory.GetFileSystemEntries(disk, "*", SearchOption.AllDirectories).Where(path => Path.GetFileName(path) != NaqelsOwn));

        var kept = await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { WorkFolder = disk + Path.DirectorySeparatorChar, WorkFolderLimit = 1000 }, Token);

        Assert.Equal((disk, 1000), (kept.WorkFolder, kept.WorkFolderLimit));
        info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((disk, WorkFolderSource.Settings, 1000, 0), (info.Path, info.Source, info.Limit, info.Used));
        Assert.Equal((Work, 10_000_000_000), (info.StartedWith, info.LimitStartedWith));
        var second = await VideoAsync(naqel);
        var there = await DownloadAsync(second);
        // In a folder of this Naqel's own, beside the other's
        Assert.Equal((Path.Combine(disk, NaqelsOwn), second), (Path.GetDirectoryName(Path.GetDirectoryName(there)), Path.GetFileName(there)));
        Assert.Equal(4, (await naqel.Settings.GetWorkFolderAsync(Token)).Used);

        // After a restart each goes on where it is
        await StopAsync(naqel);
        naqel = await StartAsync(builtIns: Videos);
        Assert.Equal(Path.Combine(Work, first), await DownloadAsync(first));
        Assert.Equal(there, await DownloadAsync(second));
        await naqel.Transfers.RemoveAsync(first, cancellationToken: Token);
        await Eventually.Async(() => !Directory.Exists(Work), "the one before is deleted with the last that used it");

        // Back to the one it had
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { WorkFolder = null, WorkFolderLimit = null }, Token);
        info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((Work, WorkFolderSource.Default, 10_000_000_000), (info.Path, info.Source, info.Limit));
        await naqel.Transfers.RemoveAsync(second, cancellationToken: Token);
        await Eventually.Async(() => !Directory.Exists(Path.GetDirectoryName(there)), "what's this Naqel's there is gone");
        Assert.True(others.Exists);
        await naqel.Locations.RemoveAsync("downloads", Token);
        await StopAsync(naqel);
        await StartAsync(builtIns: Videos);
        Assert.Equal(["[]"], await DatabaseColumnAsync("SELECT Value FROM Settings WHERE Key = 'workFolders'"));
        Assert.Empty(await DatabaseColumnAsync("SELECT Value FROM Settings WHERE Scope = 'naqel.workFolderMounts'"));
    }

    [Fact]
    public async Task When_the_work_folder_is_used_is_as_it_was_started_until_its_chosen_and_holds_at_once()
    {
        var naqel = await StartAsync(builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);
        var video = await VideoAsync(naqel);
        await DownloadAsync(video);
        var files = await _videos.Host!.OpenFilesAsync(_videos.Transfer(video).Request, Token);
        var before = await naqel.Settings.GetAsync(Token);
        var info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((null, WorkFolderUse.WhenNeeded, WorkFolderUse.WhenNeeded, false), (before.WorkFolderUse, info.Use, info.UseStartedWith, files.PrefersWorkFolder));

        await naqel.Settings.SetAsync(before with { WorkFolderUse = WorkFolderUse.WhenThereIsRoom }, Token);

        info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((WorkFolderUse.WhenThereIsRoom, WorkFolderUse.WhenNeeded, true), (info.Use, info.UseStartedWith, files.PrefersWorkFolder));
        Assert.Equal("settings.workFolderUse", await KeyOfAsync(() => naqel.Settings.SetAsync(before with { WorkFolderUse = (WorkFolderUse)7 }, Token)));

        // It's kept, also where Naqel is started with another
        await StopAsync(naqel);
        naqel = await StartAsync(builtIns: Videos);
        Assert.Equal(WorkFolderUse.WhenThereIsRoom, (await naqel.Settings.GetWorkFolderAsync(Token)).Use);
        await DownloadAsync(video);
        Assert.True((await _videos.Host!.OpenFilesAsync(_videos.Transfer(video).Request, Token)).PrefersWorkFolder);
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { WorkFolderUse = null }, Token);
        Assert.Equal(WorkFolderUse.WhenNeeded, (await naqel.Settings.GetWorkFolderAsync(Token)).Use);
    }

    [Fact]
    public async Task What_goes_to_a_folder_of_this_computer_is_worked_on_there_whatever_the_limit_and_leaves_nothing()
    {
        var naqel = await StartAsync(workFolder: null, workFolderLimit: 5, builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);
        // Before there's anything there
        var first = await VideoAsync(naqel);
        Assert.Equal(Path.Combine(Work, first), await DownloadAsync(first));
        Directory.CreateDirectory(Downloads);

        var second = await VideoAsync(naqel);
        var there = await DownloadAsync(second);

        Assert.Equal((Path.Combine(Downloads, NaqelsOwn), second), (Path.GetDirectoryName(Path.GetDirectoryName(there)), Path.GetFileName(there)));
        Assert.Empty(await naqel.Locations.BrowseAsync("downloads", cancellationToken: Token));
        var files = await _videos.Host!.OpenFilesAsync(_videos.Transfer(second).Request, Token);
        (await files.ReserveAsync(1000, Token)).Dispose();
        Assert.Equal(4, (await naqel.Settings.GetWorkFolderAsync(Token)).Used);

        // After a restart each goes on where it is, also once the user does without the share it was on
        await StopAsync(naqel);
        var was = JsonSerializer.Serialize(new FolderMounts.HeldBy(new FileStorage(Downloads).Root, "/mnt/nas", "nas:/films", "nfs4", Apart: true));
        Assert.Equal(2, (await DatabaseColumnAsync($"UPDATE Settings SET Value = '{was}' WHERE Scope IN ('naqel.mounts', 'naqel.workFolderMounts') RETURNING Key")).Count);
        naqel = await StartAsync(builtIns: Videos);
        Assert.Equal("naqel.locations.missing", (await WaitingAsync(naqel, second)).Error!.Key);
        await naqel.Locations.UseWithoutMountAsync("downloads", Token);
        Assert.Equal(Path.Combine(Work, first), await DownloadAsync(first));
        Assert.Equal(there, await DownloadAsync(second));
        await naqel.Transfers.RemoveAsync(first, cancellationToken: Token);
        await naqel.Transfers.RemoveAsync(second, cancellationToken: Token);
        await Eventually.Async(() => !Directory.Exists(Path.Combine(Downloads, NaqelsOwn)), "nothing is left there");
        await StopAsync(naqel);
        await StartAsync(builtIns: Videos);
        Assert.Equal(["[]"], await DatabaseColumnAsync("SELECT Value FROM Settings WHERE Key = 'workFolders'"));
    }

    [Fact]
    public async Task A_work_folder_that_cant_be_used_isnt_kept()
    {
        var naqel = await StartAsync();
        var (gone, file, taken) = (Path.Combine(_temp, "gone"), WriteFile("file", ""), Path.Combine(_temp, "taken"));
        // Naqel can't make its own folder there
        WriteFile(Path.Combine("taken", NaqelsOwn), "");
        var before = await naqel.Settings.GetAsync(Token);

        foreach (var (path, key) in new[] { ("work", "workFolder.notAPath"), ("", "workFolder.notAPath"), (gone, "workFolder.notFound"), (file, "workFolder.notFound"), (taken, "workFolder.failed") })
        {
            Assert.Equal(key, await KeyOfAsync(() => naqel.Settings.TestWorkFolderAsync(path, Token)));
            Assert.Equal(key, await KeyOfAsync(() => naqel.Settings.SetAsync(before with { WorkFolder = path }, Token)));
        }
        Assert.Equal("settings.negativeLimit", await KeyOfAsync(() => naqel.Settings.SetAsync(before with { WorkFolderLimit = -1 }, Token)));

        Assert.False(Directory.Exists(gone));
        Assert.Null((await naqel.Settings.GetAsync(Token)).WorkFolder);
        Assert.Equal(WorkFolderSource.Default, (await naqel.Settings.GetWorkFolderAsync(Token)).Source);
    }

    [Fact]
    public async Task The_work_folder_its_started_with_is_used_at_once_until_the_user_sets_another()
    {
        var (disk, another) = (Directory.CreateDirectory(Path.Combine(_temp, "disk")).FullName, Directory.CreateDirectory(Path.Combine(_temp, "another")).FullName);
        var naqel = await StartAsync(disk, 500, builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);

        var info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((disk, WorkFolderSource.Configuration, 500, disk, 500), (info.Path, info.Source, info.Limit, info.StartedWith, info.LimitStartedWith));
        Assert.Null((await naqel.Settings.GetAsync(Token)).WorkFolder);
        Assert.StartsWith(disk, await DownloadAsync(await VideoAsync(naqel)), StringComparison.Ordinal);

        // Another limit for the same, and another folder, which has none of its own
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { WorkFolderLimit = 0 }, Token);
        info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((disk, WorkFolderSource.Configuration, null, 500), (info.Path, info.Source, info.Limit, info.LimitStartedWith));
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { WorkFolder = another, WorkFolderLimit = null }, Token);
        info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((another, WorkFolderSource.Settings, null, disk), (info.Path, info.Source, info.Limit, info.StartedWith));
        await StopAsync(naqel);

        // It's the user's, whatever Naqel is started with
        naqel = await StartAsync(workFolder: null, workFolderLimit: null, builtIns: Videos);
        Assert.Equal((another, Work), ((await naqel.Settings.GetWorkFolderAsync(Token)).Path, (await naqel.Settings.GetWorkFolderAsync(Token)).StartedWith));
    }

    [Fact]
    public async Task Transfers_wait_for_a_work_folder_that_isnt_there_which_naqel_doesnt_make()
    {
        var disk = Path.Combine(_temp, "disk");
        var naqel = await StartAsync(disk, null, builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);

        var waiting = await WaitingAsync(naqel, await VideoAsync(naqel));

        Assert.Equal(("naqel.workFolder.notFound", $"Work folder {disk} doesn't exist"), (waiting.Error!.Key, waiting.Error.Message));
        Assert.Equal(waiting.Error, (await naqel.Settings.GetWorkFolderAsync(Token)).Problem);
        Assert.False(Directory.Exists(disk));
        // Other settings can still be changed
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { MaxActiveTransfers = 7 }, Token);
        Directory.CreateDirectory(disk);
        await AppOf(naqel).Manager.CheckQueueAsync(Token);
        Assert.StartsWith(disk, await DownloadAsync(waiting.Id), StringComparison.Ordinal);
        Assert.Null((await naqel.Settings.GetWorkFolderAsync(Token)).Problem);
    }

    [Fact]
    public async Task A_work_folder_whose_share_isnt_mounted_keeps_transfers_waiting_and_has_nothing_written_below_until_its_used_without()
    {
        var disk = Directory.CreateDirectory(Path.Combine(_temp, "disk")).FullName;
        var naqel = await StartAsync(disk, null, builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);
        Assert.Null((await naqel.Settings.GetWorkFolderAsync(Token)).Problem);
        await StopAsync(naqel);
        // It was on a share when Naqel last saw it, which this folder isn't on
        var was = JsonSerializer.Serialize(new FolderMounts.HeldBy(new FileStorage(disk).Root, "/mnt/nas", "nas:/work", "nfs4", Apart: true));
        Assert.Single(await DatabaseColumnAsync($"UPDATE Settings SET Value = '{was}' WHERE Scope = 'naqel.workFolderMounts' RETURNING Key"));
        foreach (var made in Directory.GetDirectories(disk))
        {
            Directory.Delete(made, recursive: true);
        }

        naqel = await StartAsync(disk, null, builtIns: Videos);
        var waiting = await WaitingAsync(naqel, await VideoAsync(naqel));

        Assert.Equal(("naqel.workFolder.missing", $"Work folder {disk} is unavailable: nas:/work isn't mounted"), (waiting.Error!.Key, waiting.Error.Message));
        var info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((waiting.Error, null), (info.Problem, info.Available));
        Assert.Equal("workFolder.missing", await KeyOfAsync(() => naqel.Settings.TestWorkFolderAsync(disk, Token)));
        Assert.Empty(Directory.GetFileSystemEntries(disk));

        // The user goes on with the folder as it is
        var details = await naqel.Settings.UseWorkFolderWithoutMountAsync(disk, Token);

        Assert.Equal((disk, null), (details.Path, details.Missing));
        Assert.StartsWith(disk, await DownloadAsync(waiting.Id), StringComparison.Ordinal);
        Assert.Null((await naqel.Settings.GetWorkFolderAsync(Token)).Problem);
    }

    private static async Task<TransferInfo> WaitingAsync(INaqel naqel, string transfer)
    {
        // The engine tries again by itself first, for about ten seconds in all
        await Eventually.Async(() => naqel.Transfers.GetAsync(transfer, Token).Result.Error != null, () => "the transfer says what it waits for", TimeSpan.FromSeconds(60));
        var waiting = await naqel.Transfers.GetAsync(transfer, Token);
        Assert.Equal((TransferStatus.Queued, null), (waiting.State, waiting.WaitsUntil));
        return waiting;
    }
}
