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

// The contracts: listing, moving and deleting what is in a location
public sealed partial class NaqelContractTests
{
    [Fact]
    public async Task A_locations_folders_are_listed_folders_first_with_what_a_transfer_uses_to_copy_them()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "inbox", Path.Combine(_temp, "in"));
        await FolderAsync(naqel, "downloads", Downloads);
        WriteFile("in/b.txt", "bee");
        WriteFile("in/A.txt", "a");
        WriteFile("in/photos/2026/c.jpg", "sea");

        var root = await naqel.Locations.BrowseAsync("inbox", cancellationToken: Token);
        var photos = await naqel.Locations.BrowseAsync("inbox", "photos/2026", Token);
        // A folder's content goes where the destination says, so a folder is copied into a folder of its name
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(root.Single(item => item.IsFolder).Uri) { Destination = new Uri("location://downloads/photos/") }, Token);
        await CompletedAsync(naqel, transfer.Id);

        Assert.Equal([("photos", true), ("A.txt", false), ("b.txt", false)], root.Select(item => (item.Name, item.IsFolder)));
        Assert.Equal((new Uri("location://inbox/photos/"), (long?)null), (root[0].Uri, root[0].Size));
        Assert.Equal((3L, new Uri("location://inbox/b.txt")), (root[2].Size, root[2].Uri));
        var picture = Assert.Single(photos);
        Assert.Equal(("photos/2026/c.jpg", new Uri("location://inbox/photos/2026/c.jpg")), (picture.Path, picture.Uri));
        Assert.Equal("sea", File.ReadAllText(Path.Combine(Downloads, "photos", "2026", "c.jpg")));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.BrowseAsync("inbox", "nothing", Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.BrowseAsync("inbox", "../elsewhere", Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.BrowseAsync("nowhere", cancellationToken: Token)));
    }

    private static async Task<string[]> NamesAsync(INaqel naqel, string name, string path = "") => [.. (await naqel.Locations.BrowseAsync(name, path, Token)).Select(item => item.Path)];

    [Fact]
    public async Task What_is_in_a_location_is_moved_and_renamed_and_the_transfers_that_saved_it_keep_up()
    {
        var naqel = await StartAsync();
        var location = await FolderAsync(naqel, "downloads", Downloads);
        Assert.Equal(new StorageAbilities { Resumable = true, ParallelParts = true, RandomAccess = true, LocalFolder = true, Copy = true, Move = true, Delete = true, Folders = true }, location.Abilities);
        WriteFile("in/a.txt", "a");
        WriteFile("in/deep/b.txt", "b");
        await FolderAsync(naqel, "inbox", Path.Combine(_temp, "in"));
        var copy = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("location://inbox/")) { Destination = new Uri("location://downloads/copy/") }, Token);
        await CompletedAsync(naqel, copy.Id);
        await using var events = new EventRecorder(naqel);

        // The folder it saved to, renamed into one made for it, then a file of it on its own
        var made = await naqel.Locations.CreateFolderAsync("downloads", "sorted", Token);
        var folder = await naqel.Locations.MoveAsync("downloads", new MoveItemRequest("copy", "sorted/2026 #1"), Token);
        var file = await naqel.Locations.MoveAsync("downloads", new MoveItemRequest("sorted/2026 #1/deep/b.txt", "c.txt"), Token);

        Assert.Equal(("sorted", true), (made.Path, made.IsFolder));
        Assert.Equal(("2026 #1", new Uri("location://downloads/sorted/2026%20%231/")), (folder.Name, folder.Uri));
        Assert.Equal(("c.txt", (long?)1), (file.Path, file.Size));
        Assert.Equal(["sorted", "c.txt"], await NamesAsync(naqel, "downloads"));
        var kept = await naqel.Transfers.GetAsync(copy.Id, Token);
        Assert.Equal(folder.Uri, kept.Destination);
        Assert.Equal([Path.Combine(Downloads, "sorted", "2026 #1", "a.txt"), Path.Combine(Downloads, "c.txt")], kept.Progress.Files.Select(each => each.Location));
        await events.WaitForAsync<TransferChanged>(e => e.Transfer.Id == copy.Id && e.Transfer.Destination == folder.Uri, "it said where it is now");

        // Removed with its files after a restart, both go, and nothing else
        await StopAsync(naqel);
        File.WriteAllText(Path.Combine(Downloads, "sorted", "mine.txt"), "mine");
        naqel = await StartAsync();
        await naqel.Transfers.RemoveAsync(copy.Id, deleteData: true, Token);
        Assert.Equal(["sorted/2026 #1", "sorted/mine.txt"], await NamesAsync(naqel, "downloads", "sorted"));
        Assert.Equal(["sorted"], await NamesAsync(naqel, "downloads"));
    }

    [Fact]
    public async Task What_a_transfer_not_yet_completed_uses_stays_where_it_is()
    {
        var slow = new SlowResolver();
        slow.Sources["big.bin"] = new SlowSource(new byte[1024 * 1024], "big.bin", TimeSpan.FromMilliseconds(20));
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.slow", registry => registry.AddResolver(new TransferResolver { Sources = slow })));
        await FolderAsync(naqel, "downloads", Downloads);
        WriteFile("downloads/other/a.txt", "a");
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("slow:big.bin")) { Destination = new Uri("location://downloads/films/new/") }, Token);
        await Eventually.Async(() => Directory.Exists(Path.Combine(Downloads, "films", "new")), "it saves there");

        var error = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.MoveAsync("downloads", new MoveItemRequest("films", "videos"), Token));
        Assert.Equal((NaqelErrorCode.InvalidState, "locations.inUse", "1"), (error.Code, error.Key, error.Arguments!["count"]));
        Assert.Equal("locations.inUse", await KeyOfAsync(() => naqel.Locations.TrashAsync("downloads", "films/new", Token)));
        // Paused, it still goes on there; what's beside it moves
        await naqel.Transfers.PauseAsync(transfer.Id, Token);
        Assert.Equal("locations.inUse", await KeyOfAsync(() => naqel.Locations.TrashAsync("downloads", "films", Token)));
        await naqel.Locations.MoveAsync("downloads", new MoveItemRequest("other", "films/other"), Token);
        await naqel.Transfers.RemoveAsync(transfer.Id, deleteData: true, Token);
        await naqel.Locations.MoveAsync("downloads", new MoveItemRequest("films", "videos"), Token);
        Assert.True(File.Exists(Path.Combine(Downloads, "videos", "other", "a.txt")));
    }

    [Fact]
    public async Task Deleted_things_wait_in_the_trash_until_theyre_restored_or_deleted_for_good()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await FolderAsync(naqel, "backup", Path.Combine(_temp, "backup"));
        var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri(WriteFile("in/film.mkv", "film"))) { Destination = new Uri("location://downloads/films/new/") }, Token);
        await CompletedAsync(naqel, transfer.Id);
        WriteFile("downloads/films/new/notes.txt", "notes");
        WriteFile("downloads/top.txt", "top");
        WriteFile("downloads/kept.txt", "kept");
        // What Naqel works on, where the location's folder is the one it was given for that
        WriteFile("downloads/.naqel-work/1/film.part", "part");
        Assert.Empty(await NamesAsync(naqel, "backup"));

        var film = await naqel.Locations.TrashAsync("downloads", "films/new/film.mkv", Token);
        var folder = await naqel.Locations.TrashAsync("downloads", "films/new", Token);
        await naqel.Locations.TrashAsync("downloads", "top.txt", Token);

        Assert.Equal(("film.mkv", "films/new/film.mkv", false, (long?)4), (film.Name, film.Path, film.IsFolder, film.Size));
        var trash = await naqel.Locations.ListTrashAsync("downloads", Token);
        Assert.Equal(["films/new", "films/new/film.mkv", "top.txt"], trash.Select(item => item.Path).Order(StringComparer.Ordinal));
        Assert.Equal(folder.Id, trash.Single(item => item.IsFolder).Id);
        // It shows nowhere else, isn't reached another way, and isn't copied with the location
        Assert.Equal(["films", "kept.txt"], await NamesAsync(naqel, "downloads"));
        Assert.Equal("locations.notAPath", await KeyOfAsync(() => naqel.Locations.BrowseAsync("downloads", ".naqel-trash", Token)));
        Assert.Equal("locations.notAPath", await KeyOfAsync(() => naqel.Locations.MoveAsync("downloads", new MoveItemRequest("films", ".Naqel-Trash/x"), Token)));
        Assert.Equal("locations.notAPath", await KeyOfAsync(() => naqel.Locations.TrashAsync("downloads", ".Naqel-Work", Token)));
        var copy = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("location://downloads/")) { Destination = new Uri("location://backup/") }, Token);
        await CompletedAsync(naqel, copy.Id);
        Assert.Equal(["backup/films", "backup/kept.txt"], Directory.GetFileSystemEntries(Path.Combine(_temp, "backup"), "*", SearchOption.AllDirectories).Select(entry => Path.GetRelativePath(_temp, entry).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Directory.Delete(Path.Combine(Downloads, ".naqel-work"), recursive: true);

        // Back where it was, also after a restart, but never over what's there now
        await StopAsync(naqel);
        naqel = await StartAsync();
        Assert.Equal("films/new", (await naqel.Locations.RestoreAsync("downloads", folder.Id, Token)).Path);
        WriteFile("downloads/films/new/film.mkv", "another");
        Assert.Equal("locations.pathExists", await KeyOfAsync(() => naqel.Locations.RestoreAsync("downloads", film.Id, Token)));
        File.Delete(Path.Combine(Downloads, "films", "new", "film.mkv"));
        await naqel.Locations.RestoreAsync("downloads", film.Id, Token);
        Assert.Equal(["films/new/film.mkv", "films/new/notes.txt"], await NamesAsync(naqel, "downloads", "films/new"));
        Assert.Equal("locations.notInTrash", await KeyOfAsync(() => naqel.Locations.RestoreAsync("downloads", film.Id, Token)));

        // Removed with its files, the transfer deletes its own, wherever it is
        film = await naqel.Locations.TrashAsync("downloads", "films/new/film.mkv", Token);
        await naqel.Transfers.RemoveAsync(transfer.Id, deleteData: true, Token);
        Assert.DoesNotContain(await naqel.Locations.ListTrashAsync("downloads", Token), item => item.Id == film.Id);

        var top = Assert.Single(await naqel.Locations.ListTrashAsync("downloads", Token));
        await naqel.Locations.TrashAsync("downloads", "films", Token);
        await naqel.Locations.DeleteTrashedAsync("downloads", top.Id, Token);
        Assert.Equal(["films"], (await naqel.Locations.ListTrashAsync("downloads", Token)).Select(item => item.Path));
        await naqel.Locations.EmptyTrashAsync("downloads", Token);
        Assert.Empty(await naqel.Locations.ListTrashAsync("downloads", Token));
        Assert.Equal(["kept.txt"], Directory.GetFileSystemEntries(Downloads).Select(Path.GetFileName));
    }

    [Fact]
    public async Task What_cant_be_done_with_a_locations_files_says_why()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        WriteFile("downloads/a.txt", "a");
        WriteFile("downloads/folder/b.txt", "b");

        Assert.Equal("locations.pathExists", await KeyOfAsync(() => naqel.Locations.MoveAsync("downloads", new MoveItemRequest("a.txt", "folder"), Token)));
        Assert.Equal("locations.intoItself", await KeyOfAsync(() => naqel.Locations.MoveAsync("downloads", new MoveItemRequest("folder", "folder/deeper"), Token)));
        Assert.Equal("locations.pathNotFound", await KeyOfAsync(() => naqel.Locations.TrashAsync("downloads", "gone.txt", Token)));
        Assert.Equal("locations.pathExists", await KeyOfAsync(() => naqel.Locations.CreateFolderAsync("downloads", "folder", Token)));
        foreach (var path in new[] { "", "/", "../out", "folder/../../out" })
        {
            Assert.Equal("locations.notAPath", await KeyOfAsync(() => naqel.Locations.TrashAsync("downloads", path, Token)));
            Assert.Equal("locations.notAPath", await KeyOfAsync(() => naqel.Locations.MoveAsync("downloads", new MoveItemRequest("a.txt", path), Token)));
        }
        // Not one of these reaches anything else, such as the location itself
        foreach (var id in new[] { "nothing", "", ".", "..", "20260101000000-1-0123abcd", "20260101000000-1-0123abcd/../.." })
        {
            Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.DeleteTrashedAsync("downloads", id, Token)));
        }
        Assert.Equal("downloads", Assert.Single(await naqel.Locations.ListAsync(Token)).Name);
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.ListTrashAsync("nowhere", Token)));
        Assert.Equal("a.txt", (await naqel.Locations.MoveAsync("downloads", new MoveItemRequest("a.txt", "a.txt"), Token)).Path);
        Assert.Equal(["folder", "a.txt"], await NamesAsync(naqel, "downloads"));
    }

    [Fact]
    public async Task A_transfer_moves_a_folder_to_another_location_or_says_why_it_cant()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await FolderAsync(naqel, "archive", Path.Combine(_temp, "archive"));
        WriteFile("downloads/a.txt", "a");
        WriteFile("downloads/folder/b.txt", "b");
        var folder = new Uri("location://downloads/folder/");
        Task<TransferInfo> MoveAsync(Uri from, Uri? to, string within = "") => naqel.Transfers.AddAsync(new AddTransferRequest(from) { Destination = to, Folder = within, Move = true }, Token);

        Assert.Equal("transfers.moveFrom", await KeyOfAsync(() => MoveAsync(ToDownloads, new Uri("location://archive/"))));
        Assert.Equal("transfers.moveFrom", await KeyOfAsync(() => MoveAsync(new Uri("location://downloads/.naqel-trash/x/"), new Uri("location://archive/"))));
        Assert.Equal("transfers.moveFrom", await KeyOfAsync(() => MoveAsync(new Uri(WriteFile("in/c.txt", "c")), ToDownloads)));
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { DefaultDestination = ToDownloads }, Token);
        Assert.Equal("transfers.moveTo", await KeyOfAsync(() => MoveAsync(folder, to: null)));
        Assert.Equal("locations.intoItself", await KeyOfAsync(() => MoveAsync(folder, folder, "deeper")));
        Assert.Equal("transfers.moveNowhere", await KeyOfAsync(() => MoveAsync(folder, ToDownloads, "folder")));
        Assert.Equal("transfers.copyIntoItself", await KeyOfAsync(() => naqel.Transfers.AddAsync(new AddTransferRequest(folder) { Destination = folder, Folder = "deeper" }, Token)));
        Assert.Equal("transfers.moveNowhere", await KeyOfAsync(() => MoveAsync(new Uri("location://downloads/a.txt"), ToDownloads)));

        var transfer = await MoveAsync(folder, new Uri("location://archive/"), "folder");
        Assert.True(transfer.Move);
        await CompletedAsync(naqel, transfer.Id);
        Assert.Equal("b", File.ReadAllText(Path.Combine(_temp, "archive", "folder", "b.txt")));
        Assert.Equal(["a.txt"], await NamesAsync(naqel, "downloads"));
        await naqel.Transfers.RemoveAsync(transfer.Id, deleteData: true, Token);
        Assert.Equal(["folder/b.txt"], await NamesAsync(naqel, "archive", "folder"));
    }
}
