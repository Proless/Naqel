extern alias smb;

using System.Net;
using System.Net.Sockets;
using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Storage;
using smb::Naqel.Smb;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// A folder in a share on an SMB server as a storage, over a server in memory: listing, reading and writing through the
/// engine, in parts, each on a connection of its own, and after a connection broke, the write modes, names, deleting and
/// moving, signing in, and the connections kept for the next request and closed when idle; and the real connection
/// where there's no server to talk to. The real one meets Samba in the browser tests.
/// </summary>
public sealed class SmbStorageTests
{
    private readonly FakeSmbServer _server = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SmbStorage Storage(string folder = "files", string password = "secret", TimeSpan? idle = null) =>
        new(new SmbOptions("nas.local", "media", "me", password) { Folder = folder, IdleTimeout = idle ?? TimeSpan.FromMinutes(2) }, _server.ConnectAsync);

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

    private static Task<TransferResult> WriteAsync(IStorage storage, string path, byte[] content, WriteMode mode = WriteMode.Overwrite, TransferOptions? options = null) =>
        Transfer.From(new MemorySource(content)).To(storage.OpenWrite(path, mode, null)).WithOptions(options ?? new TransferOptions()).RunAsync(cancellationToken: Token);

    private static byte[] Content(int length) => [.. Enumerable.Range(0, length).Select(i => (byte)(i % 251))];

    [Fact]
    public async Task A_folder_lists_its_folders_and_files_depth_first_in_name_order_without_partial_files()
    {
        _server.AddFile("files/b.txt", [1]);
        _server.AddFile("files/a/one.txt", [2, 2]);
        _server.AddFile("files/a/deep/two.txt", [3]);
        _server.AddFile("files/c.mkv.naqel-part", [4]);
        // What a server must not make Naqel follow
        _server.AddFile("files/..\\..\\evil.txt", [5]);
        using var storage = Storage();

        var all = await ListAsync(storage, "", recursive: true);

        Assert.Equal(["a", "a/deep", "a/deep/two.txt", "a/one.txt", "b.txt"], all.Select(item => item.Path));
        Assert.Equal(["a", "b.txt"], (await ListAsync(storage, "", recursive: false)).Select(item => item.Path));
        var one = all.Single(item => item.Path == "a/one.txt");
        Assert.Equal(("one.txt", false, 2L), (one.Name, one.IsFolder, one.Size));
        Assert.NotNull(one.Version);
        var missing = await Assert.ThrowsAsync<TransferException>(() => ListAsync(storage, "nowhere", recursive: false));
        Assert.Equal(TransferErrorKind.NotFound, missing.Kind);
        Assert.Null(await storage.GetAsync("nowhere.txt", Token));
        Assert.True((await storage.GetAsync("", Token))!.IsFolder);
    }

    [Fact]
    public async Task An_item_is_found_whatever_case_its_asked_in_and_has_the_case_on_the_server()
    {
        _server.AddFile("files/Films/Old One.mkv", [1]);
        using var storage = Storage();

        Assert.True(storage.Capabilities.IgnoresCase);
        Assert.Equal("Films/Old One.mkv", (await storage.GetAsync("films/OLD one.MKV", Token))!.Path);
        Assert.Equal(["Films/Old One.mkv"], (await ListAsync(storage, "FILMS", recursive: true)).Select(item => item.Path));
    }

    [Theory]
    [InlineData("", "films/new/a.txt")]
    [InlineData("films", "new/a.txt")]
    [InlineData("/films/new/", "a.txt")]
    [InlineData("\\films\\new", "a.txt")]
    public async Task The_folder_is_one_in_the_share_with_its_slashes_either_way(string folder, string path)
    {
        _server.AddFile("films/new/a.txt", [7]);
        using var storage = Storage(folder);

        Assert.NotNull(await storage.GetAsync(path, Token));
    }

