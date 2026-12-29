using System.IO.Compression;
using Naqel.Application;
using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Server.Tests;

/// <summary>
/// What's in a location read and written through the contracts: files, folders as ZIP files, and uploads that go on.
/// </summary>
public sealed partial class NaqelContractTests
{
    // A storage as a WebDAV server's, which takes a file only whole, from its start to its end
    private static BuiltInPlugin Cloud(Func<ITransferTarget, ITransferTarget>? wrap = null) => new("test.cloud", registry =>
        registry.AddStorageKind(new StorageKind("cloud", "Cloud", [new SettingDefinition("path", "Folder", SettingKind.Text) { Required = true }],
            settings => new CloudStorage(new FileStorage(settings["path"]!)) { Wrap = wrap ?? (target => new LeavingTarget(target)) })));

    private static byte[] Bytes(int length, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private string WriteFile(string path, byte[] content)
    {
        var full = WriteFile(path, "");
        File.WriteAllBytes(full, content);
        return full;
    }

    private static async Task<byte[]> ReadAsync(LocationContent content, long from = 0)
    {
        if (from > 0)
        {
            content.Content.Position = from;
        }
        using var read = new MemoryStream();
        await content.Content.CopyToAsync(read, Token);
        return read.ToArray();
    }

    private static async Task<byte[]> ReadAsync(INaqel naqel, string name, string path = "")
    {
        await using var content = await naqel.Locations.OpenReadAsync(name, path, Token);
        return await ReadAsync(content);
    }

    private static Dictionary<string, byte[]> Unzip(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip));
        return archive.Entries.ToDictionary(entry => entry.FullName, entry =>
        {
            using var content = entry.Open();
            using var read = new MemoryStream();
            // It checks each file's checksum as it's read
            content.CopyTo(read);
            return read.ToArray();
        });
    }

    [Fact]
    public async Task A_file_of_a_location_is_read_from_anywhere_and_not_once_it_changed()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "media", Path.Combine(_temp, "media"));
        var bytes = Bytes(300_000);
        var file = WriteFile("media/films/ä #1.mkv", bytes);

        await using var content = await naqel.Locations.OpenReadAsync("media", "films/ä #1.mkv", Token);

        Assert.Equal(("ä #1.mkv", (long?)bytes.Length), (content.Name, content.Length));
        Assert.Equal(bytes, await ReadAsync(content));
        Assert.Equal(bytes[200_001..], await ReadAsync(content, from: 200_001));
        await using (var again = await naqel.Locations.OpenReadAsync("media", "films/ä #1.mkv", Token))
        {
            Assert.Equal(content.Version, again.Version);
        }
        File.WriteAllBytes(file, Bytes(300_000, seed: 2));
        Assert.Equal(NaqelErrorCode.InvalidState, await CodeOfAsync(() => ReadAsync(content, from: 100)));
        await using var changed = await naqel.Locations.OpenReadAsync("media", "films/ä #1.mkv", Token);
        Assert.NotEqual(content.Version, changed.Version);
    }

    [Fact]
    public async Task What_cant_be_read_says_why()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "media", Path.Combine(_temp, "media"));
        WriteFile("media/.naqel-trash/a/gone.txt", "gone");

        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.OpenReadAsync("nowhere", "a", Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.OpenReadAsync("media", "nothing", Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.OpenReadAsync("media", "../data/naqel.db", Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.OpenReadAsync("media", ".naqel-trash/a/gone.txt", Token)));
    }

    [Fact]
    public async Task A_folder_is_read_as_a_zip_file_with_everything_in_it_and_goes_on_from_anywhere()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "media", Path.Combine(_temp, "media"));
        var (large, small) = (Bytes(20 * 1024 * 1024), Bytes(100, seed: 2));
        WriteFile("media/photos/2026/beach.raw", large);
        WriteFile("media/photos/ä.jpg", small);
        WriteFile("media/photos/empty.txt", "");
        Directory.CreateDirectory(Path.Combine(_temp, "media", "photos", "none"));
        WriteFile("media/other.txt", "not in it");

        await using var content = await naqel.Locations.OpenReadAsync("media", "photos", Token);
        var zip = await ReadAsync(content);

        Assert.Equal(("photos.zip", "application/zip", (long?)zip.Length), (content.Name, content.ContentType, content.Length));
        var files = Unzip(zip);
        Assert.Equal(["photos/", "photos/2026/", "photos/2026/beach.raw", "photos/empty.txt", "photos/none/", "photos/ä.jpg"], files.Keys);
        Assert.Equal(large, files["photos/2026/beach.raw"]);
        Assert.Equal(small, files["photos/ä.jpg"]);
        // From the middle of the large file, also by a Naqel that hasn't read what's before, whose checksum it needs
        await StopAsync(naqel);
        naqel = await StartAsync(localFiles: false);
        await using var later = await naqel.Locations.OpenReadAsync("media", "photos", Token);
        Assert.Equal(content.Version, later.Version);
        Assert.Equal(zip[(17 * 1024 * 1024)..], await ReadAsync(later, from: 17 * 1024 * 1024));
        Assert.Equal(zip[^200..], await ReadAsync(later, from: zip.Length - 200));
        // With a file more, it's another one
        WriteFile("media/photos/new.txt", "new");
        await using var changed = await naqel.Locations.OpenReadAsync("media", "photos", Token);
        Assert.NotEqual(content.Version, changed.Version);
    }

    [Fact]
    public async Task All_of_a_location_is_read_as_a_zip_file_without_what_naqel_keeps_there()
    {
        var naqel = await StartAsync(localFiles: false);
        await naqel.Locations.AddAsync(new AddLocationRequest("media", NaqelApp.FolderKind) { Title = "Films: \"new\"", Settings = new Dictionary<string, string> { ["path"] = Path.Combine(_temp, "media") } }, Token);
        Assert.Equal(["Films_ _new_/"], Unzip(await ReadAsync(naqel, "media")).Keys);
        WriteFile("media/a.txt", "a");
        WriteFile("media/.naqel-trash/x/b.txt", "b");
        WriteFile("media/.naqel-work/x/c.txt", "c");
        WriteFile("media/" + StorageFileNames.CreatePartial("d.txt"), "d");

        Assert.Equal(["Films_ _new_/", "Films_ _new_/a.txt"], Unzip(await ReadAsync(naqel, "media")).Keys);
    }

    [Fact]
    public async Task Several_files_and_folders_are_read_as_one_zip_file_also_after_a_restart()
    {
        var naqel = await StartAsync(localFiles: false);
        await naqel.Locations.AddAsync(new AddLocationRequest("media", NaqelApp.FolderKind) { Title = "Films", Settings = new Dictionary<string, string> { ["path"] = Path.Combine(_temp, "media") } }, Token);
        WriteFile("media/photos/2026/beach.jpg", "beach");
        WriteFile("media/photos/2026/more/sea.jpg", "sea");
        WriteFile("media/photos/list.txt", "list");
        WriteFile("media/photos/other.txt", "not in it");
        WriteFile("media/top.txt", "top");
        Task<LocationArchive> ArchiveAsync(params string[] paths) => naqel.Locations.CreateArchiveAsync("media", new CreateArchiveRequest(paths), Token);
        async Task<(string Name, byte[] Zip)> OpenAsync(LocationArchive archive)
        {
            await using var content = await naqel.Locations.OpenArchiveAsync("media", archive.Id, Token);
            return (content.Name, await ReadAsync(content));
        }

        // What's in a folder that's in it goes with that
        var archive = await ArchiveAsync("photos/list.txt", "photos/2026", "photos/2026/more/sea.jpg");
        Assert.Equal(["photos/2026", "photos/list.txt"], archive.Paths);
        var (name, zip) = await OpenAsync(archive);
        Assert.Equal("photos.zip", name);
        Assert.Equal(["photos/", "photos/2026/", "photos/2026/beach.jpg", "photos/2026/more/", "photos/2026/more/sea.jpg", "photos/list.txt"], Unzip(zip).Keys);
        // From all over the location, it's called what that is
        (name, var all) = await OpenAsync(await ArchiveAsync("top.txt", "photos/2026/more"));
        Assert.Equal("Films.zip", name);
        Assert.Equal(["Films/", "Films/photos/2026/more/", "Films/photos/2026/more/sea.jpg", "Films/top.txt"], Unzip(all).Keys);

        await StopAsync(naqel);
        naqel = await StartAsync(localFiles: false);
        await using (var later = await naqel.Locations.OpenArchiveAsync("media", archive.Id, Token))
        {
            Assert.Equal(zip[100..], await ReadAsync(later, from: 100));
        }
        Assert.Equal(archive.Id, (await ArchiveAsync("photos/2026", "photos/list.txt")).Id);

        // Only the location's own, only what's there, and never what isn't to be read
        await FolderAsync(naqel, "else", Path.Combine(_temp, "else"));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.OpenArchiveAsync("else", archive.Id, Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.OpenArchiveAsync("media", "naqel", Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => ArchiveAsync()));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => ArchiveAsync("photos/list.txt", "../data")));
        File.Delete(Path.Combine(_temp, "media", "photos", "list.txt"));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.OpenArchiveAsync("media", archive.Id, Token)));
    }

    [Fact]
    public async Task An_upload_goes_on_after_a_break_and_a_restart_and_the_file_is_the_same()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "media", Path.Combine(_temp, "media"));
        var bytes = Bytes(3_000_000);
        var upload = await naqel.Locations.CreateUploadAsync("media", new CreateUploadRequest("films/new/a.mkv", bytes.Length), Token);
        Assert.True(upload.AnyOrder);
        Assert.Empty(upload.Written);

        // The connection is lost after a million bytes, and Naqel stops
        await BreakOffAsync(naqel, "media", upload.Id, bytes[..1_000_000]);
        var written = Assert.Single((await WrittenAsync(naqel, "media", upload.Id, 1)).Written);
        Assert.Equal(0, written.Offset);
        Assert.InRange(written.Length, 1, 1_000_000);
        await StopAsync(naqel);
        naqel = await StartAsync(localFiles: false);
        Assert.Equal([written], (await naqel.Locations.GetUploadAsync("media", upload.Id, Token)).Written);
        Assert.Empty(await NamesAsync(naqel, "media", "films/new"));

        // The end first, then what's between
        var end = await naqel.Locations.WriteUploadAsync("media", upload.Id, 2_000_000, new MemoryStream(bytes[2_000_000..]), Token);
        Assert.Equal([written, new ContentRange(2_000_000, 1_000_000)], end.Written);
        Assert.Equal("locations.uploadIncomplete", await KeyOfAsync(() => naqel.Locations.CompleteUploadAsync("media", upload.Id, Token)));
        var from = (int)written.Length;
        var whole = await naqel.Locations.WriteUploadAsync("media", upload.Id, from, new MemoryStream(bytes[from..2_000_000]), Token);
        Assert.Equal([new ContentRange(0, bytes.Length)], whole.Written);
        var file = await naqel.Locations.CompleteUploadAsync("media", upload.Id, Token);

        Assert.Equal(("films/new/a.mkv", (long?)bytes.Length), (file.Path, file.Size));
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(_temp, "media", "films", "new", "a.mkv")));
        Assert.Single(Directory.GetFiles(Path.Combine(_temp, "media", "films", "new")));
        // For whoever didn't get the answer
        Assert.Equal(file, await naqel.Locations.CompleteUploadAsync("media", upload.Id, Token));
        Assert.Empty(Directory.GetFiles(Path.Combine(Data, "uploads")));
    }

    // What the server has once it noticed that the connection is gone
    private static async Task<LocationUpload> WrittenAsync(INaqel naqel, string name, string id, long atLeast)
    {
        LocationUpload? upload = null;
        await Eventually.Async(() => (upload = naqel.Locations.GetUploadAsync(name, id, Token).Result).Written.Sum(range => range.Length) >= atLeast, "what arrived was kept");
        return upload!;
    }

    [Fact]
    public async Task An_upload_to_a_server_that_takes_files_only_whole_goes_on_after_a_break_and_begins_anew_after_a_restart()
    {
        var naqel = await StartAsync(localFiles: false, builtIns: Cloud());
        await naqel.Locations.AddAsync(new AddLocationRequest("cloud", "cloud") { Settings = new Dictionary<string, string> { ["path"] = Path.Combine(_temp, "cloud") } }, Token);
        var bytes = Bytes(3_000_000);
        var upload = await naqel.Locations.CreateUploadAsync("cloud", new CreateUploadRequest("a.bin", bytes.Length), Token);
        Assert.False(upload.AnyOrder);
        await naqel.Locations.WriteUploadAsync("cloud", upload.Id, 0, new MemoryStream(bytes[..1_000_000]), Token);
        await StopAsync(naqel);
        naqel = await StartAsync(localFiles: false, builtIns: Cloud());

        Assert.Empty((await naqel.Locations.GetUploadAsync("cloud", upload.Id, Token)).Written);
        Assert.Equal("locations.uploadOffset", await KeyOfAsync(() => naqel.Locations.WriteUploadAsync("cloud", upload.Id, 1_000_000, new MemoryStream(bytes[1_000_000..]), Token)));
        await BreakOffAsync(naqel, "cloud", upload.Id, bytes[..1_500_000]);
        var written = Assert.Single((await WrittenAsync(naqel, "cloud", upload.Id, 1)).Written);
        // A little of what's there already comes again
        var from = (int)written.Length / 2;
        var whole = await naqel.Locations.WriteUploadAsync("cloud", upload.Id, from, new MemoryStream(bytes[from..]), Token);
        Assert.Equal([new ContentRange(0, bytes.Length)], whole.Written);
        await naqel.Locations.CompleteUploadAsync("cloud", upload.Id, Token);

        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(_temp, "cloud", "a.bin")));
        // Nor the partial file from before the restart
        Assert.Single(Directory.GetFiles(Path.Combine(_temp, "cloud")));
    }

    [Fact]
    public async Task A_server_that_refuses_an_upload_says_why_and_it_can_begin_anew()
    {
        var refusals = 1;
        var naqel = await StartAsync(localFiles: false, builtIns: Cloud(target => new LeavingTarget(target, () =>
        {
            if (Interlocked.Decrement(ref refusals) >= 0)
            {
                throw new TransferException("The disk is full", TransferErrorKind.InsufficientStorage, side: TransferSide.Target);
            }
        })));
        await naqel.Locations.AddAsync(new AddLocationRequest("cloud", "cloud") { Settings = new Dictionary<string, string> { ["path"] = Path.Combine(_temp, "cloud") } }, Token);
        var bytes = Bytes(100_000);
        var upload = await naqel.Locations.CreateUploadAsync("cloud", new CreateUploadRequest("a.bin", bytes.Length), Token);

        var error = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.WriteUploadAsync("cloud", upload.Id, 0, new MemoryStream(bytes), Token));

        Assert.Contains("The disk is full", error.Message, StringComparison.Ordinal);
        Assert.Empty((await naqel.Locations.GetUploadAsync("cloud", upload.Id, Token)).Written);
        await naqel.Locations.WriteUploadAsync("cloud", upload.Id, 0, new MemoryStream(bytes), Token);
        await naqel.Locations.CompleteUploadAsync("cloud", upload.Id, Token);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(_temp, "cloud", "a.bin")));
    }

    [Fact]
    public async Task An_upload_keeps_what_is_there_unless_its_told_otherwise()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "media", Path.Combine(_temp, "media"));
        var there = WriteFile("media/a.txt", "there");

        async Task<LocationItem> UploadAsync(string path, WriteMode mode)
        {
            var upload = await naqel.Locations.CreateUploadAsync("media", new CreateUploadRequest(path, 3) { Mode = mode }, Token);
            await naqel.Locations.WriteUploadAsync("media", upload.Id, 0, new MemoryStream("new"u8.ToArray()), Token);
            return await naqel.Locations.CompleteUploadAsync("media", upload.Id, Token);
        }

        Assert.Equal(NaqelErrorCode.AlreadyExists, await CodeOfAsync(() => UploadAsync("a.txt", WriteMode.Fail)));
        Assert.Equal("a (1).txt", (await UploadAsync("a.txt", WriteMode.KeepBoth)).Path);
        Assert.Equal("there", File.ReadAllText(there));
        Assert.Equal("a.txt", (await UploadAsync("a.txt", WriteMode.Overwrite)).Path);
        Assert.Equal("new", File.ReadAllText(there));
        Directory.CreateDirectory(Path.Combine(_temp, "media", "folder"));
        Assert.Equal(NaqelErrorCode.AlreadyExists, await CodeOfAsync(() => UploadAsync("folder", WriteMode.Overwrite)));
        // One that came while it was written
        var late = await naqel.Locations.CreateUploadAsync("media", new CreateUploadRequest("late.txt", 0), Token);
        var other = WriteFile("media/late.txt", "other");
        Assert.Equal(NaqelErrorCode.AlreadyExists, await CodeOfAsync(() => naqel.Locations.CompleteUploadAsync("media", late.Id, Token)));
        File.Delete(other);
        Assert.Equal(0, (await naqel.Locations.CompleteUploadAsync("media", late.Id, Token)).Size);
    }

    [Fact]
    public async Task An_upload_takes_no_more_than_its_length_and_nobody_else_writes_its_file()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "media", Path.Combine(_temp, "media"));
        await FolderAsync(naqel, "other", Path.Combine(_temp, "other"));
        var upload = await naqel.Locations.CreateUploadAsync("media", new CreateUploadRequest("films/a.txt", 5), Token);

        Assert.Equal("locations.uploadTooLong", await KeyOfAsync(() => naqel.Locations.WriteUploadAsync("media", upload.Id, 0, new MemoryStream("too long"u8.ToArray()), Token)));
        Assert.Equal("locations.uploadTooLong", await KeyOfAsync(() => naqel.Locations.WriteUploadAsync("media", upload.Id, 6, new MemoryStream([1]), Token)));
        Assert.Equal("locations.beingWritten", await KeyOfAsync(() => naqel.Locations.CreateUploadAsync("media", new CreateUploadRequest("films/a.txt", 5), Token)));
        Assert.Equal("locations.beingWritten", await KeyOfAsync(() => naqel.Locations.MoveAsync("media", new MoveItemRequest("films", "series"), Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.GetUploadAsync("other", upload.Id, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.CreateUploadAsync("media", new CreateUploadRequest("b.txt", -1), Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.CreateUploadAsync("media", new CreateUploadRequest(".naqel-trash/b.txt", 1), Token)));

        await naqel.Locations.CancelUploadAsync("media", upload.Id, Token);
        Assert.Empty(Directory.GetFiles(Path.Combine(_temp, "media", "films")));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.GetUploadAsync("media", upload.Id, Token)));
        await naqel.Locations.CreateUploadAsync("media", new CreateUploadRequest("films/a.txt", 5), Token);
    }

    // Sends some of an upload, after which whoever sends it is gone
    private static async Task BreakOffAsync(INaqel naqel, string name, string id, byte[] content)
    {
        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using var sent = new LeavingStream(content, leaving);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => naqel.Locations.WriteUploadAsync(name, id, 0, sent, leaving.Token));
    }

    private sealed class LeavingStream(byte[] content, CancellationTokenSource leaving) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position < Length ? base.ReadAsync(buffer, cancellationToken) : LeaveAsync();

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(ToArray(), cancellationToken);
            Position = Length;
            await LeaveAsync();
        }

        private async ValueTask<int> LeaveAsync()
        {
            await leaving.CancelAsync();
            throw new OperationCanceledException(leaving.Token);
        }
    }
}
