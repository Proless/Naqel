extern alias sftp;

using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Storage;
using Renci.SshNet.Common;
using sftp::Naqel.Sftp;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// What only a folder on an SSH server as a storage does, beside what all storages do (<see cref="StorageTests"/>), over a
/// server in memory: where its folder is, writing on after the connection broke, renaming without OpenSSH's own, signing in,
/// the host key, and the one connection shared and closed when idle.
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
    public async Task A_file_gets_its_sources_time()
    {
        using var storage = Storage();
        var modified = new DateTimeOffset(2024, 3, 1, 12, 0, 0, TimeSpan.Zero);

        await Transfer.From(new StampedSource(new MemorySource([1, 2]), modified)).To(storage.OpenWrite("a.txt", WriteMode.Overwrite, null)).RunAsync(cancellationToken: Token);
        // One that says none has the time it was written
        await WriteAsync(storage, "b.txt", [1]);

        Assert.True(storage.Capabilities.KeepsModified);
        Assert.Equal(modified, (await storage.GetAsync("a.txt", Token))!.Modified);
        Assert.InRange((await storage.GetAsync("b.txt", Token))!.Modified!.Value, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
    }

    [Fact]
    public async Task A_server_that_refuses_a_time_still_has_the_file()
    {
        var server = new FakeSftpServer { SetsTimes = false };
        using var storage = new SftpStorage(new SftpOptions("nas.local", "me") { Folder = "files", Password = "secret" }, server.ConnectAsync);
        var source = new StampedSource(new MemorySource([1, 2]), DateTimeOffset.UnixEpoch.AddYears(30));

        await Transfer.From(source).To(storage.OpenWrite("a.txt", WriteMode.Overwrite, null)).RunAsync(cancellationToken: Token);

        Assert.Equal([1, 2], server.FileAt("files/a.txt"));
    }

    [Theory]
    [InlineData("", "files")]
    [InlineData("files", "")]
    [InlineData("files/", "")]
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
    public async Task Replacing_a_file_works_without_openssh_s_rename_too()
    {
        var server = new FakeSftpServer { PosixRename = false };
        server.AddFile("files/a.txt", [1]);
        using var storage = new SftpStorage(new SftpOptions("nas.local", "me") { Folder = "files", Password = "secret" }, server.ConnectAsync);

        await WriteAsync(storage, "a.txt", [2]);

        Assert.Equal([2], server.FileAt("files/a.txt"));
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

    [Theory]
    [InlineData("files", "/srv/precious")]
    [InlineData("/", "/srv/precious")]
    [InlineData("", "/srv/precious")]
    public async Task Deleting_a_folder_deletes_the_links_in_it_and_never_what_they_lead_to(string folder, string elsewhere)
    {
        using var storage = Storage(folder);
        var root = folder == "/" ? "" : folder == "" ? FakeSftpServer.Home : FakeSftpServer.Home + "/" + folder;
        _server.AddFile(elsewhere + "/photo.jpg", [1, 2, 3]);
        _server.AddFile(root + "/old/a.txt", [4]);
        _server.AddLink(root + "/old/sub/folder", elsewhere);
        _server.AddLink(root + "/old/file", elsewhere + "/photo.jpg");
        _server.AddLink(root + "/old/nowhere", "/gone");
        _server.AddLink(root + "/old/loop", root + "/old");

        await storage.DeleteAsync((await storage.GetAsync("old", Token))!, Token);

        Assert.False(_server.Exists(root + "/old"));
        Assert.Equal([1, 2, 3], _server.FileAt(elsewhere + "/photo.jpg"));
    }

    [Fact]
    public async Task Deleting_a_link_to_a_folder_leaves_the_folder()
    {
        using var storage = Storage();
        _server.AddFile("/srv/precious/photo.jpg", [1, 2, 3]);
        _server.AddLink("files/link", "/srv/precious");
        var link = await storage.GetAsync("link", Token);
        Assert.True(link!.IsFolder);

        await storage.DeleteAsync(link, Token);

        Assert.False(_server.Exists("files/link"));
        Assert.Equal([1, 2, 3], _server.FileAt("/srv/precious/photo.jpg"));
    }

    // SSH.NET has several ways to say that the server is gone, not all of a type of their own
    public static TheoryData<Exception> Lost =>
    [
        new SshConnectionException("Client not connected."),
        new SshException("Connection was closed by the server."),
        new SshException("Channel was closed."),
        new InvalidOperationException("The session is not open."),
        new InvalidOperationException("The channel is closed."),
        new ObjectDisposedException("SftpClient")
    ];

    [Theory]
    [MemberData(nameof(Lost), DisableDiscoveryEnumeration = true)]
    public void A_connection_that_was_lost_is_worth_another_try_however_its_told(Exception error)
    {
        var told = Assert.IsType<TransferException>(SshNetConnection.Map(error, "film.mkv", gone: false));

        Assert.True(told.IsTransient);
        Assert.Equal(TransferErrorKind.Network, told.Kind);
    }

    [Fact]
    public void Whatever_goes_wrong_once_the_connection_is_gone_is_worth_another_try()
    {
        var told = Assert.IsType<TransferException>(SshNetConnection.Map(new ArgumentNullException("waitObject"), "film.mkv", gone: true));

        Assert.True(told.IsTransient);
        Assert.Equal(TransferErrorKind.Network, told.Kind);
        Assert.Equal(TransferErrorKind.NotFound, Assert.IsType<TransferException>(SshNetConnection.Map(new SftpPathNotFoundException(), "film.mkv", gone: true)).Kind);
    }

    [Fact]
    public void What_the_server_refuses_isnt_tried_again()
    {
        var told = Assert.IsType<TransferException>(SshNetConnection.Map(new SshException("Subsystem 'sftp' could not be executed."), "nas.local:22", gone: false));

        Assert.False(told.IsTransient);
        Assert.Equal(TransferErrorKind.Protocol, told.Kind);
    }
}