    [Fact]
    public async Task A_file_is_read_whole_and_in_parallel_parts_each_on_its_own_connection()
    {
        var content = Content(3_000_000);
        _server.AddFile("files/big.bin", content);
        using var storage = Storage();
        var file = (await storage.GetAsync("big.bin", Token))!;

        var target = new MemoryTarget();
        await Transfer.From(storage.OpenRead(file)).To(target).RunAsync(cancellationToken: Token);
        Assert.Equal(content, target.Session.Data);

        target = new MemoryTarget();
        await Transfer.From(storage.OpenRead(file)).To(target).WithOptions(new TransferOptions { MaxConnections = 4, MinSplitPartSize = 50_000 }).RunAsync(cancellationToken: Token);
        Assert.Equal(content, target.Session.Data);
        Assert.True(_server.Connects > 1);
        await WaitUntilAsync(() => _server.OpenFiles == 0);
    }

    [Fact]
    public async Task A_file_is_written_in_parallel_parts_into_a_partial_file_then_takes_its_name_with_its_folders_made()
    {
        var content = Content(3_000_000);
        using var storage = Storage();

        var result = await WriteAsync(storage, "new/deep/big.bin", content, options: new TransferOptions { MaxConnections = 4, MinSplitPartSize = 50_000 });

        Assert.Equal(content, _server.FileAt("files/new/deep/big.bin"));
        Assert.Equal(["files", "files/new", "files/new/deep", "files/new/deep/big.bin"], _server.Paths());
        Assert.Equal("smb://nas.local/media/files/new/deep/big.bin", result.Location);
        Assert.Equal(0, _server.OpenFiles);
    }

    [Fact]
    public async Task A_write_continues_after_its_connection_broke_on_another()
    {
        var content = Content(400_000);
        using var storage = Storage();
        _server.BreakWritesAfter = 170_000;

        await WriteAsync(storage, "a.bin", content, options: new TransferOptions { MaxConnections = 1, Retry = new RetryPolicy { MaxRetries = 3, InitialDelay = TimeSpan.Zero, Jitter = false } });

        Assert.Equal(content, _server.FileAt("files/a.bin"));
        Assert.Equal(2, _server.Connects);
    }

    [Fact]
    public async Task A_partial_file_is_continued_but_only_the_targets_own_and_cut_to_the_contents_length()
    {
        using var storage = Storage();
        _server.AddFile("files/a.bin.0123abcd.naqel-part", [1, 2, 9, 9, 9, 9]);
        var target = storage.OpenWrite("a.bin", WriteMode.Overwrite, null);
        var source = new SourceInfo { Length = 4 };

        await using var session = await target.OpenAsync(new TargetOpenRequest(source, "a.bin.0123abcd.naqel-part"), Token);
        await session.WritePartAsync(new ByteRange(2, 2), new MemoryStream([3, 4]), Token);
        await session.CompleteAsync(Token);

        Assert.Equal([1, 2, 3, 4], _server.FileAt("files/a.bin"));
        foreach (var token in new[] { "b.bin.0123abcd.naqel-part", "../a.bin.0123abcd.naqel-part", "a.bin.naqel-part", "a.bin" })
        {
            var refused = await Assert.ThrowsAsync<TransferException>(() => target.OpenAsync(new TargetOpenRequest(source, token), Token));
            Assert.Equal(TransferErrorKind.NotFound, refused.Kind);
        }
    }

    [Fact]
    public async Task The_write_modes_replace_keep_both_or_fail_on_a_file_thats_there()
    {
        _server.AddFile("files/A.txt", [1]);
        using var storage = Storage();

        var kept = await WriteAsync(storage, "a.txt", [2], WriteMode.KeepBoth);
        var failed = await Assert.ThrowsAsync<TransferFailedException>(() => WriteAsync(storage, "a.txt", [4], WriteMode.Fail));
        await WriteAsync(storage, "a.txt", [5]);

        Assert.Equal(TransferErrorKind.AlreadyExists, failed.Error.Kind);
        Assert.Equal("a (1).txt", kept.TargetMetadata[StorageMetadata.Path]);
        Assert.Equal([5], _server.FileAt("files/a.txt"));
        Assert.Equal([2], _server.FileAt("files/a (1).txt"));
    }

