using MonoTorrent;
using Naqel.Manager;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// Whole torrents where files are only taken from their start to their end, on <see cref="SequentialStorage"/> and to a link:
/// through a buffer of a fixed size, whatever happens meanwhile, and shared from there where that can be.
/// </summary>
public sealed class TorrentInOrderTests : TorrentTests
{
    private const int PieceLength = 64 * 1024;
    // Eight pieces
    private const long BufferSize = 8 * PieceLength;

    // Files that share their pieces with others, one within a piece, one of nothing, and one larger than the buffer
    private static readonly (string Path, int Length)[] Mixed =
        [("disc/one.bin", 150_000), ("disc/two.bin", 5_000), ("disc/empty.txt", 0), ("large.bin", 1_500_001), ("three.bin", 100_000), ("cover.jpg", 40_000)];

    // Soon, so that no test waits for long
    private static readonly TorrentRunOptions Quick = new()
    {
        Store = new TorrentStoreOptions { FirstWait = TimeSpan.FromMilliseconds(20), LongestWait = TimeSpan.FromMilliseconds(100), Patience = TimeSpan.FromSeconds(1), CloseTime = TimeSpan.FromSeconds(1) },
        KeepInterval = TimeSpan.FromMilliseconds(100),
        FlushInterval = TimeSpan.FromMilliseconds(300),
        FirstWait = TimeSpan.FromMilliseconds(100),
        LongestWait = TimeSpan.FromMilliseconds(200),
        SendAgainAfter = TimeSpan.FromMilliseconds(100)
    };

    private readonly StorageLocations _locations = new();
    private readonly CancellationTokenSource _watching = new();
    private SequentialStorage _server;
    private Task _watch = Task.CompletedTask;
    private long _mostUsed;

    public TorrentInOrderTests()
    {
        _server = new SequentialStorage(ServerFolder);
        _locations.Add("server", _server);
    }

    private string ServerFolder => Path.Combine(Temp, "server");

