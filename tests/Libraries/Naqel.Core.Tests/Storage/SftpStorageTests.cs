extern alias sftp;

using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using sftp::Naqel.Sftp;
using Naqel.Storage;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// A folder on an SSH server as a storage, over a server in memory: listing, reading and writing through the generic
/// resolvers, in parts and after the connection broke, the write modes, deleting and moving, signing in, the host key,
/// and the one connection shared and closed when idle.
/// </summary>
public sealed class SftpStorageTests
{
    private readonly FakeSftpServer _server = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SftpStorage Storage(string folder = "files", string? password = "secret", string? fingerprint = null, string? key = null, TimeSpan? idle = null) =>
        new(new SftpOptions("nas.local", "me")
        {
            Folder = folder,
            Password = password,
            PrivateKey = key,
            HostKeyFingerprint = fingerprint,
            IdleTimeout = idle ?? TimeSpan.FromMinutes(2)
        }, _server.ConnectAsync);

    private static async Task<List<StorageItem>> ListAsync(IStorage storage, string folder, bool recursive)
    {
        var items = new List<StorageItem>();
        await foreach (var item in storage.ListAsync(folder, recursive, Token))
        {
            items.Add(item);
        }
        return items;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    private static async Task<byte[]> ReadAsync(IStorage storage, StorageItem file)
    {
        var target = new MemoryTarget();
        await Transfer.From(storage.OpenRead(file)).To(target).RunAsync(cancellationToken: Token);
        return target.Session.Data;
    }

    private static Task<TransferResult> WriteAsync(IStorage storage, string path, byte[] content, WriteMode mode = WriteMode.Overwrite, TransferOptions? options = null) =>
        Transfer.From(new MemorySource(content)).To(storage.OpenWrite(path, mode, null)).WithOptions(options ?? new TransferOptions()).RunAsync(cancellationToken: Token);

    [Fact]
    public async Task A_folder_lists_its_folders_and_files_depth_first_in_name_order_without_partial_files()
    {
        _server.AddFile("files/b.txt", [1]);
        _server.AddFile("files/a/one.txt", [2, 2]);
        _server.AddFile("files/a/deep/two.txt", [3]);
        _server.AddFile("files/c.mkv.naqel-part", [4]);
        using var storage = Storage();

        var all = await ListAsync(storage, "", recursive: true);
        var top = await ListAsync(storage, "", recursive: false);

        Assert.Equal(["a", "a/deep", "a/deep/two.txt", "a/one.txt", "b.txt"], all.Select(item => item.Path));
        Assert.Equal(["a", "b.txt"], top.Select(item => item.Path));
        var one = all.Single(item => item.Path == "a/one.txt");
        Assert.Equal(("one.txt", false, 2L), (one.Name, one.IsFolder, one.Size));
        Assert.NotNull(one.Version);
        Assert.True(all.Single(item => item.Path == "a").IsFolder);
        await Assert.ThrowsAsync<TransferException>(() => ListAsync(storage, "nowhere", recursive: false));
        Assert.Null(await storage.GetAsync("nowhere.txt", Token));
        Assert.True((await storage.GetAsync("", Token))!.IsFolder);
    }

    [Theory]
    [InlineData("", "files")]
    [InlineData("files", "")]
    [InlineData("files/", "")]
    [InlineData("/home/me/files", "")]
    [InlineData("/", "/home/me/files")]
    public async Task The_folder_is_absolute_or_from_the_users_home(string folder, string where)
    {
        _server.AddFile("files/a.txt", [7]);
        using var storage = Storage(folder);

        var found = await storage.GetAsync(RelativePath.Combine(where.TrimStart('/'), "a.txt"), Token);

        Assert.NotNull(found);
        Assert.Equal([7], await ReadAsync(storage, found));
    }

    [Fact]
    public async Task A_file_is_read_whole_and_in_parallel_parts()
    {
        var content = Enumerable.Range(0, 300_000).Select(i => (byte)i).ToArray();
        _server.AddFile("files/big.bin", content);
        using var storage = Storage();
        var file = (await storage.GetAsync("big.bin", Token))!;

        Assert.Equal(content, await ReadAsync(storage, file));
        var target = new MemoryTarget();
        await Transfer.From(storage.OpenRead(file)).To(target).WithOptions(new TransferOptions { MaxConnections = 4, MinSplitPartSize = 50_000 }).RunAsync(cancellationToken: Token);
        Assert.Equal(content, target.Session.Data);
    }

    [Fact]
    public async Task A_file_is_written_in_parallel_parts_into_a_partial_file_then_takes_its_name_with_its_folders_made()
    {
        var content = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7)).ToArray();
        using var storage = Storage();

