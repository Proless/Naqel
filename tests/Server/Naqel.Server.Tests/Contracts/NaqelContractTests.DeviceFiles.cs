using System.Text.Json;
using Microsoft.Data.Sqlite;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Server.Tests;

// The contracts: files of the user's device, sent as they are read
public sealed partial class NaqelContractTests
{
    [Fact]
    public async Task A_file_from_the_users_device_is_kept_for_its_transfer_and_gone_with_it()
    {
        InstallTestPlugin();
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        string[] Kept() => Directory.GetFiles(Path.Combine(Data, "stored-files"), "*", SearchOption.AllDirectories);

        var kept = await naqel.Transfers.StoreFileAsync("my torrent #1.torrent", new MemoryStream("seven"u8.ToArray()), Token);
        Assert.Equal("my torrent #1.torrent", Path.GetFileName(Assert.Single(Kept())));
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(kept.Link) { Destination = ToDownloads, Resolver = "courier" }, Token);
        await CompletedAsync(naqel, transfer.Id);
        Assert.Equal("Brought seven", await File.ReadAllTextAsync(Path.Combine(Downloads, "brought.txt"), Token));

        // Where they are is no location of the user's, to list, save to or name one after
        Assert.Equal(["downloads"], (await naqel.Locations.ListAsync(Token)).Select(location => location.Name));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.BrowseAsync(kept.Link.Host, cancellationToken: Token)));
        Assert.Equal("transfers.noSuchLocation", await KeyOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("greeting:world")) { Destination = new Uri($"location://{kept.Link.Host}/") }, Token)));
        Assert.Equal(NaqelErrorCode.AlreadyExists, await CodeOfAsync(() => FolderAsync(naqel, kept.Link.Host, Downloads)));

        await naqel.Transfers.RemoveAsync(transfer.Id, cancellationToken: Token);
        await Eventually.Async(() =>
        {
            try
            {
                return Kept().Length == 0;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException)
            {
                // Its folder is just being deleted, which Windows then lets no one look into
                return false;
            }
        }, "it's gone with its transfer");

        Assert.Equal((NaqelErrorCode.UnsupportedLink, "transfers.fileNotTaken"), await RefusedAsync("notes.txt", 10));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "transfers.fileName"), await RefusedAsync("../up.torrent", 10));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "transfers.fileTooBig"), await RefusedAsync("big.torrent", 20_000_001));
        Assert.Empty(Kept());

        async Task<(NaqelErrorCode, string?)> RefusedAsync(string name, int length)
        {
            var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Transfers.StoreFileAsync(name, new MemoryStream(new byte[length]), Token));
            return (refused.Code, refused.Key);
        }
    }

    // Random, so that no part can stand in for another
    private byte[] WriteRandom(string path, int length)
    {
        var content = new byte[length];
        new Random(length).NextBytes(content);
        File.WriteAllBytes(WriteFile(path, ""), content);
        return content;
    }

    private string[] Announced() => Directory.GetFiles(Path.Combine(Data, "device-files"), "*", SearchOption.AllDirectories);

    [Fact]
    public async Task Files_and_folders_of_the_users_device_arrive_as_they_are_without_being_kept_in_between()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        var film = WriteRandom("device/film #1.mkv", 20_000_000);
        var photo = WriteRandom("device/Trip/day 1/a.jpg", 300_000);
        WriteFile("device/Trip/empty.txt", "");
        await using var sender = new DeviceFileSender(naqel.DeviceFiles);

        var added = await sender.AddAsync([Path.Combine(_temp, "device", "film #1.mkv"), Path.Combine(_temp, "device", "Trip")], Token);
        Assert.Equal([("film #1.mkv", false, 1), ("Trip", true, 2)], added.Select(files => (files.Name, files.IsFolder, files.Files.Count)));
        var transfers = new List<TransferInfo>();
        foreach (var files in added)
        {
            transfers.Add(await naqel.Transfers.AddAsync(new AddTransferRequest(files.Link) { Destination = ToDownloads, Folder = files.IsFolder ? files.Name : "" }, Token));
        }
        foreach (var transfer in transfers)
        {
            await CompletedAsync(naqel, transfer.Id);
        }

        Assert.Equal(film, await File.ReadAllBytesAsync(Path.Combine(Downloads, "film #1.mkv"), Token));
        Assert.Equal(photo, await File.ReadAllBytesAsync(Path.Combine(Downloads, "Trip", "day 1", "a.jpg"), Token));
        Assert.Equal(0, new FileInfo(Path.Combine(Downloads, "Trip", "empty.txt")).Length);
        // Only what they are, not what's in them
        Assert.InRange(Announced().Sum(path => new FileInfo(path).Length), 1, 2_000);

        // They're no location of the user's, to list, save to or name one after
        var link = added[0].Link;
        Assert.Equal(["downloads"], (await naqel.Locations.ListAsync(Token)).Select(location => location.Name));
        Assert.Equal("transfers.noSuchLocation", await KeyOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(link) { Destination = new Uri($"location://{link.Host}/") }, Token)));
        Assert.Equal(NaqelErrorCode.AlreadyExists, await CodeOfAsync(() => FolderAsync(naqel, link.Host, Downloads)));

        await naqel.Transfers.RemoveAsync(transfers[0].Id, cancellationToken: Token);
        await Eventually.Async(() => Announced().Length == 1, "it's forgotten with its transfer");
        Assert.Equal([added[0].Id], (await naqel.DeviceFiles.NextAsync(new NextDeviceRangeRequest([added[0].Id, added[1].Id]), Token)).Forgotten);
        Assert.Equal("deviceFiles.notFound", await KeyOfAsync(() => naqel.DeviceFiles.GetAsync(added[0].Id, Token)));
    }

    [Fact]
    public async Task Only_what_was_asked_for_is_taken_of_a_file_of_the_users_device_and_what_broke_off_is_asked_for_again()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        var content = WriteRandom("device/a.bin", 12_000_000);
        var files = Assert.Single(await naqel.DeviceFiles.AddAsync(new AddDeviceFilesRequest([new DeviceFile("a.bin", content.Length)]), Token));
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(files.Link) { Destination = ToDownloads, Limits = new TransferLimits { MaxConnections = 1 } }, Token);
        Task Send(long offset, int length) => naqel.DeviceFiles.SendAsync(files.Id, 0, offset, new MemoryStream(content, (int)offset, length), Token);
        async Task<DeviceRange> NextAsync() => (await naqel.DeviceFiles.NextAsync(new NextDeviceRangeRequest([files.Id]), Token)).Range!;

        Assert.Equal(new DeviceRange(files.Id, 0, 0, 8_000_000), await NextAsync());
        Assert.Equal("deviceFiles.notWanted", await KeyOfAsync(() => Send(offset: 5, length: 10)));
        Assert.Equal("deviceFiles.incomplete", await KeyOfAsync(() => Send(offset: 0, length: 3_000_000)));
        Assert.Equal(new DeviceRange(files.Id, 0, 3_000_000, 8_000_000), await NextAsync());
        // What's after the range isn't the file's, and isn't taken
        await naqel.DeviceFiles.SendAsync(files.Id, 0, 3_000_000, new MemoryStream([.. content[3_000_000..11_000_000], .. new byte[100_000]]), Token);
        Assert.Equal(new DeviceRange(files.Id, 0, 11_000_000, 1_000_000), await NextAsync());
        await Send(offset: 11_000_000, length: 1_000_000);
        await CompletedAsync(naqel, transfer.Id);

        Assert.Equal("deviceFiles.notWanted", await KeyOfAsync(() => Send(offset: 0, length: 10)));
        Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(Downloads, "a.bin"), Token));
    }

    [Fact]
    public async Task A_transfer_waits_for_the_users_device_and_goes_on_where_it_was_after_a_restart()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        var content = WriteRandom("device/a.bin", 20_000_000);
        var path = Path.Combine(_temp, "device", "a.bin");
        DeviceFiles files;
        await using (var announcing = new DeviceFileSender(naqel.DeviceFiles))
        {
            files = Assert.Single(await announcing.AddAsync([path], Token));
        }
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(files.Link) { Destination = ToDownloads, Limits = new TransferLimits { MaxConnections = 1 } }, Token);

        // One part, and then nobody is there anymore
        var next = new NextDeviceRangeRequest([files.Id]);
        Assert.Equal(0, (await naqel.DeviceFiles.NextAsync(next, Token)).Range!.Offset);
        await naqel.DeviceFiles.SendAsync(files.Id, 0, 0, new MemoryStream(content, 0, 8_000_000), Token);
        await naqel.DeviceFiles.NextAsync(new NextDeviceRangeRequest([files.Id]) { IsLeaving = true }, Token);
        var waiting = await WaitingAsync(naqel, transfer.Id);
        Assert.Equal(("naqel.deviceFiles.absent", "Waiting for your device"), (waiting.Error!.Key, waiting.Error.Message));

        await StopAsync(naqel);
        naqel = await StartAsync(localFiles: false);
        Assert.Equal("naqel.deviceFiles.absent", (await WaitingAsync(naqel, transfer.Id)).Error!.Key);

        // Another file, or none, isn't what it was
        await using var sender = new DeviceFileSender(naqel.DeviceFiles);
        Assert.False(await sender.ContinueAsync(files.Id, WriteFile("other/a.bin", "other"), Token));
        Assert.False(await sender.ContinueAsync(files.Id, Path.Combine(_temp, "gone", "a.bin"), Token));

        Assert.Equal(8_000_000, (await naqel.DeviceFiles.NextAsync(next, Token)).Range!.Offset);
        await naqel.DeviceFiles.SendAsync(files.Id, 0, 8_000_000, new MemoryStream(content, 8_000_000, 8_000_000), Token);
        Assert.True(await sender.ContinueAsync(files.Id, path, Token));
        await CompletedAsync(naqel, transfer.Id);
        Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(Downloads, "a.bin"), Token));
    }

    [Fact]
    public async Task A_transfer_waits_for_a_device_that_went_without_a_word_and_nobody_else_is_asked_for_what_one_is_sending()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        var files = Assert.Single(await naqel.DeviceFiles.AddAsync(new AddDeviceFilesRequest([new DeviceFile("a.txt", 5)]), Token));
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(files.Link) { Destination = ToDownloads }, Token);
        var next = new NextDeviceRangeRequest([files.Id]);
        var range = (await naqel.DeviceFiles.NextAsync(next, Token)).Range!;

        // Longer than one asked for may take to begin, as behind a proxy that takes it all in first, and than a device may be away
        AppOf(naqel).Device.LongestAbsence = TimeSpan.FromSeconds(5);
        using (var asking = CancellationTokenSource.CreateLinkedTokenSource(Token))
        {
            var sender = naqel.DeviceFiles.NextAsync(next with { Sending = [range] }, asking.Token);
            await Task.Delay(TimeSpan.FromSeconds(17), Token);
            Assert.False(sender.IsCompleted);
            await asking.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sender);
        }
        Assert.Equal(range, (await naqel.DeviceFiles.NextAsync(next, Token)).Range);

        Assert.Equal("naqel.deviceFiles.absent", (await WaitingAsync(naqel, transfer.Id)).Error!.Key);
    }

    [Fact]
    public async Task What_a_device_was_asked_for_but_never_got_is_asked_for_again_at_once()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        var files = Assert.Single(await naqel.DeviceFiles.AddAsync(new AddDeviceFilesRequest([new DeviceFile("a.txt", 5)]), Token));
        var next = new NextDeviceRangeRequest([files.Id]) { SenderId = "page" };

        // One that no longer waits for the answer to its first question, as the server may see late, gets it with the second
        var first = naqel.DeviceFiles.NextAsync(next, Token);
        await Task.Delay(200, Token);
        var second = naqel.DeviceFiles.NextAsync(next, Token);
        Assert.Null((await first.WaitAsync(TimeSpan.FromSeconds(10), Token)).Range);
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(files.Link) { Destination = ToDownloads }, Token);
        var range = (await second.WaitAsync(TimeSpan.FromSeconds(10), Token)).Range!;

        Assert.Equal(range, (await naqel.DeviceFiles.NextAsync(next, Token).WaitAsync(TimeSpan.FromSeconds(10), Token)).Range);
        // Not while it says it's sending it, nor somebody else
        var sending = naqel.DeviceFiles.NextAsync(next with { Sending = [range] }, Token);
        var other = naqel.DeviceFiles.NextAsync(next with { SenderId = "other" }, Token);
        await Task.Delay(1000, Token);
        Assert.False(sending.IsCompleted || other.IsCompleted);
        await naqel.DeviceFiles.SendAsync(files.Id, 0, 0, new MemoryStream("hello"u8.ToArray()), Token);
        await CompletedAsync(naqel, transfer.Id);
    }

    [Fact]
    public async Task A_file_that_changed_on_the_users_device_fails_its_transfer()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        await using var sender = new DeviceFileSender(naqel.DeviceFiles);
        var files = Assert.Single(await sender.AddAsync([WriteFile("device/notes.txt", "before")], Token));
        WriteFile("device/notes.txt", "afterwards");

        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(files.Link) { Destination = ToDownloads }, Token);

        await Eventually.Async(() => naqel.Transfers.GetAsync(transfer.Id, Token).Result.State == TransferStatus.Failed, "the transfer fails");
        var error = (await naqel.Transfers.GetAsync(transfer.Id, Token)).Error!;
        Assert.Equal(("naqel.deviceFiles.changed", "notes.txt was changed, moved or deleted on your device"), (error.Key, error.Message));
    }

    [Fact]
    public async Task Files_of_the_users_device_are_checked_when_theyre_announced_and_forgotten_after_a_day_without_a_transfer()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        Task<IReadOnlyList<DeviceFiles>> AddAsync(params DeviceFile[] files) => naqel.DeviceFiles.AddAsync(new AddDeviceFilesRequest(files), Token);

        Assert.Equal("deviceFiles.none", await KeyOfAsync(() => AddAsync()));
        foreach (var path in new[] { "", "../up.txt", "/etc/passwd", "a/../../b", @"a\b", "a//b" })
        {
            Assert.Equal("deviceFiles.path", await KeyOfAsync(() => AddAsync(new DeviceFile(path, 1))));
        }
        Assert.Equal("deviceFiles.size", await KeyOfAsync(() => AddAsync(new DeviceFile("a", -1))));
        Assert.Equal("deviceFiles.samePath", await KeyOfAsync(() => AddAsync(new DeviceFile("a", 1), new DeviceFile("a", 1))));
        Assert.Equal("deviceFiles.samePath", await KeyOfAsync(() => AddAsync(new DeviceFile("a/b", 1), new DeviceFile("a", 1))));
        Assert.Empty(Announced());

        var added = await AddAsync(new DeviceFile("used.txt", 1), new DeviceFile("unused.txt", 1), new DeviceFile("new.txt", 1));
        Assert.Equal(3, added.Count);
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(added[0].Link) { Destination = ToDownloads }, Token);
        await StopAsync(naqel);
        foreach (var files in added.Take(2))
        {
            var kept = Path.Combine(Data, "device-files", files.Id + ".json");
            var json = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(kept, Token))!;
            json["addedAt"] = DateTimeOffset.UtcNow.AddDays(-2);
            await File.WriteAllTextAsync(kept, json.ToJsonString(), Token);
        }
        naqel = await StartAsync(localFiles: false);

        Assert.Equal([added[0].Id + ".json", added[2].Id + ".json"], Announced().Select(path => Path.GetFileName(path)).OrderBy(name => name != added[0].Id + ".json"));
        Assert.Equal("naqel.deviceFiles.absent", (await WaitingAsync(naqel, transfer.Id)).Error!.Key);
    }
}
