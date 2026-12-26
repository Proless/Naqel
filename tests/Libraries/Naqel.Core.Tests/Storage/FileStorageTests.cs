using System.Runtime.InteropServices;
using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Storage;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// A local folder as a storage: listing, describing, writing through the generic resolvers, deleting, moving,
/// copying, and paths that stay inside the folder.
/// </summary>
public sealed class FileStorageTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    private string Root => _temp.File("root");

    private string Create(string relative, int length = 10)
    {
        var path = Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[length]);
        return path;
    }

    private static async Task<List<StorageItem>> ListAsync(IStorage storage, string folder, bool recursive)
    {
        var items = new List<StorageItem>();
        await foreach (var item in storage.ListAsync(folder, recursive, Token))
        {
            items.Add(item);
        }
        return items;
    }

    [Fact]
    public async Task A_folder_lists_its_folders_and_files_in_name_order_without_unfinished_transfers()
    {
        Create("b.txt");
        Create("a/one.txt");
        Create("a/deep/two.txt");
        Create("c.txt" + StorageFileNames.PartialExtension);
        Create("c.txt" + FileCheckpointStore.Extension);
        var storage = new FileStorage(Root);

        var all = await ListAsync(storage, "", recursive: true);
        var top = await ListAsync(storage, "", recursive: false);

        Assert.Equal(["a", "a/deep", "a/deep/two.txt", "a/one.txt", "b.txt"], all.Select(item => item.Path));
        Assert.Equal([true, true, false, false, false], all.Select(item => item.IsFolder));
        Assert.Equal(["a", "b.txt"], top.Select(item => item.Path));
    }

    [Fact]
    public async Task A_file_is_described_the_way_a_file_source_describes_it()
    {
        var path = Create("docs/report.pdf", 1_234);
        var storage = new FileStorage(Root);

        var item = await storage.GetAsync("docs/report.pdf", Token);
        var info = await FileSource.At(path).GetInfoAsync(Token);

        Assert.NotNull(item);
        Assert.False(item.IsFolder);
        Assert.Equal("report.pdf", item.Name);
        Assert.Equal(1_234, item.Size);
        Assert.Equal(info.Version, item.Version);
        Assert.True((await storage.GetAsync("docs", Token))!.IsFolder);
        Assert.Null(await storage.GetAsync("docs/missing.pdf", Token));
        Assert.Null(await new FileStorage(_temp.File("nothing")).GetAsync("", Token));
    }

    [Fact]
    public async Task Paths_match_whatever_their_case_where_the_file_system_ignores_it()
    {
        Create("Photos/Trip/A.jpg");
        var storage = new FileStorage(Root);
        var ignores = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        var item = await storage.GetAsync("photos/trip/a.jpg", Token);

        Assert.Equal(ignores, storage.Capabilities.IgnoresCase);
        if (ignores)
        {
            // Found, with the case it has on disk
            Assert.Equal("Photos/Trip/A.jpg", item!.Path);
        }
        else
        {
            Assert.Null(item);
        }
    }

    [Fact]
    public async Task A_folder_copies_into_the_storage_through_the_generic_resolvers_with_safe_names()
    {
        var from = new FileStorage(_temp.File("from"));
        Directory.CreateDirectory(_temp.File("from"));
        File.WriteAllBytes(Path.Combine(_temp.File("from"), "a.txt"), [1, 2, 3]);
        Directory.CreateDirectory(Path.Combine(_temp.File("from"), "sub"));
        File.WriteAllBytes(Path.Combine(_temp.File("from"), "sub", "b.txt"), [4]);
        var to = new FileStorage(Root);
        var fromRoot = new Uri(_temp.File("from") + Path.DirectorySeparatorChar);
        var toRoot = new Uri(Root + Path.DirectorySeparatorChar);

        await foreach (var item in Resolve.SourcesAsync(fromRoot, [new StorageSourceResolver(fromRoot, from)], cancellationToken: Token))
        {
            var target = await Resolve.TargetAsync(new Uri(toRoot, "backup/"), item.Path, item.Info, [new StorageTargetResolver(toRoot, to)], cancellationToken: Token);
            await Transfer.From(item.Source).To(target).RunAsync(cancellationToken: Token);
        }
        var unsafeName = await new StorageTargetResolver(toRoot, to).ResolveAsync(toRoot, "what? a:name.txt", null, ResolveContext.Default, Token);
        await Transfer.From(new MemorySource([9])).To(unsafeName).RunAsync(cancellationToken: Token);

        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(Root, "backup", "a.txt")));
        Assert.Equal([4], File.ReadAllBytes(Path.Combine(Root, "backup", "sub", "b.txt")));
        // A name the file system can't take is written under a safe one
        var written = Assert.Single(Directory.GetFiles(Root));
        Assert.DoesNotContain(':', Path.GetFileName(written));
    }

    [Fact]
    public async Task A_write_says_the_path_it_wrote_kept_beside_a_file_thats_there_or_one_made_meanwhile()
    {
        Create("a.txt", 1);
        var storage = new FileStorage(Root);

        var beside = await Transfer.From(new MemorySource([2])).To(storage.OpenWrite("a.txt", WriteMode.KeepBoth, null)).RunAsync(cancellationToken: Token);
        var unsafeName = await Transfer.From(new MemorySource([3])).To(storage.OpenWrite("sub/a:b.txt", WriteMode.Overwrite, null)).RunAsync(cancellationToken: Token);
        await using var session = await storage.OpenWrite("late.txt", WriteMode.KeepBoth, null).OpenAsync(new TargetOpenRequest(new SourceInfo { Length = 1 }), Token);
        await session.WritePartAsync(new ByteRange(0, 1), new MemoryStream([4]), Token);
        Create("late.txt", 5);
        await session.CompleteAsync(Token);

        Assert.Equal("a (1).txt", beside.TargetMetadata[StorageMetadata.Path]);
        Assert.Equal("sub/a_b.txt", unsafeName.TargetMetadata[StorageMetadata.Path]);
        // A file made while the write ran is kept too
        Assert.Equal("late (1).txt", session.Metadata[StorageMetadata.Path]);
        Assert.Equal([4], File.ReadAllBytes(Path.Combine(Root, "late (1).txt")));
        Assert.Equal(5, new FileInfo(Path.Combine(Root, "late.txt")).Length);
        Assert.Equal(1, new FileInfo(Path.Combine(Root, "a.txt")).Length);
    }

    [Fact]
    public async Task Files_and_folders_can_be_deleted_moved_and_copied()
    {
        Create("a.txt", 3);
        Create("folder/b.txt", 4);
        var storage = new FileStorage(Root);

        var copied = await storage.CopyAsync((await storage.GetAsync("a.txt", Token))!, "copies/a.txt", Token);
        var moved = await storage.MoveAsync((await storage.GetAsync("folder", Token))!, "renamed", Token);
        await storage.DeleteAsync((await storage.GetAsync("a.txt", Token))!, Token);

        Assert.Equal("copies/a.txt", copied.Path);
        Assert.Equal(3, copied.Size);
        Assert.Equal("renamed", moved.Path);
        Assert.True(moved.IsFolder);
        Assert.True(File.Exists(Path.Combine(Root, "renamed", "b.txt")));
        Assert.False(File.Exists(Path.Combine(Root, "a.txt")));
        Assert.Equal(["copies", "copies/a.txt", "renamed", "renamed/b.txt"], (await ListAsync(storage, "", recursive: true)).Select(item => item.Path));
    }

    [Fact]
    public async Task An_empty_folder_is_made_with_those_on_the_way_but_not_twice()
    {
        var storage = new FileStorage(Root);

        var made = await storage.CreateFolderAsync("a/new folder", Token);
        var again = await Assert.ThrowsAsync<TransferException>(() => storage.CreateFolderAsync("a/new folder", Token));

        Assert.Equal(("a/new folder", true), (made.Path, made.IsFolder));
        Assert.Equal(TransferErrorKind.AlreadyExists, again.Kind);
        Assert.True(Directory.Exists(Path.Combine(Root, "a", "new folder")));
    }

    [Fact]
    public async Task An_empty_folder_is_deleted_and_one_with_anything_in_it_is_kept()
    {
        Create("shows/one/a.txt");
        // Not in the storage's listing, but there
        Create("shows/two/b.bin" + StorageFileNames.PartialExtension);
        var storage = new FileStorage(Root);
        await storage.CreateFolderAsync("new/inner: 1", Token);

        Assert.False(await storage.DeleteEmptyFolderAsync("shows/one", Token));
        Assert.False(await storage.DeleteEmptyFolderAsync("shows/one/a.txt", Token));
        Assert.False(await storage.DeleteEmptyFolderAsync("shows/two", Token));
        Assert.False(await storage.DeleteEmptyFolderAsync("new", Token));
        Assert.False(await storage.DeleteEmptyFolderAsync("", Token));
        Assert.True(await storage.DeleteEmptyFolderAsync("not/there", Token));
        // Found under the safe name it was made with
        Assert.True(await storage.DeleteEmptyFolderAsync("new/inner: 1", Token));
        Assert.Equal(["new", "shows", "shows/one", "shows/one/a.txt", "shows/two"], (await ListAsync(storage, "", recursive: true)).Select(item => item.Path));
        Assert.True(File.Exists(Path.Combine(Root, "shows", "two", "b.bin" + StorageFileNames.PartialExtension)));
    }

    [Fact]
    public async Task Empty_folders_are_deleted_up_to_the_first_with_something_in_it_or_the_one_theyre_in()
    {
        Create("music/note.txt");
        var storage = new FileStorage(Root);
        await storage.CreateFolderAsync("music/band/album/cd 1", Token);
        await storage.CreateFolderAsync("films/a/b", Token);
        await storage.CreateFolderAsync("films2", Token);

        await storage.DeleteEmptyFoldersAsync("music/band/album/cd 1", "", Token);
        await storage.DeleteEmptyFoldersAsync("films/a/b", "films", Token);
        // Its name only starts as the other's
        await storage.DeleteEmptyFoldersAsync("films2", "films", Token);

        Assert.Equal(["films", "films2", "music", "music/note.txt"], (await ListAsync(storage, "", recursive: true)).Select(item => item.Path));
    }

    [Fact]
    public async Task Moving_onto_something_fails_and_the_storages_own_folder_cant_be_deleted()
    {
        Create("a.txt");
        Create("b.txt");
        var storage = new FileStorage(Root);

        var taken = await Assert.ThrowsAsync<TransferException>(async () => await storage.MoveAsync((await storage.GetAsync("a.txt", Token))!, "b.txt", Token));
        var root = await Assert.ThrowsAsync<TransferException>(async () => await storage.DeleteAsync((await storage.GetAsync("", Token))!, Token));

        Assert.Equal(TransferErrorKind.AlreadyExists, taken.Kind);
        Assert.Equal(TransferErrorKind.Unsupported, root.Kind);
        Assert.True(File.Exists(Path.Combine(Root, "a.txt")));
    }

    [Fact]
    public async Task Paths_stay_inside_the_folder()
    {
        Create("a.txt");
        var storage = new FileStorage(Root);

        await Assert.ThrowsAsync<ArgumentException>(() => storage.GetAsync("../outside.txt", Token));
        Assert.Throws<ArgumentException>(() => storage.OpenWrite("sub/../../outside.txt", WriteMode.Overwrite, null));
    }

    [Fact]
    public async Task The_room_is_what_the_disk_has_free_even_before_the_folder_is_made()
    {
        var made = await new FileStorage(_temp.File("made")).GetDetailsAsync(Token);
        Directory.CreateDirectory(Root);

        var space = await new FileStorage(Root).GetDetailsAsync(Token);

        Assert.InRange(space.Available!.Value, 1, space.Total!.Value);
        Assert.Equal(Root, space.Path);
        Assert.Equal(new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(Root)! : Root).TotalSize, space.Total);
        Assert.Equal(space.Total, made.Total);
        // And says what disk that is
        Assert.False(string.IsNullOrEmpty(space.BackendType));
        Assert.False(string.IsNullOrEmpty(space.Backend));
        Assert.Equal((space.BackendType, space.Backend), (made.BackendType, made.Backend));
    }
}