        await WriteAsync(storage, "new/deep/big.bin", content, options: new TransferOptions { MaxConnections = 4, MinSplitPartSize = 50_000 });

        Assert.Equal(content, _server.FileAt("files/new/deep/big.bin"));
        Assert.Equal(["new", "new/deep", "new/deep/big.bin"], _server.PathsUnder("files"));
    }

    [Fact]
    public async Task A_write_continues_after_the_connection_broke_on_a_new_one_keeping_what_was_written()
    {
        var content = Enumerable.Range(0, 200_000).Select(i => (byte)(i % 251)).ToArray();
        using var storage = Storage();
        _server.BreakWritesAfter = 70_000;

        await WriteAsync(storage, "a.bin", content, options: new TransferOptions { MaxConnections = 1, Retry = new RetryPolicy { MaxRetries = 3, InitialDelay = TimeSpan.Zero, Jitter = false } });

        Assert.Equal(content, _server.FileAt("files/a.bin"));
        Assert.Equal(2, _server.Connects);
    }

    [Fact]
    public async Task The_write_modes_replace_keep_both_or_fail_on_a_file_thats_there()
    {
        _server.AddFile("files/a.txt", [1]);
        using var storage = Storage();

        var first = await WriteAsync(storage, "a.txt", [2], WriteMode.KeepBoth);
        var second = await WriteAsync(storage, "a.txt", [3], WriteMode.KeepBoth);
        var failed = await Assert.ThrowsAsync<TransferFailedException>(() => WriteAsync(storage, "a.txt", [4], WriteMode.Fail));
        var replaced = await WriteAsync(storage, "a.txt", [5]);

        Assert.Equal(TransferErrorKind.AlreadyExists, failed.Error.Kind);
        Assert.Equal(["a (1).txt", "a (2).txt", "a.txt"], [first.TargetMetadata[StorageMetadata.Path], second.TargetMetadata[StorageMetadata.Path], replaced.TargetMetadata[StorageMetadata.Path]]);
        Assert.Equal([5], _server.FileAt("files/a.txt"));
        Assert.Equal([2], _server.FileAt("files/a (1).txt"));
        Assert.Equal([3], _server.FileAt("files/a (2).txt"));
    }

    [Fact]
    public async Task A_file_made_while_a_write_ran_fails_it_or_is_kept_beside_it_as_asked()
    {
        using var storage = Storage();
        await using var kept = await storage.OpenWrite("a.txt", WriteMode.KeepBoth, null).OpenAsync(new TargetOpenRequest(new SourceInfo { Length = 1 }), Token);
        await using var failing = await storage.OpenWrite("b.txt", WriteMode.Fail, null).OpenAsync(new TargetOpenRequest(new SourceInfo { Length = 1 }), Token);
        await kept.WritePartAsync(new ByteRange(0, 1), new MemoryStream([1]), Token);
        await failing.WritePartAsync(new ByteRange(0, 1), new MemoryStream([2]), Token);
        _server.AddFile("files/a.txt", [3]);
        _server.AddFile("files/b.txt", [4]);

        await kept.CompleteAsync(Token);
        var failed = await Assert.ThrowsAsync<TransferException>(() => failing.CompleteAsync(Token));

        Assert.Equal("a (1).txt", kept.Metadata[StorageMetadata.Path]);
        Assert.Equal([1], _server.FileAt("files/a (1).txt"));
        Assert.Equal([3], _server.FileAt("files/a.txt"));
        Assert.Equal(TransferErrorKind.AlreadyExists, failed.Kind);
        Assert.Equal([4], _server.FileAt("files/b.txt"));
    }

    [Fact]
    public async Task Two_files_of_one_name_written_at_the_same_time_are_both_kept_whole()
    {
        using var storage = Storage();
        var target = storage.OpenWrite("a.txt", WriteMode.KeepBoth, null);
        await using var first = await target.OpenAsync(new TargetOpenRequest(new SourceInfo { Length = 2 }), Token);
        await first.WritePartAsync(new ByteRange(0, 1), new MemoryStream([1]), Token);
        await using var second = await target.OpenAsync(new TargetOpenRequest(new SourceInfo { Length = 1 }), Token);
        await second.WritePartAsync(new ByteRange(0, 1), new MemoryStream([3]), Token);

        await first.WritePartAsync(new ByteRange(1, 1), new MemoryStream([2]), Token);
        await first.CompleteAsync(Token);
        await second.CompleteAsync(Token);

        Assert.Equal(["a (1).txt", "a.txt"], _server.PathsUnder("files"));
        Assert.Equal([1, 2], _server.FileAt("files/a.txt"));
        Assert.Equal([3], _server.FileAt("files/a (1).txt"));
    }

    [Fact]
    public async Task Replacing_a_file_works_without_openssh_s_rename_too()
    {
        var server = new FakeSftpServer { PosixRename = false };
        server.AddFile("files/a.txt", [1]);
        using var storage = new SftpStorage(new SftpOptions("nas.local", "me") { Folder = "files", Password = "secret" }, server.ConnectAsync);

        await WriteAsync(storage, "a.txt", [2]);

        Assert.Equal([2], server.FileAt("files/a.txt"));
    }

    [Fact]
    public async Task Folders_are_deleted_with_what_is_in_them_and_items_move_but_never_over_another()
    {
        _server.AddFile("files/a/one.txt", [1]);
        _server.AddFile("files/a/deep/two.txt", [2]);
        _server.AddFile("files/b.txt", [3]);
        _server.AddFile("files/c.txt", [4]);
        using var storage = Storage();

        var moved = await storage.MoveAsync((await storage.GetAsync("b.txt", Token))!, "z/b2.txt", Token);
        var over = await Assert.ThrowsAsync<TransferException>(() => storage.MoveAsync(moved, "c.txt", Token));
        await storage.DeleteAsync((await storage.GetAsync("a", Token))!, Token);
        await storage.DeleteAsync(new StorageItem("gone.txt", "gone.txt", false), Token);

        Assert.Equal(("z/b2.txt", "b2.txt"), (moved.Path, moved.Name));
        Assert.Equal(TransferErrorKind.AlreadyExists, over.Kind);
        Assert.Equal(["c.txt", "z", "z/b2.txt"], _server.PathsUnder("files"));
        var root = (await storage.GetAsync("", Token))!;
        await Assert.ThrowsAsync<TransferException>(() => storage.DeleteAsync(root, Token));
    }

    [Fact]
    public async Task An_empty_folder_is_made_with_those_on_the_way_but_not_twice()
    {
        using var storage = Storage();

        var made = await storage.CreateFolderAsync("a/new folder", Token);
        var again = await Assert.ThrowsAsync<TransferException>(() => storage.CreateFolderAsync("a/new folder", Token));

        Assert.Equal(("a/new folder", true), (made.Path, made.IsFolder));
        Assert.Equal(TransferErrorKind.AlreadyExists, again.Kind);
        Assert.Equal(["a", "a/new folder"], _server.PathsUnder("files"));
    }

    [Fact]
    public async Task An_empty_folder_is_deleted_and_one_with_anything_in_it_is_kept()
    {
        _server.AddFile("files/shows/one/a.txt", [1]);
        // Not in the storage's listing, but there
        _server.AddFile("files/shows/two/b.bin" + StorageFileNames.PartialExtension, [2]);
        using var storage = Storage();
        await storage.CreateFolderAsync("new", Token);

        Assert.False(await storage.DeleteEmptyFolderAsync("shows/one", Token));
        Assert.False(await storage.DeleteEmptyFolderAsync("shows/one/a.txt", Token));
        Assert.False(await storage.DeleteEmptyFolderAsync("shows/two", Token));
        Assert.False(await storage.DeleteEmptyFolderAsync("", Token));
        Assert.True(await storage.DeleteEmptyFolderAsync("not/there", Token));
        Assert.True(await storage.DeleteEmptyFolderAsync("new", Token));
        Assert.Equal(["shows", "shows/one", "shows/one/a.txt", "shows/two", "shows/two/b.bin" + StorageFileNames.PartialExtension], _server.PathsUnder("files"));
    }

    [Fact]
    public async Task Signing_in_takes_a_password_or_a_key_and_a_wrong_one_is_refused_as_unauthorized()
    {
        var keyed = new FakeSftpServer { Key = "-----BEGIN OPENSSH PRIVATE KEY-----\nabc\n-----END OPENSSH PRIVATE KEY-----" };
        using var withKey = new SftpStorage(new SftpOptions("nas.local", "me") { PrivateKey = keyed.Key }, keyed.ConnectAsync);
        await withKey.ConnectAsync(Token);

        using var wrong = Storage(password: "wrong");
        var refused = await Assert.ThrowsAsync<TransferException>(() => wrong.ConnectAsync(Token));
        Assert.Equal(TransferErrorKind.Unauthorized, refused.Kind);
        Assert.Throws<ArgumentException>(() => Storage(password: null));
        Assert.Throws<ArgumentException>(() => new SftpStorage(new SftpOptions("nas.local", "me") { Password = "secret", Port = 0 }));
        Assert.Throws<ArgumentException>(() => new SftpOptions(" ", "me"));
    }

    [Fact]
    public async Task The_servers_host_key_is_checked_against_the_fingerprint_given_and_told_when_none_is()
    {
        using var trusting = Storage();
        Assert.Null(trusting.HostKeyFingerprint);
        await trusting.ConnectAsync(Token);
        Assert.Equal(FakeSftpServer.HostKey, trusting.HostKeyFingerprint);

        // As ssh-keygen shows it, or without its prefix and padding
        using var expecting = Storage(fingerprint: FakeSftpServer.HostKey.Substring("SHA256:".Length) + "=");
        await expecting.ConnectAsync(Token);

        _server.Fingerprint = "SHA256:someoneelsesKeyU9e8BujQXVUpKZIDTMczCvj3tD2s";
        using var checking = Storage(fingerprint: FakeSftpServer.HostKey);
        var refused = await Assert.ThrowsAsync<TransferException>(() => checking.ConnectAsync(Token));
        Assert.Equal(TransferErrorKind.AccessDenied, refused.Kind);
        Assert.Equal(_server.Fingerprint, checking.HostKeyFingerprint);
    }

    [Fact]
    public async Task One_connection_serves_every_request_opens_again_once_broken_and_closes_when_idle()
    {
        _server.AddFile("files/a.txt", [1]);
        using var storage = Storage(idle: TimeSpan.FromMilliseconds(200));

        await storage.GetAsync("a.txt", Token);
        await ListAsync(storage, "", recursive: true);
        Assert.Equal((1, 1), (_server.Connects, _server.Open));

        // A connection that broke is opened again for the next request
        _server.Disconnect();
        Assert.NotNull(await storage.GetAsync("a.txt", Token));
        Assert.Equal(2, _server.Connects);

        await WaitUntilAsync(() => _server.Open == 0);
        Assert.NotNull(await storage.GetAsync("a.txt", Token));
        Assert.Equal((3, 1), (_server.Connects, _server.Open));
        storage.Dispose();
        Assert.Equal(0, _server.Open);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => storage.GetAsync("a.txt", Token));
    }

    [Fact]
    public async Task The_room_is_the_servers_disks_at_the_folder_or_the_nearest_one_above_it_and_none_where_it_cant_say()
    {
        _server.AddFolder("/srv/media");

        var details = await Storage("/srv/media/films/new").GetDetailsAsync(Token);
        Assert.Equal((5_000, 8_000), (details.Available, details.Total));
        Assert.Equal(("/srv/media/films/new", "SFTP"), (details.Path, details.BackendType));
        Assert.EndsWith(":22", details.Backend, StringComparison.Ordinal);
        Assert.Equal("~", (await Storage("").GetDetailsAsync(Token)).Path);
        Assert.Equal("~/later", (await Storage("later").GetDetailsAsync(Token)).Path);
        Assert.Equal(["/srv/media", FakeSftpServer.Home, FakeSftpServer.Home], _server.SpaceAsked);

        _server.Space = null;
        details = await Storage("/srv/media").GetDetailsAsync(Token);
        Assert.Equal(("/srv/media", null), (details.Path, details.Available));
    }
}
