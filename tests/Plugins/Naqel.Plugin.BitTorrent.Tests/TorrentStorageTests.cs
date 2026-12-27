using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using MonoTorrent;
using MonoTorrent.Client;
using Naqel.Files;
using Naqel.Manager;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// Torrents saved straight to where they go, a folder or a server that can be gone, lose power and spoil what it's written:
/// what's there in the end is always what the torrent holds, and what was downloaded once isn't again.
/// </summary>
public sealed class TorrentStorageTests : TorrentTests
{
    private const int PieceLength = 64 * 1024;

    // Files that share their pieces with others, one within a piece, one of nothing
    private static readonly (string Path, int Length)[] Mixed =
        [("disc/one.bin", 300_000), ("disc/two.bin", 5_000), ("disc/empty.txt", 0), ("three.bin", 700_001), ("cover.jpg", 40_000)];

    // Soon, so that no test waits for long
    private static readonly TorrentRunOptions Quick = new()
    {
        Store = new TorrentStoreOptions { FirstWait = TimeSpan.FromMilliseconds(20), LongestWait = TimeSpan.FromMilliseconds(100), Patience = TimeSpan.FromSeconds(1), CloseTime = TimeSpan.FromSeconds(1) },
        KeepInterval = TimeSpan.FromMilliseconds(100),
        FlushInterval = TimeSpan.FromMilliseconds(300),
        FirstWait = TimeSpan.FromMilliseconds(100),
        LongestWait = TimeSpan.FromMilliseconds(200)
    };

    private readonly StorageLocations _locations = new();
    private readonly RemoteStorage _server;

    public TorrentStorageTests()
    {
        _server = new RemoteStorage(ServerFolder);
        _locations.Add("server", _server);
        _locations.Add("folder", new FileStorage(FolderOf("folder")));
    }

    private string ServerFolder => FolderOf("server");

    private string FolderOf(string location) => Path.Combine(Temp, location);

