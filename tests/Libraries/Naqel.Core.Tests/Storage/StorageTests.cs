using System.Runtime.InteropServices;
using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Storage;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// What every storage does alike, so whoever uses one needn't know which: listing, describing, reading, writing in each
/// mode, and whatever its <see cref="StorageAbilities"/> say it can. A new storage only joins <see cref="StorageUnderTest"/>;
/// what only one does is in its own tests, and what holds when transfers meet or break off in <see cref="WholeFileTests"/>.
/// </summary>
public sealed class StorageTests
{
    private static readonly byte[] Big = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7 + i / 251))];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<StorageKind> Storages => [StorageKind.Folder, StorageKind.WebDav, StorageKind.Sftp, StorageKind.Smb];

    private static async Task<List<StorageItem>> ListAsync(IStorage storage, string folder = "", bool recursive = true)
    {
        var items = new List<StorageItem>();
        await foreach (var item in storage.ListAsync(folder, recursive, Token))
        {
            items.Add(item);
        }
        return items;
    }

    private static async Task<StorageItem> ItemAsync(IStorage storage, string path)
    {
        var item = await storage.GetAsync(path, Token);
        Assert.NotNull(item);
        return item;
    }

    private static async Task<byte[]> ReadAsync(IStorage storage, string path, int connections = 1)
    {
        var target = new MemoryTarget();
        await Transfer.From(storage.OpenRead(await ItemAsync(storage, path))).To(target)
            .WithOptions(new TransferOptions { MaxConnections = connections, MinSplitPartSize = 50_000 }).RunAsync(cancellationToken: Token);
        return target.Session.Data;
    }

    // Answers the path the storage says it wrote
    private static async Task<string> WriteAsync(IStorage storage, string path, byte[] content, WriteMode mode = WriteMode.Overwrite, int connections = 1) =>
        (await Transfer.From(new MemorySource(content)).To(storage.OpenWrite(path, mode, null))
            .WithOptions(new TransferOptions { MaxConnections = connections, MinSplitPartSize = 50_000 }).RunAsync(cancellationToken: Token)).TargetMetadata[StorageMetadata.Path];

    private static async Task<TransferErrorKind> KindOfAsync(Func<Task> action) => (await Assert.ThrowsAnyAsync<TransferException>(action)) switch
    {
        TransferFailedException failed => failed.Error.Kind,
        var error => error.Kind
    };

    [Theory]
    [MemberData(nameof(Storages))]
    public void It_says_what_it_can_do_without_being_asked_anything_of_its_server(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);

        var expected = new StorageAbilities { Move = true, Delete = true, Folders = true };
        Assert.Equal(kind switch
        {
            StorageKind.Folder => expected with { Resumable = true, ParallelParts = true, RandomAccess = true, LocalFolder = true, Copy = true },
            StorageKind.WebDav => expected with { Copy = true },
            StorageKind.Smb => expected with { Resumable = true, ParallelParts = true, RandomAccess = true, Copy = true },
            _ => expected with { Resumable = true, ParallelParts = true, RandomAccess = true }
        }, StorageAbilities.Of(under.Storage));
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_folder_lists_its_folders_and_files_depth_first_in_name_order_without_unfinished_ones(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        under.Put("b.txt", [1]);
        under.Put("a/one.txt", [2, 2]);
        under.Put("a/deep/two.txt", [3]);
        under.Put("c.mkv.0123abcd" + StorageFileNames.PartialExtension, [4]);

        var all = await ListAsync(under.Storage);

        Assert.Equal(["a", "a/deep", "a/deep/two.txt", "a/one.txt", "b.txt"], all.Select(item => item.Path));
        Assert.Equal(["a", "deep", "two.txt", "one.txt", "b.txt"], all.Select(item => item.Name));
        Assert.Equal([true, true, false, false, false], all.Select(item => item.IsFolder));
        Assert.Equal([1L, 2L, 1L], all.Where(item => !item.IsFolder).Select(item => item.Size!.Value));
        Assert.Equal(["a", "b.txt"], (await ListAsync(under.Storage, recursive: false)).Select(item => item.Path));
        Assert.Equal(["a/deep", "a/one.txt"], (await ListAsync(under.Storage, "a", recursive: false)).Select(item => item.Path));
        Assert.Equal(TransferErrorKind.NotFound, await KindOfAsync(() => ListAsync(under.Storage, "nowhere")));
        Assert.Equal(TransferErrorKind.NotFound, await KindOfAsync(() => ListAsync(under.Storage, "b.txt")));
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_file_is_described_until_it_changes_and_what_isnt_there_isnt(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        under.Put("docs/report.pdf", [1, 2, 3]);

        var file = await ItemAsync(under.Storage, "docs/report.pdf");
        under.Put("docs/report.pdf", [1, 2, 3, 4]);
        var changed = await ItemAsync(under.Storage, "docs/report.pdf");

        Assert.Equal(("docs/report.pdf", "report.pdf", false, 3L), (file.Path, file.Name, file.IsFolder, file.Size!.Value));
        Assert.NotNull(file.Modified);
        Assert.NotNull(file.Version);
        Assert.NotEqual(file.Version, changed.Version);
        Assert.True((await ItemAsync(under.Storage, "docs")).IsFolder);
        Assert.True((await ItemAsync(under.Storage, "")).IsFolder);
        Assert.Null(await under.Storage.GetAsync("docs/missing.pdf", Token));
        Assert.Null(await under.Storage.GetAsync("missing/report.pdf", Token));
        // As its server or system could be led out of the folder by one
        await Assert.ThrowsAsync<ArgumentException>(() => under.Storage.GetAsync("../outside.txt", Token));
        Assert.Throws<ArgumentException>(() => under.Storage.OpenWrite("docs/../../outside.txt", WriteMode.Overwrite, null));
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_file_is_written_with_its_folders_and_read_whole_in_parts_and_from_its_middle(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);

        Assert.Equal("new/deep/big.bin", await WriteAsync(under.Storage, "new/deep/big.bin", Big, connections: 4));
        Assert.Equal("none.bin", await WriteAsync(under.Storage, "none.bin", []));

        // Nothing unfinished is left either
        Assert.Equal(["new/deep/big.bin", "none.bin"], under.Files().Keys.OrderBy(path => path, StringComparer.Ordinal));
        Assert.Equal(Big, under.Files()["new/deep/big.bin"]);
        Assert.Equal(Big, await ReadAsync(under.Storage, "new/deep/big.bin"));
        Assert.Equal(Big, await ReadAsync(under.Storage, "new/deep/big.bin", connections: 4));
        Assert.Empty(await ReadAsync(under.Storage, "none.bin"));
        using var read = await under.Storage.OpenRead(await ItemAsync(under.Storage, "new/deep/big.bin")).OpenReadAsync(new ReadRequest(new ByteRange(123_456, 1_000)), Token);
        using var middle = new MemoryStream();
        await read.Content.CopyToAsync(middle, 81_920, Token);
        Assert.Equal(Big.Skip(123_456).Take(1_000), middle.ToArray());
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_write_broken_off_goes_on_where_it_stopped_if_it_says_it_can_and_only_as_its_own(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var target = under.Storage.OpenWrite("film.bin", WriteMode.Overwrite, null);
        var source = new SourceInfo { Length = 4 };
        string? token;
        if (!StorageAbilities.Of(under.Storage).Resumable)
        {
            await using var once = await target.OpenAsync(new TargetOpenRequest(source), Token);
            Assert.Null(once.ResumeToken);
            await once.AbortAsync(Token);
            Assert.Empty(under.Files());
            return;
        }
        await using (var first = await target.OpenAsync(new TargetOpenRequest(source), Token))
        {
            await first.WritePartAsync(new ByteRange(0, 2), new MemoryStream([1, 2]), Token);
            token = first.ResumeToken;
        }
        Assert.Empty(await ListAsync(under.Storage));

        var other = under.Storage.OpenWrite("other.bin", WriteMode.Overwrite, null);
        Assert.Equal(TransferErrorKind.NotFound, await KindOfAsync(() => other.OpenAsync(new TargetOpenRequest(source, token), Token)));
        await using (var second = await target.OpenAsync(new TargetOpenRequest(source, token), Token))
        {
            await second.WritePartAsync(new ByteRange(2, 2), new MemoryStream([3, 4]), Token);
            await second.CompleteAsync(Token);
        }
        Assert.Equal([1, 2, 3, 4], Assert.Single(under.Files()).Value);
        // Its unfinished file is the file now, so there's nothing left to go on with
        Assert.Equal(TransferErrorKind.NotFound, await KindOfAsync(() => target.OpenAsync(new TargetOpenRequest(source, token), Token)));
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task The_write_modes_replace_keep_both_or_fail_on_a_file_thats_there(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        under.Put("a.txt", [1]);

        var first = await WriteAsync(under.Storage, "a.txt", [2], WriteMode.KeepBoth);
        var second = await WriteAsync(under.Storage, "a.txt", [3], WriteMode.KeepBoth);
        var failed = await KindOfAsync(() => WriteAsync(under.Storage, "a.txt", [4], WriteMode.Fail));
        Assert.Equal([1], under.Files()["a.txt"]);
        var replaced = await WriteAsync(under.Storage, "a.txt", [5]);

        Assert.Equal(TransferErrorKind.AlreadyExists, failed);
        Assert.Equal(["a (1).txt", "a (2).txt", "a.txt"], [first, second, replaced]);
        Assert.Equal([5], under.Files()["a.txt"]);
        Assert.Equal([2], under.Files()["a (1).txt"]);
        Assert.Equal([3], under.Files()["a (2).txt"]);
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_file_made_while_a_write_ran_fails_it_or_is_kept_beside_it_as_asked(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var request = new TargetOpenRequest(new SourceInfo { Length = 1 });
        await using var kept = await under.Storage.OpenWrite("a.txt", WriteMode.KeepBoth, null).OpenAsync(request, Token);
        await using var failing = await under.Storage.OpenWrite("b.txt", WriteMode.Fail, null).OpenAsync(request, Token);
        await kept.WritePartAsync(ByteRange.All, new MemoryStream([1]), Token);
        await failing.WritePartAsync(ByteRange.All, new MemoryStream([2]), Token);
        under.Put("a.txt", [3]);
        under.Put("b.txt", [4]);

        await kept.CompleteAsync(Token);
        var failed = await KindOfAsync(() => failing.CompleteAsync(Token));
        await failing.AbortAsync(Token);

        Assert.Equal("a (1).txt", kept.Metadata[StorageMetadata.Path]);
        Assert.Equal(TransferErrorKind.AlreadyExists, failed);
        Assert.Equal(new Dictionary<string, byte[]> { ["a.txt"] = [3], ["a (1).txt"] = [1], ["b.txt"] = [4] }, under.Files());
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_write_says_where_its_partial_file_is_which_can_be_deleted_without_it(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        string partial;
        await using (var session = await under.Storage.OpenWrite("films/a.txt", WriteMode.Overwrite, null).OpenAsync(new TargetOpenRequest(new SourceInfo { Length = 1 }), Token))
        {
            partial = session.Metadata[StorageMetadata.PartialPath];
            await session.WritePartAsync(ByteRange.All, new MemoryStream([1]), Token);
        }
        Assert.True(StorageFileNames.IsPartialOf(partial, "films/a.txt"));
        Assert.Equal(new Dictionary<string, byte[]> { [partial] = [1] }, under.Files());

        for (var time = 0; time < 2; time++)
        {
            // One that's gone already is deleted too
            await ((IStorageDelete)under.Storage).DeleteAsync(new StorageItem(partial, partial, IsFolder: false), Token);
        }

        Assert.Empty(under.Files());
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_file_never_replaces_a_folder(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        under.Put("films/a.txt", [1]);

        await Assert.ThrowsAnyAsync<TransferException>(() => WriteAsync(under.Storage, "films", [2]));

        Assert.Equal([1], under.Files()["films/a.txt"]);
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_name_with_anything_a_system_takes_stays_as_it_is(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        foreach (var path in new[] { "Meine Dateien/Über uns #1 (100%) & mehr.txt", "ناقل/ملف.txt", "a+b/[c] 'd';=e.txt", "日本/🎬.txt" })
        {
            Assert.Equal(path, await WriteAsync(under.Storage, path, [7]));

            Assert.Equal([7], under.Files()[path]);
            Assert.Contains(await ListAsync(under.Storage), item => item.Path == path);
            Assert.Equal([7], await ReadAsync(under.Storage, path));
        }
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task Files_and_folders_are_renamed_into_another_storage_of_the_server_or_not_at_all(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        under.Put("a.txt", [1, 2, 3]);
        under.Put("folder/one.txt", [1]);
        under.Put("folder/deep/two.txt", [2]);
        under.Put("elsewhere/b.txt", [9]);
        var elsewhere = Assert.IsAssignableFrom<IStorageMove>(under.Elsewhere);

        var file = await elsewhere.TryMoveFromAsync(under.Storage, await ItemAsync(under.Storage, "a.txt"), "new/deep/a2.txt", Token);
        var folder = await elsewhere.TryMoveFromAsync(under.Storage, await ItemAsync(under.Storage, "folder"), "new/renamed", Token);
        var stranger = await elsewhere.TryMoveFromAsync(new FakeStorage(), new StorageItem("a.txt", "a.txt", IsFolder: false), "c.txt", Token);

        Assert.Null(stranger);
        if (file == null)
        {
            // Samba's other share, where a file can only be copied to
            Assert.True(StorageUnderTest.OnServers && kind == StorageKind.Smb);
            Assert.Null(folder);
            Assert.Equal(["a.txt", "elsewhere/b.txt", "folder/deep/two.txt", "folder/one.txt"], under.Files().Keys.OrderBy(path => path, StringComparer.Ordinal));
            return;
        }
        under.Put("c.txt", [4]);
        Assert.Equal(TransferErrorKind.AlreadyExists, await KindOfAsync(() => elsewhere.TryMoveFromAsync(under.Storage, new StorageItem("c.txt", "c.txt", IsFolder: false), "b.txt", Token)));
        Assert.Equal("new/deep/a2.txt", file.Path);
        Assert.Equal("new/renamed", folder!.Path);
        Assert.True(folder.IsFolder);
        var files = under.Files();
        Assert.Equal(["c.txt", "elsewhere/b.txt", "elsewhere/new/deep/a2.txt", "elsewhere/new/renamed/deep/two.txt", "elsewhere/new/renamed/one.txt"], files.Keys.OrderBy(path => path, StringComparer.Ordinal));
        Assert.Equal([1, 2, 3], files["elsewhere/new/deep/a2.txt"]);
        Assert.Equal([9], files["elsewhere/b.txt"]);
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task What_it_moves_takes_its_folders_with_it_but_never_the_place_of_something_else(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var storage = Assert.IsAssignableFrom<IStorageMove>(under.Storage);
        under.Put("a.txt", [1]);
        under.Put("b.txt", [2]);
        under.Put("folder/deep/c.txt", [3]);

        var file = await storage.MoveAsync(await ItemAsync(under.Storage, "a.txt"), "new/deep/a2.txt", Token);
        var folder = await storage.MoveAsync(await ItemAsync(under.Storage, "folder"), "new/renamed", Token);
        var overFile = await KindOfAsync(() => storage.MoveAsync(file, "b.txt", Token));
        var overFolder = await KindOfAsync(() => storage.MoveAsync(file, "new/renamed", Token));

        Assert.Equal(("new/deep/a2.txt", "a2.txt", false, 1L), (file.Path, file.Name, file.IsFolder, file.Size!.Value));
        Assert.Equal(("new/renamed", true), (folder.Path, folder.IsFolder));
        Assert.Equal((TransferErrorKind.AlreadyExists, TransferErrorKind.AlreadyExists), (overFile, overFolder));
        Assert.Equal(new Dictionary<string, byte[]> { ["b.txt"] = [2], ["new/deep/a2.txt"] = [1], ["new/renamed/deep/c.txt"] = [3] }, under.Files());
        Assert.Null(await under.Storage.GetAsync("folder", Token));
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_file_goes_to_another_place_on_its_server_by_a_copy_the_server_makes_where_it_can(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var abilities = StorageAbilities.Of(under.Storage);
        under.Put("a.bin", Big);
        under.Put("none.bin", []);
        under.Put("elsewhere/there.txt", [3]);
        under.Put("b.txt", [2]);
        async Task<TransferResult> CopyAsync(string from, IStorage to, string path, WriteMode mode) =>
            await Transfer.From(under.Storage.OpenRead(await ItemAsync(under.Storage, from))).To(to.OpenWrite(path, mode, null)).RunAsync(cancellationToken: Token);

        var within = await CopyAsync("a.bin", under.Storage, "copies/a.bin", WriteMode.Fail);
        var between = await CopyAsync("a.bin", under.Elsewhere, "a.bin", WriteMode.Overwrite);
        var kept = await CopyAsync("a.bin", under.Storage, "b.txt", WriteMode.KeepBoth);
        var empty = await CopyAsync("none.bin", under.Elsewhere, "none.bin", WriteMode.Overwrite);
        var over = await KindOfAsync(() => CopyAsync("a.bin", under.Storage, "b.txt", WriteMode.Fail));

        Assert.All([within, between, kept], copy => Assert.Equal(Big.Length, copy.Transferred));
        // Windows copies a file within a disk only where that saves reading and writing it, as on ReFS but not on NTFS
        if (kind != StorageKind.Folder || !RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Assert.All([within, between, kept], copy => Assert.Equal(abilities.Copy, copy.SingleConnectionReason == SingleConnectionReason.CopiedByTarget));
        }
        Assert.Equal(("b (1).txt", 0L), (kept.TargetMetadata[StorageMetadata.Path], empty.Transferred));
        Assert.Equal(TransferErrorKind.AlreadyExists, over);
        Assert.Equal(new Dictionary<string, byte[]>
        {
            ["a.bin"] = Big,
            ["none.bin"] = [],
            ["b.txt"] = [2],
            ["b (1).txt"] = Big,
            ["copies/a.bin"] = Big,
            ["elsewhere/a.bin"] = Big,
            ["elsewhere/none.bin"] = [],
            ["elsewhere/there.txt"] = [3]
        }, under.Files());
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task What_it_deletes_is_gone_with_whats_in_it_but_never_its_own_folder(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var storage = Assert.IsAssignableFrom<IStorageDelete>(under.Storage);
        under.Put("a.txt", [1]);
        under.Put("folder/b.txt", [2]);
        under.Put("folder/deep/c.txt", [3]);
        under.Put("kept.txt", [4]);
        var file = await ItemAsync(under.Storage, "a.txt");

        await storage.DeleteAsync(file, Token);
        await storage.DeleteAsync(file, Token);
        await storage.DeleteAsync(await ItemAsync(under.Storage, "folder"), Token);
        var root = await KindOfAsync(async () => await storage.DeleteAsync(await ItemAsync(under.Storage, ""), Token));

        Assert.Equal(TransferErrorKind.Unsupported, root);
        Assert.Equal(["kept.txt"], (await ListAsync(under.Storage)).Select(item => item.Path));
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task What_a_link_leads_to_stays_where_it_is_when_the_link_is_moved(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var storage = under.Storage;
        var moves = Assert.IsAssignableFrom<IStorageMove>(storage);
        under.Put("kept/photo.jpg", [1, 2, 3]);
        Assert.SkipUnless(under.Link("folder", "kept"), "It has no links, or doesn't tell of them");
        under.Link("file", "kept/photo.jpg");

        await moves.MoveAsync(await ItemAsync(storage, "folder"), "folder2", Token);
        await moves.MoveAsync(await ItemAsync(storage, "file"), "file2", Token);

        Assert.Null(await storage.GetAsync("folder", Token));
        Assert.Null(await storage.GetAsync("file", Token));
        Assert.Equal([1, 2, 3], under.Files()["kept/photo.jpg"]);
        Assert.True((await ItemAsync(storage, "folder2")).IsFolder);
        // What's behind a link moves as anything else, which the SMB server of the tests doesn't find there
        if (kind != StorageKind.Smb)
        {
            await moves.MoveAsync(await ItemAsync(storage, "folder2/photo.jpg"), "folder2/photo2.jpg", Token);
            Assert.Equal(3, (await ItemAsync(storage, "kept/photo2.jpg")).Size);
        }
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task What_a_link_leads_to_stays_when_the_link_or_the_folder_its_in_is_deleted(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var storage = under.Storage;
        under.Put("kept/photo.jpg", [1, 2, 3]);
        under.Put("old/sub/a.txt", [4]);
        under.Put("b.txt", [5]);
        Assert.SkipUnless(under.Link("old/sub/folder", "kept"), "It has no links, or doesn't tell of them");
        under.Link("old/file", "kept/photo.jpg");
        under.Link("old/loop", "old");
        under.Link("link", "kept");
        if (storage is IStorageFolders folders)
        {
            await folders.CreateFolderAsync("empty", Token);
            under.Link("empty-link", "empty");
            Assert.False(await folders.DeleteEmptyFolderAsync("empty-link", Token));
            await ((IStorageDelete)storage).DeleteAsync(await ItemAsync(storage, "empty-link"), Token);
            Assert.NotNull(await storage.GetAsync("empty", Token));
        }

        await ((IStorageDelete)storage).DeleteAsync(await ItemAsync(storage, "old"), Token);
        await ((IStorageDelete)storage).DeleteAsync(await ItemAsync(storage, "link"), Token);

        Assert.Null(await storage.GetAsync("old", Token));
        Assert.Null(await storage.GetAsync("link", Token));
        Assert.Equal(["b.txt", "kept/photo.jpg"], under.Files().Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task An_empty_folder_is_made_once_and_deleted_only_while_nothing_is_in_it(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var storage = Assert.IsAssignableFrom<IStorageFolders>(under.Storage);
        under.Put("shows/one/a.txt", [1]);
        // Not in the storage's listing, but there
        under.Put("shows/two/b.bin.0123abcd" + StorageFileNames.PartialExtension, [2]);

        var made = await storage.CreateFolderAsync("a/new folder", Token);
        var again = await KindOfAsync(() => storage.CreateFolderAsync("a/new folder", Token));
        var overFile = await KindOfAsync(() => storage.CreateFolderAsync("shows/one/a.txt", Token));

        Assert.Equal(("a/new folder", "new folder", true), (made.Path, made.Name, made.IsFolder));
        Assert.Equal((TransferErrorKind.AlreadyExists, TransferErrorKind.AlreadyExists), (again, overFile));
        foreach (var kept in new[] { "a", "shows", "shows/one", "shows/one/a.txt", "shows/two", "" })
        {
            Assert.False(await storage.DeleteEmptyFolderAsync(kept, Token), kept);
        }
        Assert.True(await storage.DeleteEmptyFolderAsync("not/there", Token));
        Assert.True(await storage.DeleteEmptyFolderAsync("a/new folder", Token));
        Assert.Equal(["a", "shows", "shows/one", "shows/one/a.txt", "shows/two"], (await ListAsync(under.Storage)).Select(item => item.Path));
        Assert.Equal(2, under.Files().Count);
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task Empty_folders_are_deleted_up_to_the_first_with_something_in_it_or_the_one_theyre_in(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        var storage = Assert.IsAssignableFrom<IStorageFolders>(under.Storage);
        under.Put("music/note.txt", [1]);
        await storage.CreateFolderAsync("music/band/album/cd 1", Token);
        await storage.CreateFolderAsync("films/a/b", Token);
        await storage.CreateFolderAsync("films2", Token);

        await storage.DeleteEmptyFoldersAsync("music/band/album/cd 1", "", Token);
        await storage.DeleteEmptyFoldersAsync("films/a/b", "films", Token);
        // Its name only starts as the other's
        await storage.DeleteEmptyFoldersAsync("films2", "films", Token);

        Assert.Equal(["films", "films2", "music", "music/note.txt"], (await ListAsync(under.Storage)).Select(item => item.Path));
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task It_says_where_it_is_and_no_more_room_than_there_is(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);

        var details = await Assert.IsAssignableFrom<IStorageDetails>(under.Storage).GetDetailsAsync(Token);

        Assert.False(string.IsNullOrEmpty(details.Path));
        Assert.False(string.IsNullOrEmpty(details.Backend));
        Assert.False(string.IsNullOrEmpty(details.BackendType));
        if (details is { Available: { } available, Total: { } total })
        {
            Assert.InRange(available, 0, total);
        }
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_file_opened_anywhere_in_it_is_written_and_read_in_any_order_and_at_once(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        if (under.Storage is not IStorageRandomAccess storage)
        {
            return;
        }
        // In pieces of uneven lengths, the last first
        var pieces = new List<(int Start, int Length)>();
        for (var start = 0; start < Big.Length; start += pieces[pieces.Count - 1].Length)
        {
            pieces.Add((start, Math.Min(7_001 + pieces.Count * 13, Big.Length - start)));
        }
        string partial;
        await using (var session = await under.Storage.OpenWrite("new/film.bin", WriteMode.Overwrite, null).OpenAsync(new TargetOpenRequest(new SourceInfo()), Token))
        {
            partial = "new/" + session.ResumeToken!.Split('/', '\\').Last();
        }
        await using (var file = await storage.OpenAsync(partial, write: true, Token))
        {
            await Task.WhenAll(pieces.AsEnumerable().Reverse().Select(piece => file.WriteAsync(piece.Start, new ReadOnlyMemory<byte>(Big, piece.Start, piece.Length), Token)));
            await file.FlushAsync(Token);
        }
        Assert.Equal(Big, under.Files()[partial]);

        // Opened again, it has what it had, and what's written over some of it leaves the rest
        await using (var file = await storage.OpenAsync(partial, write: true, Token))
        {
            await file.WriteAsync(10, new byte[] { 1, 2, 3 }, Token);
            var around = new byte[5];
            Assert.Equal(5, await file.ReadAsync(9, around, Token));
            Assert.Equal([Big[9], 1, 2, 3, Big[13]], around);
        }
        await using var reading = await storage.OpenAsync(partial, write: false, Token);
        await Task.WhenAll(pieces.Skip(1).Select(async piece =>
        {
            var read = new byte[piece.Length];
            Assert.Equal(piece.Length, await reading.ReadAsync(piece.Start, read, Token));
            Assert.Equal(Big.Skip(piece.Start).Take(piece.Length), read);
        }));
        // Less than asked for only where it ends
        var end = new byte[10];
        Assert.Equal(4, await reading.ReadAsync(Big.Length - 4, end, Token));
        Assert.Equal(0, await reading.ReadAsync(Big.Length, end, Token));
        // One that isn't there isn't made, so what was lost of a file that's gone is said
        Assert.Equal(TransferErrorKind.NotFound, await KindOfAsync(() => storage.OpenAsync("nowhere/film.bin", write: false, Token)));
        Assert.Equal(TransferErrorKind.NotFound, await KindOfAsync(() => storage.OpenAsync("nowhere/film.bin", write: true, Token)));
        Assert.Equal(TransferErrorKind.NotFound, await KindOfAsync(() => storage.OpenAsync("new/film.bin", write: true, Token)));
        Assert.Equal([partial], under.Files().Keys);
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_file_opened_anywhere_in_it_reads_what_was_written_last_also_where_it_read_before(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        if (under.Storage is not IStorageRandomAccess)
        {
            return;
        }
        await using var file = await under.Storage.OpenNewAsync("film.bin", Token);
        await file.WriteAsync(0, Big, Token);
        var piece = new byte[10_000];

        for (var round = 1; round <= 3; round++)
        {
            // From where the last read ended, and from where it began
            Assert.Equal(piece.Length, await file.ReadAsync(50_000, piece, Token));
            await file.WriteAsync(60_000, Enumerable.Repeat((byte)round, piece.Length).ToArray(), Token);
            await file.WriteAsync(50_000, Enumerable.Repeat((byte)(round * 10), piece.Length).ToArray(), Token);
            Assert.Equal(piece.Length, await file.ReadAsync(60_000, piece, Token));
            Assert.All(piece, value => Assert.Equal(round, value));
            Assert.Equal(piece.Length, await file.ReadAsync(50_000, piece, Token));
            Assert.All(piece, value => Assert.Equal(round * 10, value));
        }
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_file_opened_anywhere_in_it_goes_on_after_its_connection_broke_and_says_that_something_may_be_lost(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        if (under.Storage is not IStorageRandomAccess || !under.BreakConnections())
        {
            return;
        }
        await using var file = await under.Storage.OpenNewAsync("film.bin", Token);
        await file.WriteAsync(0, Big.AsMemory(0, 1_000), Token);
        await file.FlushAsync(Token);
        // Nothing was written since, so nothing can be lost
        under.BreakConnections();
        await file.FlushAsync(Token);

        await file.WriteAsync(1_000, Big.AsMemory(1_000, 1_000), Token);
        under.BreakConnections();
        await file.WriteAsync(2_000, Big.AsMemory(2_000, 1_000), Token);
        var lost = await Assert.ThrowsAsync<TransferException>(() => file.FlushAsync(Token));
        Assert.True(lost.IsTransient);

        // Said once, so what's written again since is there
        await file.WriteAsync(1_000, Big.AsMemory(1_000, 2_000), Token);
        await file.FlushAsync(Token);
        var read = new byte[3_000];
        Assert.Equal(3_000, await file.ReadAsync(0, read, Token));
        Assert.Equal(Big.Take(3_000), read);
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_file_opened_anywhere_in_it_is_closed_while_others_are_open_and_then_does_nothing(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        if (under.Storage is not IStorageRandomAccess || under.Storage is not IStorageMove moves)
        {
            return;
        }
        await using var other = await under.Storage.OpenNewAsync("other.bin", Token);
        var file = await under.Storage.OpenNewAsync("one.bin", Token);
        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => (i % 2 == 0 ? file : other).WriteAsync(i * 100, new byte[] { (byte)(i + 1) }, Token)));
        await file.FlushAsync(Token);
        await file.DisposeAsync();

        await Assert.ThrowsAnyAsync<ObjectDisposedException>(() => file.WriteAsync(0, new byte[] { 9 }, Token));
        // Closed on the server too, so it can take another name
        await moves.MoveAsync(await ItemAsync(under.Storage, "one.bin"), "two.bin", Token);
        await other.WriteAsync(100, new byte[] { 7 }, Token);
        Assert.Equal((1801, 1), (under.Files()["two.bin"].Length, under.Files()["two.bin"][0]));
        Assert.Equal((1901, 7), (under.Files()["other.bin"].Length, under.Files()["other.bin"][100]));
    }

    [Theory]
    [MemberData(nameof(Storages))]
    public async Task A_local_one_says_the_path_other_programs_find_its_files_by(StorageKind kind)
    {
        using var under = new StorageUnderTest(kind);
        if (under.Storage is not ILocalStorage storage)
        {
            return;
        }
        under.Put("films/a.txt", [1]);

        Assert.Equal([1], File.ReadAllBytes(storage.LocalPathOf("films/a.txt")));
        Assert.True(Directory.Exists(storage.LocalPathOf("")));
        Assert.Throws<ArgumentException>(() => storage.LocalPathOf("../outside.txt"));
    }
}
