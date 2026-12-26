using System.Runtime.InteropServices;
using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Storage;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// What only a local folder as a storage does, beside what all storages do (<see cref="StorageTests"/>): describing a file as
/// a file source does, names the system can't take, the disk it's on, and writing through the generic resolvers.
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
    public async Task Checkpoints_beside_a_file_arent_listed()
    {
        Create("c.txt");
        Create("c.txt" + FileCheckpointStore.Extension);

        Assert.Equal(["c.txt"], (await ListAsync(new FileStorage(Root), "", recursive: true)).Select(item => item.Path));
    }

    [Fact]
    public async Task A_name_the_system_cant_take_is_written_as_one_it_can_and_found_by_either()
    {
        var storage = new FileStorage(Root);

        var written = await Transfer.From(new MemorySource([3])).To(storage.OpenWrite("sub/a:b.txt", WriteMode.Overwrite, null)).RunAsync(cancellationToken: Token);
        var folder = await storage.CreateFolderAsync("new/inner: 1", Token);
        await using (var file = await storage.OpenAsync("new/c?.bin", write: true, Token))
        {
            await file.WriteAsync(0, new byte[] { 7 }, Token);
        }

        Assert.Equal("sub/a_b.txt", written.TargetMetadata[StorageMetadata.Path]);
        Assert.Equal("new/inner_ 1", folder.Path);
        Assert.True(await storage.DeleteEmptyFolderAsync("new/inner: 1", Token));
        await using var reading = await storage.OpenAsync("new/c?.bin", write: false, Token);
        Assert.Equal(1, await reading.ReadAsync(0, new byte[2], Token));
        Assert.Equal(["new", "new/c_.bin", "sub", "sub/a_b.txt"], (await ListAsync(storage, "", recursive: true)).Select(item => item.Path));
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

    // A file outside of the storage, as another program made it
    private string Made(string content)
    {
        var path = _temp.File("made-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public async Task A_whole_file_moves_in_under_a_name_no_other_file_loses()
    {
        var storage = new FileStorage(Root);
        var (first, second, refused, replacing) = (Made("first"), Made("second"), Made("refused"), Made("replacing"));

        var asked = await storage.TryMoveInAsync(first, "new/clip.mp4", WriteMode.KeepBoth, Token);
        var numbered = await storage.TryMoveInAsync(second, "new/clip.mp4", WriteMode.KeepBoth, Token);
        var why = await Assert.ThrowsAsync<TransferException>(() => storage.TryMoveInAsync(refused, "new/clip.mp4", WriteMode.Fail, Token));

        Assert.Equal(("new/clip.mp4", 5, "new/clip (1).mp4"), (asked!.Path, asked.Size, numbered!.Path));
        Assert.Equal(TransferErrorKind.AlreadyExists, why.Kind);
        Assert.Equal(["first", "second"], new[] { "clip.mp4", "clip (1).mp4" }.Select(name => File.ReadAllText(Path.Combine(Root, "new", name))));
        Assert.Equal([false, false, true], new[] { first, second, refused }.Select(File.Exists));

        Assert.Equal("new/clip.mp4", (await storage.TryMoveInAsync(replacing, "new/clip.mp4", WriteMode.Overwrite, Token))!.Path);
        Assert.Equal("replacing", File.ReadAllText(Path.Combine(Root, "new", "clip.mp4")));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(Root, "new")).Length);
    }

    [Fact]
    public async Task A_whole_file_never_moves_in_over_a_folder_or_out_of_the_storage()
    {
        var storage = new FileStorage(Root);
        Create("films/a.mkv");
        var file = Made("content");

        var why = await Assert.ThrowsAsync<TransferException>(() => storage.TryMoveInAsync(file, "films", WriteMode.Overwrite, Token));
        await Assert.ThrowsAnyAsync<Exception>(() => storage.TryMoveInAsync(file, "../clip.mp4", WriteMode.Overwrite, Token));
        var beside = await storage.TryMoveInAsync(file, "films", WriteMode.KeepBoth, Token);

        Assert.Equal(TransferErrorKind.AlreadyExists, why.Kind);
        Assert.Equal("films (1)", beside!.Path);
        Assert.True(File.Exists(Path.Combine(Root, "films", "a.mkv")));
        Assert.False(File.Exists(_temp.File("clip.mp4")));
    }

    [Theory]
    [InlineData(WriteMode.KeepBoth)]
    [InlineData(WriteMode.Overwrite)]
    public async Task A_file_on_another_file_system_stays_there_to_be_copied(WriteMode mode)
    {
        // Memory, where there's such a disk beside the temp folder's; Windows and others have none to rely on
        const string memory = "/dev/shm";
        if (!Directory.Exists(memory) || new DriveInfo(memory).DriveFormat == new DriveInfo(Path.GetTempPath()).DriveFormat)
        {
            Assert.Skip("There's no other file system here");
        }
        var elsewhere = Path.Combine(memory, "naqel-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(elsewhere, "content");
        try
        {
            Create("clip.mp4");

            Assert.Null(await new FileStorage(Root).TryMoveInAsync(elsewhere, "clip.mp4", mode, Token));

            Assert.True(File.Exists(elsewhere));
            Assert.Equal(["clip.mp4"], Directory.GetFiles(Root).Select(Path.GetFileName));
            Assert.Equal(10, new FileInfo(Path.Combine(Root, "clip.mp4")).Length);
        }
        finally
        {
            File.Delete(elsewhere);
        }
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
