using System.IO.Compression;
using System.Text;
using Naqel.Contracts;
using Naqel.Manager.Tests.Fakes;

namespace Naqel.Application.Tests;

/// <summary>
/// What the contract tests can't show of reading and writing what's in a location: ZIP files too large to make, parts of an
/// upload whose connection hangs, uploads nobody goes on with, and a file that changes while it's read.
/// </summary>
public sealed class LocationContentsTests : IAsyncLifetime
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "LocationContentsTests", Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private NaqelApp _naqel = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Media => Path.Combine(_temp, "media");

    public async ValueTask InitializeAsync()
    {
        _naqel = await NaqelApp.StartAsync(new NaqelAppOptions { DataDirectory = Path.Combine(_temp, "data"), DefaultPluginSources = [], TimeProvider = _time }, Token);
        await _naqel.Locations.AddAsync(new AddLocationRequest("media", NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = Media } }, Token);
    }

    public async ValueTask DisposeAsync()
    {
        await _naqel.DisposeAsync();
        Directory.Delete(_temp, recursive: true);
    }

    [Fact]
    public void The_checksum_of_two_pieces_together_is_that_of_all_of_it()
    {
        var content = new byte[100_003];
        new Random(1).NextBytes(content);

        Assert.Equal(0xCBF43926, Crc32.Append(0, "123456789"u8));
        foreach (var at in new[] { 0, 1, 7, 65_536, content.Length })
        {
            var (first, second) = (Crc32.Append(0, content.AsSpan(0, at)), Crc32.Append(0, content.AsSpan(at)));
            Assert.Equal(Crc32.Append(0, content), Crc32.Append(first, content.AsSpan(at)));
            Assert.Equal(Crc32.Append(0, content), Crc32.Combine(first, second, content.Length - at));
        }
    }

    [Fact]
    public async Task A_zip_file_with_files_beyond_4_gb_and_more_than_65535_of_them_is_read_by_others()
    {
        const long Large = 5L * 1024 * 1024 * 1024;
        var modified = new DateTimeOffset(2026, 3, 1, 10, 20, 30, TimeSpan.Zero);
        ZipEntry[] entries = [new("all/", 0, null), new("all/large.bin", Large, modified), new("all/small.txt", 5, modified), .. Enumerable.Range(0, 70_000).Select(i => new ZipEntry($"all/{i}", 0, modified))];
        var checksums = new ZipChecksums();
        for (var block = 0; block * (long)ZipChecksums.BlockLength < Large; block++)
        {
            checksums.Set(1, block, 0);
        }
        await using var content = new ZipContentStream(new ZipLayout(entries), entries, checksums, _ => new FileReader("small.txt", FileSource("small"), new SourceInfo { Length = 5 }, _time), seekable: true);

        using var archive = new ZipArchive(content);

        Assert.Equal(entries.Length, archive.Entries.Count);
        Assert.Equal((Large, Large), (archive.Entries[1].Length, archive.Entries[1].CompressedLength));
        Assert.Equal(modified.UtcDateTime, archive.Entries[1].LastWriteTime.DateTime);
        using var reader = new StreamReader(archive.GetEntry("all/small.txt")!.Open());
        Assert.Equal("small", await reader.ReadToEndAsync(Token));
    }

    [Fact]
    public async Task A_file_that_changes_while_its_read_is_read_no_further()
    {
        var source = FileSource("before");
        await using var reader = new FileReader("before", source, await source.GetInfoAsync(Token), _time);
        var buffer = new byte[3];
        Assert.Equal(3, await reader.ReadAsync(0, buffer, Token));

        await File.WriteAllTextAsync(Path.Combine(_temp, "before"), "after it changed", Token);

        // From elsewhere, so it's opened again
        var changed = await Assert.ThrowsAsync<NaqelException>(async () => await reader.ReadAsync(1, buffer, Token));
        Assert.Equal((NaqelErrorCode.InvalidState, "locations.contentChanged"), (changed.Code, changed.Key));
    }

    private Naqel.Files.FileSource FileSource(string content)
    {
        var path = Path.Combine(_temp, content);
        File.WriteAllText(path, content);
        return Naqel.Files.FileSource.At(path);
    }

    [Fact]
    public async Task A_part_takes_over_from_one_whose_connection_hangs()
    {
        var bytes = Encoding.UTF8.GetBytes(new string('a', 100_000) + new string('b', 100_000));
        var upload = await _naqel.Locations.CreateUploadAsync("media", new CreateUploadRequest("a.txt", bytes.Length), Token);
        var hanging = new HangingStream(bytes[..100_000]);
        var first = _naqel.Locations.WriteUploadAsync("media", upload.Id, 0, hanging, Token);
        await hanging.Hangs;

        var second = await _naqel.Locations.WriteUploadAsync("media", upload.Id, 100_000, new MemoryStream(bytes[100_000..]), Token);

        // It says what's written by the time it's answered, which may be the second's part too
        Assert.True((await first).Written is [{ Offset: 0, Length: 100_000 or 200_000 }], "the first says what's written");
        Assert.Equal([new ContentRange(0, 200_000)], second.Written);
        await _naqel.Locations.CompleteUploadAsync("media", upload.Id, Token);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(Media, "a.txt"), Token));
    }

    [Fact]
    public async Task Parts_are_written_at_once()
    {
        var bytes = new byte[200_000];
        new Random(1).NextBytes(bytes);
        var upload = await _naqel.Locations.CreateUploadAsync("media", new CreateUploadRequest("a.bin", bytes.Length), Token);
        var hanging = new HangingStream(bytes[..50_000]);
        using var stopping = new CancellationTokenSource();
        var first = _naqel.Locations.WriteUploadAsync("media", upload.Id, 0, hanging, stopping.Token);
        await hanging.Hangs;

        // Beyond what the first has reached, so that goes on
        await _naqel.Locations.WriteUploadAsync("media", upload.Id, 100_000, new MemoryStream(bytes[100_000..]), Token);
        Assert.False(first.IsCompleted);
        await stopping.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        var written = (await _naqel.Locations.GetUploadAsync("media", upload.Id, Token)).Written;
        Assert.Equal([new ContentRange(0, 50_000), new ContentRange(100_000, 100_000)], written);
        await _naqel.Locations.WriteUploadAsync("media", upload.Id, 50_000, new MemoryStream(bytes[50_000..100_000]), Token);
        await _naqel.Locations.CompleteUploadAsync("media", upload.Id, Token);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(Media, "a.bin"), Token));
    }

    [Fact]
    public async Task An_upload_nobody_goes_on_with_for_a_day_is_canceled()
    {
        var upload = await _naqel.Locations.CreateUploadAsync("media", new CreateUploadRequest("a.txt", 5), Token);
        await _naqel.Locations.WriteUploadAsync("media", upload.Id, 0, new MemoryStream("he"u8.ToArray()), Token);
        Assert.Single(Directory.GetFiles(Media));

        _time.Advance(TimeSpan.FromHours(23));
        Assert.Equal(2, (await _naqel.Locations.GetUploadAsync("media", upload.Id, Token)).Written[0].Length);
        await Eventually.Async(() =>
        {
            _time.Advance(TimeSpan.FromHours(1));
            return Directory.GetFiles(Media).Length == 0 && Directory.GetFiles(Path.Combine(_temp, "data", "uploads")).Length == 0;
        }, "what was written was deleted, and then what's known of it");

        await Assert.ThrowsAsync<NaqelException>(() => _naqel.Locations.GetUploadAsync("media", upload.Id, Token));
    }

    [Fact]
    public async Task An_archive_nobody_has_read_for_a_week_is_forgotten()
    {
        await File.WriteAllTextAsync(Path.Combine(Directory.CreateDirectory(Media).FullName, "a.txt"), "a", Token);
        Task<LocationArchive> ArchiveAsync(params string[] paths) => _naqel.Locations.CreateArchiveAsync("media", new CreateArchiveRequest(paths), Token);
        var (read, unread) = (await ArchiveAsync("a.txt"), await ArchiveAsync("a.txt", "b.txt"));

        _time.Advance(TimeSpan.FromDays(5));
        await (await _naqel.Locations.OpenArchiveAsync("media", read.Id, Token)).DisposeAsync();
        _time.Advance(TimeSpan.FromDays(5));
        var other = await ArchiveAsync("c.txt");

        Assert.Equal(new[] { read.Id, other.Id }.Order(), Directory.GetFiles(Path.Combine(_temp, "data", "archives")).Select(Path.GetFileNameWithoutExtension).Order());
        await using var again = await _naqel.Locations.OpenArchiveAsync("media", read.Id, Token);
        Assert.Equal("media.zip", again.Name);
        Assert.NotEqual(read.Id, unread.Id);
    }

    // Content of which nothing more comes, though its connection isn't closed
    private sealed class HangingStream(byte[] content) : MemoryStream(content)
    {
        private readonly TaskCompletionSource _hangs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Hangs => _hangs.Task;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position < Length)
            {
                return await base.ReadAsync(buffer, cancellationToken);
            }
            _hangs.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }
}