    [Fact]
    public async Task A_file_made_while_a_write_ran_fails_it_or_is_kept_beside_it_as_asked()
    {
        using var storage = Storage();
        var request = new TargetOpenRequest(new SourceInfo { Length = 1 });
        await using var kept = await storage.OpenWrite("a.txt", WriteMode.KeepBoth, null).OpenAsync(request, Token);
        await using var failing = await storage.OpenWrite("b.txt", WriteMode.Fail, null).OpenAsync(request, Token);
        await kept.WritePartAsync(new ByteRange(0, 1), new MemoryStream([1]), Token);
        await failing.WritePartAsync(new ByteRange(0, 1), new MemoryStream([2]), Token);
        _server.AddFile("files/a.txt", [3]);
        _server.AddFile("files/b.txt", [4]);

        await kept.CompleteAsync(Token);
        var failed = await Assert.ThrowsAsync<TransferException>(() => failing.CompleteAsync(Token));
        await failing.AbortAsync(Token);

        Assert.Equal("a (1).txt", kept.Metadata[StorageMetadata.Path]);
        Assert.Equal(TransferErrorKind.AlreadyExists, failed.Kind);
        Assert.Equal([1], _server.FileAt("files/a (1).txt"));
        Assert.Equal([3], _server.FileAt("files/a.txt"));
        Assert.Equal(["files", "files/a (1).txt", "files/a.txt", "files/b.txt"], _server.Paths());
    }

    [Fact]
    public async Task Names_a_server_refuses_are_made_ones_it_takes_and_found_by_either()
    {
        using var storage = Storage();

        var written = await WriteAsync(storage, "What? 1:2/..\\up.txt", [1]);
        await storage.CreateFolderAsync("Empty.", Token);

        Assert.Equal("What_ 1_2/up.txt", written.TargetMetadata[StorageMetadata.Path]);
        Assert.Equal([1], _server.FileAt("files/What_ 1_2/up.txt"));
        Assert.Equal("What_ 1_2", (await storage.GetAsync("What? 1:2", Token))!.Path);
        // As a job knows the folder it had made
        Assert.True(await storage.DeleteEmptyFolderAsync("Empty.", Token));
        Assert.Null(await storage.GetAsync("Empty", Token));
        // A dot in front stays, as the trash has one
        Assert.Equal(".naqel-trash", (await storage.CreateFolderAsync(".naqel-trash", Token)).Path);
    }

    [Fact]
    public async Task Folders_are_deleted_with_what_is_in_them_but_never_what_a_link_leads_to()
    {
        _server.AddFile("files/a/deep/two.txt", [2]);
        _server.AddFile("elsewhere/keep.txt", [3]);
        _server.AddLink("files/a/link", "elsewhere");
        using var storage = Storage();

        await storage.DeleteAsync((await storage.GetAsync("a", Token))!, Token);
        await storage.DeleteAsync(new StorageItem("gone.txt", "gone.txt", false), Token);

        Assert.Equal(["elsewhere", "elsewhere/keep.txt", "files"], _server.Paths());
        var root = (await storage.GetAsync("", Token))!;
        await Assert.ThrowsAsync<TransferException>(() => storage.DeleteAsync(root, Token));
    }

    [Fact]
    public async Task Items_move_with_folders_made_on_the_way_but_never_over_another()
    {
        _server.AddFile("files/b.txt", [3]);
        _server.AddFile("files/c.txt", [4]);
        using var storage = Storage();

        var moved = await storage.MoveAsync((await storage.GetAsync("b.txt", Token))!, "z/b2.txt", Token);
        var over = await Assert.ThrowsAsync<TransferException>(() => storage.MoveAsync(moved, "c.txt", Token));

        Assert.Equal(("z/b2.txt", "b2.txt"), (moved.Path, moved.Name));
        Assert.Equal(TransferErrorKind.AlreadyExists, over.Kind);
        Assert.Equal([4], _server.FileAt("files/c.txt"));
    }

    [Fact]
    public async Task An_empty_folder_is_made_once_and_deleted_only_while_nothing_is_in_it()
    {
        _server.AddFile("files/shows/b.bin" + StorageFileNames.PartialExtension, [2]);
        using var storage = Storage();

        Assert.Equal(("a/new", true), (await storage.CreateFolderAsync("a/new", Token)) is var made ? (made.Path, made.IsFolder) : default);
        var again = await Assert.ThrowsAsync<TransferException>(() => storage.CreateFolderAsync("a/new", Token));

        Assert.Equal(TransferErrorKind.AlreadyExists, again.Kind);
        // Not in the storage's listing, but there
        Assert.False(await storage.DeleteEmptyFolderAsync("shows", Token));
        Assert.False(await storage.DeleteEmptyFolderAsync("", Token));
        Assert.True(await storage.DeleteEmptyFolderAsync("not/there", Token));
        Assert.True(await storage.DeleteEmptyFolderAsync("a/new", Token));
        Assert.Null(await storage.GetAsync("a/new", Token));
    }