    private long Total => Swarm.Files.Sum(file => (long)file.Content.Length);

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        _watch = Task.Run(WatchAsync, CancellationToken.None);
    }

    public override async ValueTask DisposeAsync()
    {
        await _watching.CancelAsync();
        await _watch;
        _watching.Dispose();
        await base.DisposeAsync();
    }

    [Theory]
    [InlineData(TorrentType.V1Only, false)]
    [InlineData(TorrentType.V1Only, true)]
    [InlineData(TorrentType.V1V2Hybrid, false)]
    [InlineData(TorrentType.V2Only, false)]
    [InlineData(TorrentType.V1OnlyWithPaddingFiles, false)]
    public async Task A_torrent_larger_than_the_buffer_goes_through_it_and_is_shared_from_its_storage(TorrentType type, bool magnet)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, type, Mixed);
        await using var manager = await StartAsync(ratio: 1);

        var id = await AddAsync(manager, magnet: magnet);
        await UntilAsync(manager, id, JobState.Seeding);

        AssertSaved();
        AssertNothingHere();
        Assert.InRange(_mostUsed, 1, BufferSize);
        // Nothing came twice but what was on its way as a connection broke off, which is no more than the buffer has room for,
        // and what's between files that begin with a piece is zeros
        Assert.InRange(Swarm.Sent, Total, (Torrent.Load(Swarm.TorrentFile).PieceCount + 2) * PieceLength + (Swarm.Connections - 1) * BufferSize);
        await Swarm.StopSeedAsync();
        await AssertSharedAsync();
        await UntilAsync(manager, id, JobState.Completed);
        AssertSaved();
    }

    [Fact]
    public async Task With_a_storage_slower_than_the_peers_no_more_is_asked_for_than_there_is_room_for()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        _server.BytesPerSecond = 600_000;
        await using var manager = await StartAsync();
        var id = await AddAsync(manager);
        var most = 0L;
        await EventuallyAsync(() =>
        {
            most = Math.Max(most, Swarm.Sent - _server.Written);
            return manager.Find(id)!.State == JobState.Completed;
        }, "it completes");

        AssertSaved();
        Assert.InRange(_mostUsed, 1, BufferSize);
        // Up to a piece is passed on that another file needs too
        Assert.InRange(most, 1, BufferSize + 2 * PieceLength);
    }

    [Fact]
    public async Task Whats_saved_is_shared_from_its_storage_while_the_rest_still_comes()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        _server.BytesPerSecond = 300_000;
        await using var manager = await StartAsync();
        var id = await AddAsync(manager);
        await EventuallyAsync(() => File.Exists(Path.Combine(ServerFolder, Swarm.FolderName, "disc", "one.bin")), "the first file is saved");

        // Then only the job has any of it
        await Swarm.StopSeedAsync();
        await Swarm.FetchPiecesAsync([0, 1], Token);

        Assert.Equal(JobState.Transferring, manager.Find(id)!.State);
        Assert.InRange(_server.Read, 2 * PieceLength, long.MaxValue);
    }

    [Fact]
    public async Task A_file_whose_upload_breaks_off_is_sent_again_from_the_buffer_and_a_larger_one_is_downloaded_again()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        var left = 5;
        _server.BreaksOff = (path, at) => path.Contains("one.bin", StringComparison.Ordinal) && at > 50_000 && Interlocked.Decrement(ref left) >= 0;
        await using var manager = await StartAsync();
        var small = await AddAsync(manager);
        await UntilAsync(manager, small, JobState.Completed);
        AssertSaved();
        Assert.True(left < 0);
        Assert.InRange(Swarm.Sent, Total, Total + 2 * PieceLength);
        await manager.RemoveAsync(small, deleteData: true, Token);
        Assert.Empty(FilesThere());

        var before = Swarm.Sent;
        left = 1;
        _server.BreaksOff = (path, at) => path.Contains("large.bin", StringComparison.Ordinal) && at > 1_000_000 && Interlocked.Decrement(ref left) >= 0;
        var large = await AddAsync(manager);
        await UntilAsync(manager, large, JobState.Completed);

        AssertSaved();
        Assert.InRange(_mostUsed, 1, BufferSize);
        // All of that one, and what's in the buffer after it, but none that was saved
        Assert.InRange(Swarm.Sent - before, Total + 900_000, Total + 1_500_000 + 4 * PieceLength);
    }

    [Fact]
    public async Task A_file_too_large_for_the_buffer_whose_uploads_always_break_off_fails_the_torrent_rather_than_be_downloaded_on_and_on()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        _server.BreaksOff = (path, at) => path.Contains("large.bin", StringComparison.Ordinal) && at > 1_000_000;
        await using var manager = await StartAsync();
        var id = await AddAsync(manager);
        await UntilAsync(manager, id, JobState.Failed);

        var error = manager.Find(id)!.Error!;
        Assert.Equal((TransferErrorKind.Network, false), (error.Kind, error.IsTransient));
        Assert.StartsWith("The file 'album/large.bin' couldn't be saved in one go, also after 3 times", error.Message, StringComparison.Ordinal);
        Assert.InRange(Swarm.Sent, 3_000_000, 6_000_000);
        // What was saved is, and nothing unfinished is left
        Assert.DoesNotContain(FilesThere(), StorageFileNames.IsPartial);

        // Resumed once that's over, it goes on
        _server.BreaksOff = null;
        await manager.ResumeAsync(id, Token);
        await UntilAsync(manager, id, JobState.Completed);
        AssertSaved();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_whose_server_is_gone_goes_on_once_its_back(bool forLong)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync(forLong ? null : Quick with { Store = Quick.Store with { Patience = TimeSpan.FromMinutes(1) } });
        _server.BytesPerSecond = 1_000_000;
        var id = await AddAsync(manager);
        await EventuallyAsync(() => _server.Written > 700_000, "it uploads");
        _server.Gone = true;
        if (forLong)
        {
            await UntilAsync(manager, id, JobState.Queued);
            var waiting = manager.Find(id)!;
            Assert.Equal(("The server doesn't answer", TransferErrorKind.Network, true), (waiting.Error!.Message, waiting.Error.Kind, waiting.WaitsUntil > DateTimeOffset.UtcNow));
        }
        else
        {
            var uploads = _server.Uploads;
            await Task.Delay(500, Token);
            Assert.Equal((JobState.Transferring, uploads), (manager.Find(id)!.State, _server.Uploads));
        }
        _server.Gone = false;
        if (forLong)
        {
            await manager.ResumeAsync(id, Token);
        }
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved();
        // Only the file it was at starts over
        Assert.InRange(Swarm.Sent, Total, Total + 1_500_000);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_paused_or_running_as_Naqel_ends_goes_on_after_the_restart_with_whats_saved_and_in_the_buffer(bool paused)
    {
        // All fit in the buffer, one after the other
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, [.. Enumerable.Range(0, 10).Select(number => ($"{number}.bin", 150_000))]);
        _server.BytesPerSecond = 100_000;
        string id;
        await using (var manager = await StartAsync())
        {
            id = await AddAsync(manager);
            await EventuallyAsync(() => manager.Find(id)!.Progress.Files.Any(file => file.Done), "one is saved");
            // Not only sent, as what's still on its way is sent again
            var pieces = Torrent.Load(Swarm.TorrentFile).PieceCount;
            await EventuallyAsync(async () => Math.Round((await ViewAsync(manager, id)).Downloaded * pieces) >= 8, "more is there");
            if (paused)
            {
                await manager.PauseAsync(id, Token);
                Assert.Equal(JobState.Paused, manager.Find(id)!.State);
                Assert.All(FilesThere(), path => Assert.False(StorageFileNames.IsPartial(path)));
            }
        }
        Assert.InRange(FilesThere().Count, 1, 5);
        _server.BytesPerSecond = 0;
        await using (var manager = await StartAsync())
        {
            var files = manager.Find(id)!.Progress.Files;
            // One saved just as it stopped counts only once it goes on
            Assert.InRange(files.Count(file => file.Done), FilesThere().Count - 1, FilesThere().Count);
            if (paused)
            {
                await manager.ResumeAsync(id, Token);
            }
            await UntilAsync(manager, id, JobState.Completed);
        }

        AssertSaved();
        // But for the pieces on their way as it stopped
        Assert.InRange(Swarm.Sent, Total, Total + 4 * PieceLength);
    }

    [Fact]
    public async Task Of_files_chosen_that_share_pieces_with_others_only_they_are_saved_and_whats_whole_of_them_shared()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync(ratio: 1);
        var id = await AddAsync(manager, files: PlacesOf("disc/two.bin", "three.bin"));
        await UntilAsync(manager, id, JobState.Seeding);

        AssertSaved("disc/two.bin", "three.bin");
        AssertNothingHere();
        Assert.Equal(["disc/two.bin", "three.bin"], manager.Find(id)!.Progress.Files.Select(file => file.Path));
        // Shared on after a restart, it downloads nothing more
        var sent = Swarm.Sent;
        await manager.PauseAsync(id, Token);
        await manager.ResumeAsync(id, Token);
        await UntilAsync(manager, id, JobState.Seeding);
        await EventuallyAsync(async () => (await ViewAsync(manager, id)).Peers > 0, "it's connected to the seed");
        Assert.Equal(sent, Swarm.Sent);
        await ((BitTorrentEngine)manager.Engines.Single()).ApplyAsync(((BitTorrentEngine)manager.Engines.Single()).Options with { SeedRatio = 0 });
        await UntilAsync(manager, id, JobState.Completed);
        AssertSaved("disc/two.bin", "three.bin");
    }

    [Fact]
    public async Task To_a_link_its_files_are_uploaded_and_it_completes_without_seeding()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        var links = new UploadLinks();
        await using var manager = await StartAsync(ratio: 1, configure: options => options.Engines.Add(new NaqelEngine(new NaqelEngineOptions { TargetResolvers = { links } })));
        var id = await AddAsync(manager, "https://example.test/in/");
        await UntilAsync(manager, id, JobState.Completed);

        Assert.Equal(Swarm.Files.Select(file => $"https://example.test/in/album/{file.Path}").Order(StringComparer.Ordinal), links.Uploads.Keys.Select(link => link.AbsoluteUri).Order(StringComparer.Ordinal));
        Assert.All(Swarm.Files, file => Assert.Equal(file.Content, links.Uploads[new Uri($"https://example.test/in/album/{file.Path}")].Session.Data));
        Assert.Equal(1, (await ViewAsync(manager, id)).Downloaded);
        AssertNothingHere();
    }

    [Fact]
    public async Task From_a_storage_that_only_reads_files_from_their_start_it_isnt_shared()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        _server = new SequentialStorage(ServerFolder) { SupportsRanges = false };
        _locations.Remove("server");
        _locations.Add("server", _server);
        await using var manager = await StartAsync(ratio: 1);
        var id = await AddAsync(manager);
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved();
        Assert.Equal((null, 0), (manager.Find(id)!.Error, _server.Read));
    }

    [Fact]
    public async Task Files_there_already_that_are_the_torrents_are_the_jobs_without_downloading_them()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        foreach (var (path, content) in Swarm.Files.Where(file => file.Path != "cover.jpg"))
        {
            Put(path, content);
        }
        await using var manager = await StartAsync(ratio: 1);
        var id = await AddAsync(manager);
        await UntilAsync(manager, id, JobState.Seeding);

        AssertSaved();
        // The last file, and the end of the one before it that shares its piece
        Assert.InRange(Swarm.Sent, 1, 2 * PieceLength);
        Assert.Equal(1, _server.Uploads);
        await Swarm.StopSeedAsync();
        await AssertSharedAsync();
        await manager.RemoveAsync(id, deleteData: true, Token);
        Assert.Empty(FilesThere());
    }

    [Theory]
    [InlineData("large.bin", 700_000)]
    // In a piece it shares with the next one, which isn't there
    [InlineData("disc/one.bin", 149_999)]
    public async Task One_there_already_thats_only_partly_right_is_left_alone(string path, int wrong)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        byte[] damaged = [.. Swarm.Files.Single(file => file.Path == path).Content];
        damaged[wrong] ^= 1;
        Put(path, damaged);
        await using var manager = await StartAsync();
        var id = await AddAsync(manager);
        await UntilAsync(manager, id, JobState.Completed);

        Assert.Equal(damaged, File.ReadAllBytes(Path.Combine(ServerFolder, "album", path)));
        var saved = Assert.Single(manager.Find(id)!.Progress.Files, file => file.Path == path).Location!;
        Assert.EndsWith(" (1).bin", saved, StringComparison.Ordinal);
        Assert.Equal(Swarm.Files.Single(file => file.Path == path).Content, File.ReadAllBytes(Path.Combine(ServerFolder, "album", StorageFileNames.WithNumber(path, 1))));
        Assert.Equal(Mixed.Length + 1, FilesThere().Count);
    }

    [Theory]
    [InlineData(WriteMode.Overwrite)]
    [InlineData(WriteMode.Fail)]
    public async Task Another_file_of_the_same_name_is_dealt_with_as_the_transfer_says(WriteMode mode)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        Put("cover.jpg", [1, 2, 3]);
        await using var manager = await StartAsync();
        var id = (await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://server/"), writeMode: mode, cancellationToken: Token)).Id;

        if (mode == WriteMode.Fail)
        {
            await UntilAsync(manager, id, JobState.Failed);
            Assert.Equal(TransferErrorKind.AlreadyExists, manager.Find(id)!.Error!.Kind);
            Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(ServerFolder, "album", "cover.jpg")));
        }
        else
        {
            await UntilAsync(manager, id, JobState.Completed);
            AssertSaved();
        }
    }

    [Fact]
    public async Task A_file_the_user_deletes_while_its_shared_already_is_downloaded_again()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, [.. Enumerable.Range(0, 6).Select(number => ($"{number}.bin", 150_000))]);
        _server.BytesPerSecond = 150_000;
        await using var manager = await StartAsync();
        var id = await AddAsync(manager);
        await EventuallyAsync(() => manager.Find(id)!.Progress.Files[0].Done, "one is saved");
        await manager.PauseAsync(id, Token);
        File.Delete(Path.Combine(ServerFolder, "album", "0.bin"));
        _server.BytesPerSecond = 0;
        await manager.ResumeAsync(id, Token);
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved();
    }

    [Fact]
    public async Task What_a_disk_spoils_in_the_buffer_is_noticed_and_downloaded_again()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, [.. Enumerable.Range(0, 6).Select(number => ($"{number}.bin", 150_000))]);
        _server.BytesPerSecond = 150_000;
        await using var manager = await StartAsync();
        var id = await AddAsync(manager);
        await EventuallyAsync(() => Swarm.Sent >= BufferSize, "the buffer is full");
        var buffer = Assert.Single(Directory.GetFiles(WorkDirectory, "*", SearchOption.AllDirectories));
        using (var file = File.OpenHandle(buffer, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            RandomAccess.Write(file, new byte[BufferSize], 0);
        }
        _server.BytesPerSecond = 0;
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved();
        Assert.InRange(Swarm.Sent, Total + PieceLength, 2 * Total);
    }

    [Fact]
    public async Task Where_the_buffer_cant_be_written_the_torrent_fails_saying_so()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync();
        Directory.CreateDirectory(Temp);
        if (Directory.Exists(WorkDirectory))
        {
            Directory.Delete(WorkDirectory, recursive: true);
        }
        File.WriteAllText(WorkDirectory, "");
        var id = await AddAsync(manager);
        await UntilAsync(manager, id, JobState.Failed);

        Assert.StartsWith("The work folder ", manager.Find(id)!.Error!.Message, StringComparison.Ordinal);
        File.Delete(WorkDirectory);
        await manager.ResumeAsync(id, Token);
        await UntilAsync(manager, id, JobState.Completed);
        AssertSaved();
    }

    [Fact]
    public async Task Shared_from_a_server_thats_gone_it_shares_on_once_its_back()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync(ratio: 1);
        var id = await AddAsync(manager);
        await UntilAsync(manager, id, JobState.Seeding);
        // As after a restart, nothing of it is in memory
        await manager.PauseAsync(id, Token);
        await manager.ResumeAsync(id, Token);
        await UntilAsync(manager, id, JobState.Seeding);
        await Swarm.StopSeedAsync();

        _server.Gone = true;
        var fetching = AssertSharedAsync();
        await EventuallyAsync(async () => (await ViewAsync(manager, id)).Unavailable, "it says that its storage is gone");
        _server.Gone = false;

        await fetching;
        await UntilAsync(manager, id, JobState.Completed);
    }

    [Fact]
    public async Task It_says_how_far_it_is_by_what_the_storage_has()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        _server.BytesPerSecond = 400_000;
        await using var manager = await StartAsync();
        var id = await AddAsync(manager);
        await EventuallyAsync(() => manager.Find(id)!.Progress.Transferred > 400_000, "it's on its way");
        var (progress, view) = (manager.Find(id)!.Progress, await ViewAsync(manager, id));

        // With what each of up to four uploads has just read, before it counts as written
        Assert.InRange(progress.Transferred, 400_000, _server.Written + 4 * SequentialStorage.ReadsAtOnce);
        Assert.Equal(progress.Transferred, progress.Files.Sum(file => file.Transferred));
        Assert.InRange(progress.Rate, 1, long.MaxValue);
        // What's in the buffer came too
        Assert.InRange(view.Downloaded, (double)progress.Transferred / Total, 1);
        await UntilAsync(manager, id, JobState.Completed);
        Assert.Equal(Total, manager.Find(id)!.Progress.Transferred);
    }

    [Theory]
    [InlineData(TorrentType.V1Only)]
    [InlineData(TorrentType.V1V2Hybrid)]
    [InlineData(TorrentType.V2Only)]
    [InlineData(TorrentType.V1OnlyWithPaddingFiles)]
    public async Task One_thats_to_fit_the_work_folder_is_all_there_before_its_storage_has_it_and_shared_from_that_once_it_does(TorrentType type)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, type, Mixed);
        _server.BytesPerSecond = 50_000;
        await using var manager = await StartAsync(ratio: 1, configure: Preferring);
        var id = await AddAsync(manager);
        await UntilAsync(manager, id, JobState.Saving);

        // Far more than goes through the buffer otherwise
        var progress = manager.Find(id)!.Progress;
        Assert.Equal((Total, Total), (progress.Transferred, progress.Total));
        Assert.InRange(progress.Saved!.Value, 0, Total / 2);
        Assert.InRange(_server.Written, 0, Total / 2);
        // And what's there is shared already
        await Swarm.StopSeedAsync();
        await AssertSharedAsync();
        _server.BytesPerSecond = 0;
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved();
        AssertNothingHere();
    }

    [Fact]
    public async Task One_that_doesnt_fit_the_work_folder_goes_through_the_buffer_at_once()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync(configure: options =>
        {
            Preferring(options);
            options.WorkFolderLimit = Total;
        });
        var id = await AddAsync(manager);
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved();
        Assert.InRange(_mostUsed, 1, BufferSize);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Where_its_storage_only_reads_files_from_their_start_its_shared_from_the_work_folder(bool link)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        _server = new SequentialStorage(ServerFolder) { SupportsRanges = false };
        _locations.Remove("server");
        _locations.Add("server", _server);
        void Configure(JobManagerOptions options)
        {
            Preferring(options);
            options.Engines.Add(new NaqelEngine(new NaqelEngineOptions { TargetResolvers = { new UploadLinks() } }));
        }
        string id;
        await using (var manager = await StartAsync(ratio: 1, configure: Configure))
        {
            id = await AddAsync(manager, link ? "https://example.test/in/" : "location://server/");
            await UntilAsync(manager, id, JobState.Seeding);
        }
        await Swarm.StopSeedAsync();
        await using (var manager = await StartAsync(ratio: 1, configure: Configure))
        {
            await UntilAsync(manager, id, JobState.Seeding);
            await AssertSharedAsync();
            await UntilAsync(manager, id, JobState.Completed);
            await EventuallyAsync(() => UsedBy(WorkDirectory) == 0, "nothing's left of it here");
        }
        Assert.Equal(0, _server.Read);
    }

    [Fact]
    public async Task One_in_the_work_folder_goes_on_there_after_a_restart_also_when_the_user_wants_that_no_more()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        _server.BytesPerSecond = 100_000;
        string id;
        long there;
        await using (var manager = await StartAsync(configure: Preferring))
        {
            id = await AddAsync(manager, limit: 200_000);
            await EventuallyAsync(() => manager.Find(id)!.Progress.Transferred > Total / 4, "some of it is there");
            there = manager.Find(id)!.Progress.Transferred;
        }
        var sent = Swarm.Sent;
        // Not all, or there'd be nothing to go on with. More than the limit says may be on its way, as it's granted in lumps
        Assert.InRange(sent, Total / 4, Total - 4 * PieceLength);
        _server.BytesPerSecond = 0;
        await using (var manager = await StartAsync())
        {
            await UntilAsync(manager, id, JobState.Completed);
        }

        AssertSaved();
        // What was there isn't sent again, unlike what was on its way as it stopped
        Assert.InRange(Swarm.Sent - sent, Total - sent, Total - there + 4 * PieceLength);
        AssertNothingHere();
    }

    [Fact]
    public async Task Of_files_chosen_only_they_go_through_the_work_folder_and_whats_whole_of_them_is_shared()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync(ratio: 1, configure: Preferring);
        var id = await AddAsync(manager, files: PlacesOf("large.bin", "cover.jpg"));
        await UntilAsync(manager, id, JobState.Seeding);

        AssertSaved("large.bin", "cover.jpg");
        AssertNothingHere();
        Assert.InRange(Swarm.Sent, 1_540_000, 1_540_000 + 4 * PieceLength);
        await Swarm.StopSeedAsync();
        await Swarm.FetchPiecesAsync([10, 11], Token);
    }

    [Fact]
    public async Task What_a_disk_spoils_in_the_work_folder_is_noticed_and_downloaded_again()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        _server.BytesPerSecond = 50_000;
        await using var manager = await StartAsync(configure: Preferring);
        var id = await AddAsync(manager);
        await UntilAsync(manager, id, JobState.Saving);
        var there = Assert.Single(Directory.GetFiles(WorkDirectory, "*", SearchOption.AllDirectories));
        using (var file = File.OpenHandle(there, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            RandomAccess.Write(file, new byte[4 * PieceLength], 8 * PieceLength);
        }
        _server.BytesPerSecond = 0;
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved();
        Assert.InRange(Swarm.Sent, Total + PieceLength, Total + 6 * PieceLength);
    }

    private static void Preferring(JobManagerOptions options) => options.PrefersWorkFolder = true;

    private async Task<JobManager> StartAsync(TorrentRunOptions? run = null, double ratio = 0, long bufferSize = BufferSize, Action<JobManagerOptions>? configure = null)
    {
        var manager = Manager(new BitTorrentOptions { SeedRatio = ratio, BufferSize = bufferSize }, _locations, run: run ?? Quick, configure: configure);
        await manager.StartAsync(Token);
        return manager;
    }

    private async Task<string> AddAsync(JobManager manager, string destination = "location://server/", bool magnet = false, long limit = 0, string? files = null) =>
        (await manager.AddAsync(magnet ? Swarm.MagnetLink : new Uri(Swarm.TorrentFile), new Uri(destination), limits: new JobLimits { MaxBytesPerSecond = limit },
            resolverSettings: files == null ? null : Files(files), cancellationToken: Token)).Id;

    // What its page says of it
    private static async Task<(double Downloaded, int Peers, bool Unavailable)> ViewAsync(JobManager manager, string id)
    {
        var blocks = (await manager.GetViewAsync(id, Token))!.Blocks;
        var groups = blocks.OfType<GroupBlock>().ToList();
        return (Assert.IsType<FactsBlock>(groups[2].Blocks[0]).Facts.Single(fact => fact.Key == "has").Number!.Value, Assert.IsType<TableBlock>(groups[0].Blocks[0]).Rows.Count,
            blocks.OfType<NoticeBlock>().Any(notice => notice.Key == "notices.storageUnavailable"));
    }

    private static async Task EventuallyAsync(Func<Task<bool>> condition, string because)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (!await condition())
        {
            await Task.Delay(20, timeout.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Assert.False(timeout.IsCancellationRequested, $"Timed out waiting until {because}");
        }
    }

    // As MonoTorrent has them, which puts empty ones first
    private string PlacesOf(params string[] paths) =>
        string.Join(',', Torrent.Load(Swarm.TorrentFile).Files.Select((file, place) => (Path: file.Path.ToString().Replace('\\', '/'), place)).Where(file => paths.Contains(file.Path)).Select(file => file.place));

    private void Put(string path, byte[] content)
    {
        var full = Path.Combine(ServerFolder, "album", path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
    }

    private List<string> FilesThere() =>
        [.. Directory.GetFiles(ServerFolder, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(ServerFolder, path).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    // What's there is what the seed has, these files or all, and nothing else
    private void AssertSaved(params string[] paths)
    {
        var files = Swarm.Files.Where(file => paths.Length == 0 || paths.Contains(file.Path)).ToList();
        Assert.Equal(files.Select(file => "album/" + file.Path).Order(StringComparer.Ordinal), FilesThere());
        Assert.All(files, file => Assert.True(file.Content.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(ServerFolder, "album", file.Path))), file.Path));
    }

    // Neither the engine's folder nor the jobs' own has any of the content
    private void AssertNothingHere()
    {
        Assert.Equal(0, UsedBy(WorkDirectory));
        Assert.Equal(0, UsedBy(Path.Combine(EngineDirectory, "files")));
    }

    private async Task AssertSharedAsync()
    {
        var fetched = await Swarm.FetchFilesAsync(Token);
        Assert.All(Swarm.Files.Zip(fetched), file => Assert.True(file.First.Content.AsSpan().SequenceEqual(file.Second), file.First.Path));
    }

    // The most the work folder ever had
    private async Task WatchAsync()
    {
        while (!_watching.IsCancellationRequested)
        {
            _mostUsed = Math.Max(_mostUsed, UsedBy(WorkDirectory));
            await Task.Delay(1, _watching.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private static long UsedBy(string folder)
    {
        try
        {
            // Each asked itself, as on Windows its folder says how large one is only once it's closed
            return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length) : 0;
        }
        catch (IOException)
        {
            // Something was deleted meanwhile
            return 0;
        }
    }
}