    public static TheoryData<string, TorrentType, bool> Everywhere
    {
        get
        {
            var data = new TheoryData<string, TorrentType, bool>();
            foreach (var location in new[] { "folder", "server" })
            {
                data.Add(location, TorrentType.V1Only, false);
                data.Add(location, TorrentType.V1Only, true);
                data.Add(location, TorrentType.V1V2Hybrid, false);
                data.Add(location, TorrentType.V2Only, false);
            }
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Everywhere))]
    public async Task A_torrent_goes_straight_to_its_storage_and_is_shared_from_there_with_nothing_on_this_computers_disk(string location, TorrentType type, bool magnet)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, type, Mixed);
        await using var manager = await StartAsync(ratio: 1);

        var id = await AddAsync(manager, location, magnet: magnet);
        await UntilAsync(manager, id, JobState.Seeding);

        AssertSaved(location);
        // Each is written where it goes, under a name of its own first, and is there under its own only once it's whole
        Assert.Equal(Mixed.Select(file => file.Path).Order(StringComparer.Ordinal), manager.Find(id)!.Progress.Files.Where(file => file is { Done: true, Location: not null }).Select(file => file.Path).Order(StringComparer.Ordinal));
        AssertNothingHere();
        // The seed it came from is gone, so whoever comes has it from the storage
        await Swarm.StopSeedAsync();
        await AssertSharedAsync();
        await UntilAsync(manager, id, JobState.Completed);
        AssertNothingHere();
        await EventuallyAsync(() => _server.Open == 0, "the server's files are closed");
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("server")]
    public async Task While_it_downloads_no_file_has_its_name_before_its_whole_and_removed_it_leaves_nothing(string location)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync();
        var id = await AddAsync(manager, location, limit: 200_000);
        await EventuallyAsync(() => manager.Find(id)!.Progress.Files.Any(file => file is { Done: false, Transferred: > 0 }), "it downloads");

        foreach (var path in FilesIn(location).Where(path => !StorageFileNames.IsPartial(path)))
        {
            var (name, content) = Swarm.Files.Single(file => path == $"album/{file.Path}");
            Assert.Equal(content.Length, new FileInfo(Path.Combine(FolderOf(location), "album", name)).Length);
        }
        Assert.Contains(FilesIn(location), StorageFileNames.IsPartial);
        AssertNothingHere();
        await manager.RemoveAsync(id, deleteData: true, Token);

        Assert.Empty(Directory.GetFileSystemEntries(FolderOf(location)));
        Assert.Equal(0, _server.Open);
        Assert.Empty(Directory.GetFiles(Path.Combine(EngineDirectory, "torrents")));
    }

    [Fact]
    public async Task Blocks_are_written_to_a_server_together_and_it_goes_on_through_a_short_absence()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync(Quick with { Store = Quick.Store with { Patience = TimeSpan.FromSeconds(30) } });
        _server.WriteTime = TimeSpan.FromMilliseconds(20);
        var id = await AddAsync(manager, "server");
        await EventuallyAsync(() => _server.Writes > 2, "it writes");

        _server.Gone = true;
        await Task.Delay(500, Token);
        Assert.Equal(JobState.Transferring, manager.Find(id)!.State);
        _server.Gone = false;
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved("server");
        Assert.InRange(_server.LargestWrite, 16 * 1024 + 1, 64 * 1024);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_whose_server_is_gone_for_long_waits_in_the_queue_and_goes_on_with_what_the_server_still_has(bool losesPower)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        // Nothing is flushed meanwhile
        await using var manager = await StartAsync(Quick with { FlushInterval = TimeSpan.FromMinutes(1) });
        _server.Asked = (_, _) => _server.Gone |= _server.Written > 500_000;
        var id = await AddAsync(manager, "server", limit: 400_000);
        await UntilAsync(manager, id, JobState.Queued);
        var waiting = manager.Find(id)!;
        Assert.Equal(("The server doesn't answer", TransferErrorKind.Network, true), (waiting.Error!.Message, waiting.Error.Kind, waiting.WaitsUntil > DateTimeOffset.UtcNow));
        // The server may have lost all of it, so none counts before it's compared
        var kept = await KeptAsync(id);
        Assert.Equal((0, true), (kept.Sure.TrueCount, kept.Unsure.TrueCount > 0));
        if (losesPower)
        {
            _server.LosePower();
        }
        _server.Asked = null;
        _server.Gone = false;
        await manager.SetJobLimitsAsync(id, JobLimits.None, Token);
        await manager.ResumeAsync(id, Token);
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved("server");
        if (!losesPower)
        {
            // What was there isn't written again, but for the blocks of pieces that weren't whole
            Assert.InRange(_server.Written, 0, Swarm.Files.Sum(file => file.Content.Length) + 5 * PieceLength);
        }
    }

    [Fact]
    public async Task What_a_server_lost_as_its_power_failed_is_noticed_and_downloaded_again()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        // Nothing is flushed before the file is whole
        await using var manager = await StartAsync(Quick with { FlushInterval = TimeSpan.FromMinutes(1), Store = Quick.Store with { Patience = TimeSpan.FromSeconds(30) } });
        var lost = 0;
        _server.Asked = (what, _) =>
        {
            // It starts again just as it's to flush, which its client is told as its files were open
            if (what == "flush" && Interlocked.Exchange(ref lost, 1) == 0)
            {
                _server.LosePower();
                throw new TransferException("The server started again", TransferErrorKind.Network, isTransient: true);
            }
        };
        var id = await AddAsync(manager, "server");
        await UntilAsync(manager, id, JobState.Completed);

        Assert.Equal(1, lost);
        AssertSaved("server");
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("server")]
    public async Task What_a_disk_spoils_is_read_back_and_downloaded_again(string location)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        var spoiled = 0;
        _server.Spoil = (path, position, content) =>
        {
            // One bit, once
            if (path.Contains("three", StringComparison.Ordinal) && position > 200_000 && Interlocked.Exchange(ref spoiled, 1) == 0)
            {
                content[^1] ^= 4;
            }
            return content;
        };
        await using var manager = await StartAsync(configure: options => options.CheckSavedFiles = true);
        var id = await AddAsync(manager, location);
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved(location);
        Assert.Equal(location == "server", spoiled == 1);
        // Only the piece that was spoiled, and those that weren't whole as it was noticed
        Assert.InRange(_server.Written, 0, Swarm.Files.Sum(file => file.Content.Length) + 5 * PieceLength);
    }

    [Fact]
    public async Task One_that_always_spoils_a_file_fails_the_torrent_saying_so_and_never_gives_it_its_name()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        _server.Spoil = (path, position, content) =>
        {
            if (path.Contains("three", StringComparison.Ordinal) && position == 0)
            {
                content[0] ^= 1;
            }
            return content;
        };
        await using var manager = await StartAsync();
        var id = await AddAsync(manager, "server");
        await UntilAsync(manager, id, JobState.Failed);

        // The piece is of all three, so none of them is known to be right
        Assert.Equal((TransferErrorKind.Integrity, "What was written to 'album/disc/one.bin', 'album/disc/two.bin', 'album/three.bin' isn't what's there, also after 3 times"), (manager.Find(id)!.Error!.Kind, manager.Find(id)!.Error!.Message));
        Assert.DoesNotContain("album/disc/two.bin", FilesIn("server"));
        Assert.DoesNotContain("album/three.bin", FilesIn("server"));
        await manager.RemoveAsync(id, cancellationToken: Token);
        Assert.DoesNotContain(FilesIn("server"), StorageFileNames.IsPartial);
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("server")]
    public async Task One_paused_or_running_as_Naqel_ends_goes_on_after_the_restart_with_what_it_has(string location)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        string id;
        long had;
        await using (var manager = await StartAsync())
        {
            id = await AddAsync(manager, location, limit: 400_000);
            await EventuallyAsync(() => manager.Find(id)!.Progress.Transferred > 300_000, "it downloads");
            await manager.PauseAsync(id, Token);
            Assert.Equal((JobState.Paused, 0), (manager.Find(id)!.State, _server.Open));
            had = LengthOf(await KeptAsync(id));
        }
        var sent = Swarm.Sent;

        // While its server is gone, it's there as it was
        _server.Gone = true;
        await using (var manager = await StartAsync())
        {
            await EventuallyAsync(() => manager.Find(id)!.Progress.Transferred == had, "it says what it has");
            Assert.Equal(JobState.Paused, manager.Find(id)!.State);
            _server.Gone = false;
            await manager.ResumeAsync(id, Token);
            await EventuallyAsync(() => manager.Find(id)!.Progress.Transferred > had, "it goes on");
        }
        await using (var manager = await StartAsync())
        {
            await manager.SetJobLimitsAsync(id, JobLimits.None, Token);
            await UntilAsync(manager, id, JobState.Completed);
        }

        AssertSaved(location);
        Assert.InRange(Swarm.Sent - sent, 1, Swarm.Files.Sum(file => file.Content.Length) - had + 10 * PieceLength);
    }

    [Fact]
    public async Task Paused_while_it_compares_what_it_has_it_still_has_to_compare_it()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        string id;
        await using (var manager = await StartAsync())
        {
            id = await AddAsync(manager, "server", limit: 400_000);
            await EventuallyAsync(() => manager.Find(id)!.Progress.Transferred > 400_000, "it downloads");
            await manager.PauseAsync(id, Token);
        }
        // As after a crash, before which nothing was flushed
        var kept = await KeptAsync(id);
        kept.Doubt();
        await Store.SetEngineStateAsync(id, TorrentProgress.Key, kept.Serialize(), Token);
        _server.Asked = (what, _) =>
        {
            if (what == "read")
            {
                Thread.Sleep(100);
            }
        };
        await using (var manager = await StartAsync())
        {
            await manager.ResumeAsync(id, Token);
            await UntilAsync(manager, id, JobState.Checking);
            await manager.PauseAsync(id, Token);

            Assert.Equal(0, (await KeptAsync(id)).Sure.TrueCount);
            _server.Asked = null;
            await manager.SetJobLimitsAsync(id, JobLimits.None, Token);
            await manager.ResumeAsync(id, Token);
            await UntilAsync(manager, id, JobState.Completed);
        }

        AssertSaved("server");
    }

    [Fact]
    public async Task Of_files_chosen_that_share_pieces_with_others_nothing_else_is_left_once_its_shared()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync(ratio: 1);
        var id = await AddAsync(manager, "server", files: PlacesOf("disc/two.bin", "cover.jpg"));
        await UntilAsync(manager, id, JobState.Seeding);

        // What the others have of its pieces is kept to share them
        Assert.Equal(["album/cover.jpg", "album/disc/two.bin"], FilesIn("server").Where(path => !StorageFileNames.IsPartial(path)));
        Assert.Contains("parts", Assert.Single(FilesIn("server"), StorageFileNames.IsPartial), StringComparison.Ordinal);
        Assert.Equal(["disc/two.bin", "cover.jpg"], manager.Find(id)!.Progress.Files.Select(file => file.Path));
        await ((BitTorrentEngine)manager.Engines.Single()).ApplyAsync(((BitTorrentEngine)manager.Engines.Single()).Options with { SeedRatio = 0 });
        await UntilAsync(manager, id, JobState.Completed);

        Assert.Equal(["album/cover.jpg", "album/disc/two.bin"], FilesIn("server"));
        AssertSaved("server", "disc/two.bin", "cover.jpg");
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("server")]
    public async Task Files_there_already_that_are_the_torrents_are_the_jobs_without_downloading_them(string location)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        foreach (var (path, content) in Swarm.Files.Where(file => file.Path != "cover.jpg"))
        {
            Put(location, path, content);
        }
        await using var manager = await StartAsync();
        var id = await AddAsync(manager, location);
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved(location);
        Assert.Equal(5, FilesIn(location).Count);
        // The last file, and the end of the one before it that shares its piece
        Assert.InRange(Swarm.Sent, 1, 2 * PieceLength);
        await manager.RemoveAsync(id, deleteData: true, Token);
        Assert.Empty(FilesIn(location));
    }

    [Theory]
    [InlineData("folder", false)]
    [InlineData("server", false)]
    [InlineData("folder", true)]
    [InlineData("server", true)]
    public async Task One_there_already_thats_partly_right_is_left_alone_and_whats_right_of_it_isnt_downloaded(string location, bool withAnothers)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        byte[] damaged = [.. Swarm.Files.Single(file => file.Path == "three.bin").Content];
        damaged[400_000] ^= 1;
        Put(location, "three.bin", damaged);
        // Another's, which only has the same name and length
        byte[] another = [.. Enumerable.Repeat((byte)7, 40_000)];
        if (withAnothers)
        {
            Put(location, "cover.jpg", another);
        }
        await using var manager = await StartAsync();
        var id = await AddAsync(manager, location);
        await UntilAsync(manager, id, JobState.Completed);

        Assert.Equal(damaged, File.ReadAllBytes(Path.Combine(FolderOf(location), "album", "three.bin")));
        Assert.Equal(Swarm.Files.Single(file => file.Path == "three.bin").Content, File.ReadAllBytes(Path.Combine(FolderOf(location), "album", "three (1).bin")));
        AssertSaved(location, "disc/one.bin", "disc/two.bin", "disc/empty.txt");
        if (withAnothers)
        {
            Assert.Equal(another, File.ReadAllBytes(Path.Combine(FolderOf(location), "album", "cover.jpg")));
            Assert.Equal(Swarm.Files.Single(file => file.Path == "cover.jpg").Content, File.ReadAllBytes(Path.Combine(FolderOf(location), "album", "cover (1).jpg")));
        }
        else
        {
            // Ten of its pieces were right. That a file is another's shows only as its pieces come, which stops the torrent for
            // a moment, and what's on its way then is sent again
            Assert.InRange(Swarm.Sent, 1, Swarm.Files.Sum(file => file.Content.Length) - 5 * PieceLength);
        }
    }

    [Theory]
    [InlineData(WriteMode.Fail)]
    [InlineData(WriteMode.Overwrite)]
    public async Task Another_file_of_the_same_name_is_dealt_with_as_the_transfer_says(WriteMode mode)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        Put("server", "cover.jpg", [1, 2, 3]);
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
            AssertSaved("server");
        }
    }

    [Fact]
    public async Task A_file_the_user_deletes_while_it_downloads_is_downloaded_again()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync();
        var id = await AddAsync(manager, "server", limit: 400_000);
        await EventuallyAsync(() => manager.Find(id)!.Progress.Transferred > 400_000, "it downloads");
        await manager.PauseAsync(id, Token);
        foreach (var file in Directory.GetFiles(ServerFolder, "*", SearchOption.AllDirectories))
        {
            File.Delete(file);
        }
        await manager.SetJobLimitsAsync(id, JobLimits.None, Token);
        await manager.ResumeAsync(id, Token);
        await UntilAsync(manager, id, JobState.Completed);

        AssertSaved("server");
    }

    [Fact]
    public async Task One_that_fails_only_once_it_stopped_as_a_late_read_does_is_forgotten_all_the_same()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync();
        var engine = (BitTorrentEngine)manager.Engines.Single();
        var torrent = Torrent.Load(Swarm.TorrentFile);
        using var job = new TorrentJob(engine, new JobRequest("late", new Uri(Swarm.TorrentFile), new Uri("location://server/")), "late", magnet: null, torrent, progress: null, uploaded: 0);
        var managed = await engine.AddAsync(job, Token);
        await engine.StopAsync(managed);
        Assert.True(TrySetError(managed, Reason.ReadFailure, new IOException("The server doesn't answer")));
        Assert.Equal(TorrentState.Error, managed.State);

        await engine.RemoveAsync(job, managed);

        Assert.Null(job.Manager);
        // MonoTorrent refuses one it still has
        await engine.RemoveAsync(job, await engine.AddAsync(job, Token));
    }

    [Fact]
    public async Task Shared_from_a_server_thats_gone_it_says_so_and_shares_on_once_its_back()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync(ratio: 1);
        var id = await AddAsync(manager, "server");
        await UntilAsync(manager, id, JobState.Seeding);
        // As after a restart, nothing of it is in memory
        await manager.PauseAsync(id, Token);
        await manager.ResumeAsync(id, Token);
        await UntilAsync(manager, id, JobState.Seeding);
        await Swarm.StopSeedAsync();

        _server.Gone = true;
        var fetching = AssertSharedAsync();
        await UntilUnavailableAsync(manager, id, unavailable: true);
        Assert.Equal((JobState.Seeding, null), (manager.Find(id)!.State, manager.Find(id)!.Error));
        _server.Gone = false;
        await UntilUnavailableAsync(manager, id, unavailable: false);

        await fetching;
        await UntilAsync(manager, id, JobState.Completed);
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("server")]
    public async Task A_saved_file_that_was_changed_while_naqel_ended_fails_the_torrent_until_the_user_deletes_it(string location)
    {
        // Of several, one is whole long before the last is
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, [.. Enumerable.Range(0, 12).Select(number => ($"{number}.bin", 150_000))]);
        string id;
        await using (var manager = await StartAsync())
        {
            id = await AddAsync(manager, location, limit: 200_000);
            await EventuallyAsync(() => manager.Find(id)!.Progress.Files.Any(file => file is { Done: true, Length: > 100_000 }), "a large file is whole");
            await manager.PauseAsync(id, Token);
        }
        var saved = (await Store.LoadAsync(Token)).Single().Job.Progress.Files.First(file => file is { Done: true, Length: > 100_000 });
        var path = Path.Combine(FolderOf(location), "album", saved.Path);
        // In a piece that has nothing of another file, which may not be whole
        var layout = new TorrentLayout(Torrent.Load(Swarm.TorrentFile), chosen: null, fileName: null);
        var own = layout.PiecesOf(layout.Paths.ToList().IndexOf($"album/{saved.Path}")).Select(piece => layout.SegmentsOf(piece).ToList()).First(segments => segments.Count == 1)[0];
        var content = File.ReadAllBytes(path);
        content[own.Start] ^= 1;
        File.WriteAllBytes(path, content);
        // As if Naqel had crashed before it kept which pieces it has
        await Store.SetEngineStateAsync(id, TorrentProgress.Key, null, Token);
        await using (var manager = await StartAsync())
        {
            foreach (var _ in Enumerable.Range(0, 2))
            {
                await manager.ResumeAsync(id, Token);
                await UntilAsync(manager, id, JobState.Failed);
                Assert.Equal((TransferErrorKind.Integrity, $"The file 'album/{saved.Path}' was changed after it was saved"), (manager.Find(id)!.Error!.Kind, manager.Find(id)!.Error!.Message));
            }
            Assert.Equal(content, File.ReadAllBytes(path));

            File.Delete(path);
            await manager.SetJobLimitsAsync(id, JobLimits.None, Token);
            await manager.ResumeAsync(id, Token);
            await UntilAsync(manager, id, JobState.Completed);
        }

        AssertSaved(location);
    }

    [Theory]
    [InlineData("location://server/")]
    // Whether that's a folder, the server has to say
    [InlineData("location://server/shared")]
    public async Task One_whose_server_is_gone_as_naqel_starts_is_shared_once_its_back(string destination)
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        Directory.CreateDirectory(Path.Combine(ServerFolder, "shared"));
        string id;
        await using (var manager = await StartAsync(ratio: 1))
        {
            id = (await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri(destination), cancellationToken: Token)).Id;
            await UntilAsync(manager, id, JobState.Seeding);
        }
        await Swarm.StopSeedAsync();

        _server.Gone = true;
        await using (var manager = await StartAsync(ratio: 1))
        {
            // It may only notice once somebody wants something of it
            var fetching = AssertSharedAsync();
            await UntilUnavailableAsync(manager, id, unavailable: true);
            await UntilAsync(manager, id, JobState.Seeding);
            Assert.Null(manager.Find(id)!.Error);
            _server.Gone = false;

            await fetching;
            await UntilAsync(manager, id, JobState.Completed);
        }
    }

    [Fact]
    public async Task One_that_has_shared_enough_goes_only_once_its_last_peer_has_all_of_it()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed.Append(("large.bin", 3_000_000)).ToArray());
        // It looks at once whether that's enough, when the last of it is still on its way
        await using var manager = await StartAsync(Quick with { Interval = TimeSpan.FromMilliseconds(1), LastWait = TimeSpan.FromMinutes(10) }, ratio: 1);
        var id = await AddAsync(manager, "folder");
        await UntilAsync(manager, id, JobState.Seeding);
        await Swarm.StopSeedAsync();

        await AssertSharedAsync();
        await UntilAsync(manager, id, JobState.Completed);
    }

    [Fact]
    public async Task One_that_shares_files_the_user_deleted_completes()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync(ratio: 100);
        var id = await AddAsync(manager, "folder");
        await UntilAsync(manager, id, JobState.Seeding);
        await manager.PauseAsync(id, Token);
        Directory.Delete(Path.Combine(FolderOf("folder"), "album"), recursive: true);
        await manager.ResumeAsync(id, Token);
        await Swarm.StopSeedAsync();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var fetching = Swarm.FetchFilesAsync(cancel.Token);

        await UntilAsync(manager, id, JobState.Completed);
        Assert.Null(manager.Find(id)!.Error);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetching);
    }

    [Fact]
    public async Task A_paused_ones_view_has_its_trackers_and_what_it_has()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        await using var manager = await StartAsync();
        var id = await AddAsync(manager, "server", limit: 200_000);
        await EventuallyAsync(() => manager.Find(id)!.Progress.Transferred > 0, "it downloads");
        await manager.PauseAsync(id, Token);

        var groups = (await manager.GetViewAsync(id, Token))!.Blocks.Cast<GroupBlock>().ToList();

        var tracker = Assert.Single(Assert.IsType<TableBlock>(groups[1].Blocks[0]).Rows);
        Assert.Equal((Swarm.Announce.ToString(), "Waiting"), (tracker.Cells[0].Text, tracker.Cells[1].Text));
        var facts = Assert.IsType<FactsBlock>(groups[2].Blocks[0]).Facts.ToDictionary(fact => fact.Key);
        Assert.Equal(Swarm.InfoHash, facts["infoHash"].Text);
        Assert.InRange(facts["has"].Number!.Value, 0.01, 0.99);
    }

    [Fact]
    public async Task One_with_a_limit_that_stops_holds_up_no_other_with_a_limit()
    {
        Swarm = await Swarm.StartAsync(Path.Combine(Temp, "first"), PieceLength, TorrentType.V1Only, Mixed);
        await using var other = await Swarm.StartAsync(Path.Combine(Temp, "second"));
        await using var manager = await StartAsync();
        // Slow, so that it waits for its limit as it stops
        var stopped = await AddAsync(manager, "server", limit: 20_000);
        await EventuallyAsync(() => manager.Find(stopped)!.Progress.Rate > 0, "it downloads");
        await Task.Delay(1000, Token);
        await manager.PauseAsync(stopped, Token);
        var started = TimeProvider.System.GetTimestamp();

        var id = (await manager.AddAsync(new Uri(other.TorrentFile), new Uri("location://folder/"), limits: new JobLimits { MaxBytesPerSecond = 500_000 }, cancellationToken: Token)).Id;
        await UntilAsync(manager, id, JobState.Completed);

        // A megabyte, where one held up only goes on for a moment each time its peer connects again
        Assert.InRange(TimeProvider.System.GetElapsedTime(started), TimeSpan.Zero, TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task A_torrent_added_again_is_refused_while_its_there_and_shares_nothing_with_one_that_completed_before()
    {
        Swarm = await Swarm.StartAsync(Temp, PieceLength, TorrentType.V1Only, Mixed);
        string first;
        await using (var manager = await StartAsync())
        {
            first = await AddAsync(manager, "folder");
            await UntilAsync(manager, first, JobState.Completed);
            var again = (await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://server/"), cancellationToken: Token)).Id;
            await UntilAsync(manager, again, JobState.Failed);
            Assert.Equal("This torrent has already been added", manager.Find(again)!.Error!.Message);
            await manager.RemoveAsync(again, cancellationToken: Token);
        }
        await using (var manager = await StartAsync(ratio: 100))
        {
            var second = await AddAsync(manager, "server");
            await UntilAsync(manager, second, JobState.Seeding);

            await manager.RemoveAsync(first, deleteData: true, Token);

            Assert.Empty(FilesIn("folder"));
            AssertSaved("server");
            Assert.Equal(JobState.Seeding, manager.Find(second)!.State);
            Assert.Single(Directory.GetFiles(Path.Combine(EngineDirectory, "torrents")));
        }
    }

    private async Task<JobManager> StartAsync(TorrentRunOptions? run = null, double ratio = 0, Action<JobManagerOptions>? configure = null)
    {
        var manager = Manager(new BitTorrentOptions { SeedRatio = ratio }, _locations, run: run ?? Quick, configure: configure);
        await manager.StartAsync(Token);
        return manager;
    }

    private async Task<string> AddAsync(JobManager manager, string location, bool magnet = false, long limit = 0, string? files = null) =>
        (await manager.AddAsync(magnet ? Swarm.MagnetLink : new Uri(Swarm.TorrentFile), new Uri($"location://{location}/"), limits: new JobLimits { MaxBytesPerSecond = limit },
            resolverSettings: files == null ? null : Files(files), cancellationToken: Token)).Id;

    // What was kept of a torrent's pieces, for after a restart
    private async Task<TorrentProgress> KeptAsync(string id) =>
        TorrentProgress.Deserialize(await Store.GetEngineStateAsync(id, TorrentProgress.Key, Token), Torrent.Load(Swarm.TorrentFile).PieceCount);

    // How much of the torrent that is, as the job's last report may still be on its way to the manager
    private long LengthOf(TorrentProgress progress)
    {
        var torrent = Torrent.Load(Swarm.TorrentFile);
        var layout = new TorrentLayout(torrent, chosen: null, fileName: null);
        return layout.Wanted.Sum(place => layout.LengthOf(place) * layout.PiecesOf(place).Count(progress.Has) / Math.Max(torrent.Files[place].PieceCount, 1));
    }

    // MonoTorrent does it as a block a peer asked for can't be read, whatever the torrent does by then
    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern bool TrySetError(TorrentManager manager, Reason reason, Exception error);

    // Its page says that its storage isn't there, or doesn't
    private static async Task UntilUnavailableAsync(JobManager manager, string id, bool unavailable)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while ((await manager.GetViewAsync(id, Token))?.Blocks.OfType<NoticeBlock>().Any(notice => notice.Key == "notices.storageUnavailable") != unavailable)
        {
            await Task.Delay(20, timeout.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Assert.False(timeout.IsCancellationRequested, $"Timed out waiting for its page, the job is {manager.Find(id)!.State} ({manager.Find(id)!.Error?.Message})");
        }
    }

    // As MonoTorrent has them, which puts empty ones first
    private string PlacesOf(params string[] paths) =>
        string.Join(',', Torrent.Load(Swarm.TorrentFile).Files.Select((file, place) => (Path: file.Path.ToString().Replace('\\', '/'), place)).Where(file => paths.Contains(file.Path)).Select(file => file.place));

    private List<string> FilesIn(string location) =>
        [.. Directory.GetFiles(FolderOf(location), "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(FolderOf(location), path).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    private void Put(string location, string path, byte[] content)
    {
        var full = Path.Combine(FolderOf(location), "album", path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
    }

    // What's there is what the seed has: these files, or all, and nothing unfinished but parts of others
    private void AssertSaved(string location, params string[] paths)
    {
        foreach (var (path, content) in Swarm.Files.Where(file => paths.Length == 0 || paths.Contains(file.Path)))
        {
            Assert.True(content.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(FolderOf(location), "album", path))), path);
        }
        if (paths.Length == 0)
        {
            Assert.Equal(Swarm.Files.Select(file => "album/" + file.Path).Order(StringComparer.Ordinal), FilesIn(location));
        }
    }

    // Neither the engine's folder nor the jobs' own has any of the content
    private void AssertNothingHere()
    {
        Assert.False(Directory.Exists(WorkDirectory) && Directory.EnumerateFiles(WorkDirectory, "*", SearchOption.AllDirectories).Any());
        var files = Path.Combine(EngineDirectory, "files");
        Assert.Equal(0, Directory.Exists(files) ? Directory.EnumerateFiles(files, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length) : 0);
    }

    private async Task AssertSharedAsync()
    {
        var fetched = await Swarm.FetchFilesAsync(Token);
        Assert.All(Swarm.Files.Zip(fetched), file => Assert.True(file.First.Content.AsSpan().SequenceEqual(file.Second), file.First.Path));
    }
}