    [Fact]
    public async Task It_says_which_share_it_is_and_the_room_there_also_for_a_folder_still_to_be_made()
    {
        _server.AddFile("films/a.mkv", [1]);
        using var storage = Storage("films/new/ones");

        var details = await storage.GetDetailsAsync(Token);

        Assert.Equal(new StorageDetails { Path = "/films/new/ones", Backend = "//nas.local/media", BackendType = "SMB", Available = 5_000, Total = 8_000 }, details);
        Assert.Equal(["films"], _server.SpaceAsked);
    }

    [Fact]
    public async Task Requests_take_turns_on_a_connection_thats_free_which_closes_when_idle_and_isnt_used_once_broken()
    {
        _server.AddFile("files/a.txt", [1]);
        using var storage = Storage(idle: TimeSpan.FromMilliseconds(300));

        await storage.GetAsync("a.txt", Token);
        await ListAsync(storage, "", recursive: true);
        Assert.Equal((1, 1), (_server.Connects, _server.Open));

        _server.Disconnect();
        Assert.NotNull(await storage.GetAsync("a.txt", Token));
        Assert.Equal(2, _server.Connects);

        await WaitUntilAsync(() => _server.Open == 0);
        Assert.NotNull(await storage.GetAsync("a.txt", Token));
        Assert.Equal(3, _server.Connects);
        storage.Dispose();
        Assert.Equal(0, _server.Open);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => storage.GetAsync("a.txt", Token));
    }

    [Fact]
    public async Task A_wrong_password_is_unauthorized_and_what_cant_be_a_share_is_refused_before_connecting()
    {
        using var wrong = Storage(password: "wrong");
        Assert.Equal(TransferErrorKind.Unauthorized, (await Assert.ThrowsAsync<TransferException>(() => wrong.ConnectAsync(Token))).Kind);

        var pasted = new SmbOptions("\\\\nas.local", "/media/", "me", "secret");
        Assert.Equal(("nas.local", "media"), (pasted.Host, pasted.Share));
        Assert.Throws<ArgumentException>(() => new SmbOptions("\\\\nas.local\\media", "media", "me", "secret"));
        Assert.Throws<ArgumentException>(() => new SmbOptions("nas.local", "media/films", "me", "secret"));
        Assert.Throws<ArgumentException>(() => new SmbOptions("nas.local", " ", "me", "secret"));
        Assert.Throws<ArgumentException>(() => new SmbOptions("nas.local", "media", "", "secret"));
        Assert.Throws<ArgumentException>(() => new SmbOptions("nas.local", "media", "me", ""));
        Assert.Throws<ArgumentException>(() => Storage("films/../.."));
        Assert.Throws<ArgumentException>(() => new SmbStorage(new SmbOptions("nas.local", "media", "me", "secret") { Port = 0 }));
    }

    [Fact]
    public async Task The_real_connection_says_that_nothing_listens_and_gives_up_on_a_server_that_never_answers()
    {
        using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)listener.LocalEndPoint!).Port;
        SmbStorage Real(TimeSpan timeout) => new(new SmbOptions("127.0.0.1", "media", "me", "secret") { Port = port, Timeout = timeout });

        // Bound, but not listening
        using var closed = Real(TimeSpan.FromSeconds(20));
        Assert.Equal(TransferErrorKind.Network, (await Assert.ThrowsAsync<TransferException>(() => closed.ConnectAsync(Token))).Kind);

        // Takes connections, and says nothing: until the time is over, or it's cancelled
        listener.Listen(10);
        using var silent = Real(TimeSpan.FromMilliseconds(500));
        var unanswered = await Assert.ThrowsAsync<TransferException>(() => silent.ConnectAsync(Token));
        // So a transfer tries again
        Assert.Equal((TransferErrorKind.Timeout, true), (unanswered.Kind, unanswered.IsTransient));
        using var patient = Real(TimeSpan.FromMinutes(5));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => patient.ConnectAsync(cancel.Token));
        Assert.True(clock.Elapsed < TimeSpan.FromMinutes(1));
    }
}
