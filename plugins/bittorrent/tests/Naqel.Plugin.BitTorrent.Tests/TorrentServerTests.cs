using MonoTorrent;
using Naqel.Core.Tests.Fakes;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;
using StorageKind = Naqel.Core.Tests.Fakes.StorageKind;

namespace Naqel.Plugin.BitTorrent.Tests;

/// <summary>
/// Whole torrents on each storage that's read and written anywhere, as it is: a folder, and SFTP and SMB on servers in
/// memory, or on real ones, as <c>build/test-storage-servers.sh</c> has them.
/// </summary>
public sealed class TorrentServerTests : TorrentTests
{
    // More on a real server, where it's the size that shows what's wrong
    private static readonly int Scale = StorageUnderTest.OnServers ? 20 : 1;

    // Real servers are killed and come back meanwhile, which is waited for less long than a test waits
    private static readonly TorrentRunOptions Quick = new() { FirstWait = TimeSpan.FromSeconds(1), RetryDelay = TimeSpan.FromSeconds(1) };

    [Theory]
    [InlineData(StorageKind.Folder)]
    [InlineData(StorageKind.Sftp)]
    [InlineData(StorageKind.Smb)]
    public async Task A_torrent_interrupted_and_started_again_is_whole_in_every_storage_and_shared_from_it(StorageKind kind)
    {
        Swarm = await Swarm.StartAsync(Temp, 256 * 1024, TorrentType.V1Only, ("films/one.mkv", Scale * 2_500_000), ("films/one.srt", 60_000), ("films/two.mkv", Scale * 1_300_001), ("info.nfo", 700), ("empty", 0));
        using var storage = new StorageUnderTest(kind);
        var locations = new StorageLocations();
        locations.Add("nas", storage.Storage);
        var options = new BitTorrentOptions { SeedRatio = 1 };
        var total = Swarm.Files.Sum(file => (long)file.Content.Length);
        string id;
        await using (var manager = Manager(options, locations, run: Quick))
        {
            await manager.StartAsync(Token);
            id = (await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://nas/"), limits: new TransferLimits { MaxBytesPerSecond = Scale * 600_000 }, cancellationToken: Token)).Id;
            await EventuallyAsync(() => manager.Find(id)!.Progress.Transferred > total / 4, () => $"it downloads {Now(manager, id)}");
            storage.BreakConnections();
            await EventuallyAsync(() => manager.Find(id)!.Progress.Transferred > total / 2, () => $"it goes on {Now(manager, id)}");
        }

        var unfinished = storage.Files();
        Assert.Contains(unfinished.Keys, StorageFileNames.IsPartial);
        Assert.All(unfinished.Where(file => !StorageFileNames.IsPartial(file.Key)), file => Assert.Equal(ContentOf(file.Key), file.Value));
        await using (var manager = Manager(options, locations, run: Quick))
        {
            await manager.StartAsync(Token);
            await manager.SetTransferLimitsAsync(id, TransferLimits.None, Token);
            await UntilAsync(manager, id, TransferStatus.Seeding);

            AssertSaved(storage);
            // Not downloaded anew, but for what was on its way
            Assert.InRange(Swarm.Sent, total, total * 7 / 5);
            await Swarm.StopSeedAsync();
            var fetched = await Swarm.FetchFilesAsync(Token);
            Assert.All(Swarm.Files.Zip(fetched), file => Assert.True(file.First.Content.AsSpan().SequenceEqual(file.Second), file.First.Path));
            await UntilAsync(manager, id, TransferStatus.Completed);
        }
        AssertSaved(storage);
    }

    [Theory]
    [InlineData(false)]
    // Whole in the work folder first
    [InlineData(true)]
    public async Task One_in_order_interrupted_and_started_again_is_whole_on_a_WebDAV_server_and_shared_from_it(bool whole)
    {
        Swarm = await Swarm.StartAsync(Temp, 256 * 1024, TorrentType.V1Only, ("films/one.mkv", Scale * 2_500_000), ("films/one.srt", 60_000), ("films/two.mkv", Scale * 1_300_001), ("info.nfo", 700), ("empty", 0));
        using var storage = new StorageUnderTest(StorageKind.WebDav);
        var locations = new StorageLocations();
        locations.Add("nas", storage.Storage);
        // The first film is larger than that
        var options = new BitTorrentOptions { SeedRatio = 1, BufferSize = Scale * 1_048_576 };
        var total = Swarm.Files.Sum(file => (long)file.Content.Length);
        string id;
        await using (var manager = Manager(options, locations, run: Quick, configure: managed => managed.PrefersWorkFolder = whole))
        {
            await manager.StartAsync(Token);
            id = (await manager.AddAsync(new Uri(Swarm.TorrentFile), new Uri("location://nas/"), limits: new TransferLimits { MaxBytesPerSecond = Scale * 600_000 }, cancellationToken: Token)).Id;
            await EventuallyAsync(() => manager.Find(id)!.Progress.Transferred > total / 4, () => $"it downloads {Now(manager, id)}");
        }

        Assert.All(storage.Files().Where(file => !StorageFileNames.IsPartial(file.Key)), file => Assert.Equal(ContentOf(file.Key), file.Value));
        Assert.InRange(new DirectoryInfo(WorkDirectory).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length), 1, whole ? total + 256 * 1024 : options.BufferSize);
        await using (var manager = Manager(options, locations, run: Quick, configure: managed => managed.PrefersWorkFolder = whole))
        {
            await manager.StartAsync(Token);
            await manager.SetTransferLimitsAsync(id, TransferLimits.None, Token);
            await UntilAsync(manager, id, TransferStatus.Seeding);

            AssertSaved(storage);
            if (whole)
            {
                // However often an upload broke off
                Assert.InRange(Swarm.Sent, total, total * 7 / 5);
            }
            await Swarm.StopSeedAsync();
            var fetched = await Swarm.FetchFilesAsync(Token);
            Assert.All(Swarm.Files.Zip(fetched), file => Assert.True(file.First.Content.AsSpan().SequenceEqual(file.Second), file.First.Path));
            await UntilAsync(manager, id, TransferStatus.Completed);
        }
        AssertSaved(storage);
    }

    // What to know of one that doesn't go on
    private static string Now(TransferManager manager, string id) => $"({manager.Find(id)!.State} with {manager.Find(id)!.Progress.Transferred} bytes, {manager.Find(id)!.Error?.Message})";

    private byte[] ContentOf(string path) => Swarm.Files.Single(file => path == $"{Swarm.FolderName}/{file.Path}").Content;

    private void AssertSaved(StorageUnderTest storage)
    {
        var saved = storage.Files();
        Assert.Equal(Swarm.Files.Select(file => $"{Swarm.FolderName}/{file.Path}").Order(StringComparer.Ordinal), saved.Keys.Order(StringComparer.Ordinal));
        Assert.All(saved, file => Assert.True(ContentOf(file.Key).AsSpan().SequenceEqual(file.Value), file.Key));
    }
}
