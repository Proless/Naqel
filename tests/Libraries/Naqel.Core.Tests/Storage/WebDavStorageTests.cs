using Naqel.Core.Tests.Fakes;
using Naqel.Http;
using Naqel.Storage;
using Naqel.WebDav;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// What only a folder on a WebDAV server as a storage does, beside what all storages do (<see cref="StorageTests"/>): what
/// PROPFIND says, the requests it writes, copies and deletes with, signing in, and the redirects, locks and answers servers
/// give.
/// </summary>
public sealed class WebDavStorageTests : IDisposable
{
    private const string Credentials = "me:secret";

    private readonly FakeWebDavServer _server = new() { Credentials = Credentials };
    private readonly HttpClient _client;

    public WebDavStorageTests() => _client = _server.CreateClient();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
    }

    private WebDavStorage Storage(string credentials = Credentials)
    {
        var (user, password) = (credentials.Split(':')[0], credentials.Split(':')[1]);
        return new WebDavStorage(FakeWebDavServer.Root, new HttpTransport(_client) { ConfigureRequest = HttpTransport.BasicAuthentication(user, password) });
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

    private static async Task<byte[]> ReadAsync(IStorage storage, StorageItem file)
    {
        var target = new MemoryTarget();
        await Transfer.From(storage.OpenRead(file)).To(target).RunAsync(cancellationToken: Token);
        return target.Session.Data;
    }

    [Fact]
    public async Task A_file_is_described_by_its_properties_and_reads_in_full()
    {
        _server.AddFile("docs/report.pdf", [.. Enumerable.Range(0, 1_234).Select(i => (byte)i)]);
        var storage = Storage();

        var item = await storage.GetAsync("docs/report.pdf", Token);

        Assert.NotNull(item);
        Assert.False(item.IsFolder);
        Assert.Equal("report.pdf", item.Name);
        Assert.Equal(1_234, item.Size);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.Zero), item.Modified);
        Assert.StartsWith("\"e", item.Version, StringComparison.Ordinal);
        Assert.True((await storage.GetAsync("docs", Token))!.IsFolder);
        Assert.True((await storage.GetAsync("", Token))!.IsFolder);
        Assert.Null(await storage.GetAsync("docs/missing.pdf", Token));
        Assert.Equal(_server.ContentOf("docs/report.pdf"), await ReadAsync(storage, item));
    }

    [Fact]
    public async Task Names_with_spaces_and_letters_beyond_ascii_are_escaped_and_read_back_from_whole_urls_too()
    {
        _server.AbsoluteHrefs = true;
        _server.AddFile("Meine Dateien/Über uns #1.txt", [7]);
        var storage = Storage();

        var all = await ListAsync(storage, "", recursive: true);

        Assert.Equal(["Meine Dateien", "Meine Dateien/Über uns #1.txt"], all.Select(item => item.Path));
        Assert.Equal([7], await ReadAsync(storage, all[1]));
        Assert.Contains("PROPFIND /remote.php/dav/files/me/Meine%20Dateien/", _server.Requests);
    }

    [Fact]
    public async Task A_folder_copies_into_the_storage_through_the_generic_resolvers_making_its_folders()
    {
        var root = new Uri("location://cloud/");
        var to = Storage();

        foreach (var (path, content) in new[] { ("a.txt", new byte[] { 1, 2, 3 }), ("sub/b.txt", new byte[] { 4 }) })
        {
            var target = await Resolve.TargetAsync(new Uri(root, "backup/"), path, null, [new StorageTargetResolver(root, to)], cancellationToken: Token);
            await Transfer.From(new MemorySource(content)).To(target).RunAsync(cancellationToken: Token);
        }

        Assert.Equal([1, 2, 3], _server.ContentOf("backup/a.txt"));
        Assert.Equal([4], _server.ContentOf("backup/sub/b.txt"));
        Assert.Contains("MKCOL /remote.php/dav/files/me/backup/sub/", _server.Requests);
    }

    [Fact]
    public async Task A_file_is_uploaded_under_a_name_of_its_own_and_moved_to_its_name_once_its_whole()
    {
        _server.AddFile("a.txt", [1]);
        var storage = Storage();

        await Transfer.From(new MemorySource([2, 3])).To(storage.OpenWrite("a.txt", WriteMode.Overwrite, null)).RunAsync(cancellationToken: Token);

        var uploads = _server.Requests.Where(request => request.StartsWith("PUT", StringComparison.Ordinal) || request.StartsWith("MOVE", StringComparison.Ordinal)).ToList();
        var partial = uploads[0].Substring("PUT /remote.php/dav/files/me/".Length);
        Assert.True(StorageFileNames.IsPartialOf(partial, "a.txt"));
        Assert.Equal("MOVE /remote.php/dav/files/me/" + partial, uploads[1]);
        Assert.Equal(["a.txt"], _server.Paths());
        Assert.Equal([2, 3], _server.ContentOf("a.txt"));
    }

    [Fact]
    public async Task A_file_never_replaces_a_folder_with_what_is_in_it()
    {
        _server.AddFile("first/b.txt", [1]);
        var storage = Storage();
        var late = await storage.OpenWrite("second", WriteMode.Overwrite, null).OpenAsync(new TargetOpenRequest(new SourceInfo { Length = 1 }), Token);
        await late.WritePartAsync(ByteRange.All, new MemoryStream([2]), Token);
        _server.AddFile("second/b.txt", [3]);

        var there = await Assert.ThrowsAnyAsync<TransferException>(() => Transfer.From(new MemorySource([4])).To(storage.OpenWrite("first", WriteMode.Overwrite, null)).RunAsync(cancellationToken: Token));
        var meanwhile = await Assert.ThrowsAsync<TransferException>(() => late.CompleteAsync(Token));
        await late.AbortAsync(Token);

        Assert.Equal((TransferErrorKind.AlreadyExists, TransferErrorKind.AlreadyExists), (there.Kind, meanwhile.Kind));
        Assert.Equal(["first", "first/b.txt", "second", "second/b.txt"], _server.Paths());
    }

    [Fact]
    public async Task A_file_is_copied_on_the_server_not_through_naqel()
    {
        _server.AddFile("a.txt", [1, 2, 3]);
        var storage = Storage();

        await storage.CopyAsync((await storage.GetAsync("a.txt", Token))!, "copies/a.txt", Token);

        Assert.Contains("COPY /remote.php/dav/files/me/a.txt", _server.Requests);
        Assert.DoesNotContain(_server.Requests, request => request.StartsWith("GET", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_folder_is_only_deleted_as_empty_when_the_server_answers_with_nothing_in_it()
    {
        _server.AddFile("shows/one/a.txt", [1]);
        var storage = Storage();
        await storage.CreateFolderAsync("new", Token);
        await storage.CreateFolderAsync("odd", Token);

        Assert.False(await storage.DeleteEmptyFolderAsync("shows", Token));
        Assert.True(await storage.DeleteEmptyFolderAsync("new", Token));
        // Something's in it, even if Naqel can't say what
        _server.StrayHref = "/elsewhere/file.txt";
        Assert.False(await storage.DeleteEmptyFolderAsync("odd", Token));

        // WebDAV deletes a folder with all that's in it, so it's never asked to unless there's nothing
        Assert.Equal(["DELETE /remote.php/dav/files/me/new/"], _server.Requests.Where(request => request.StartsWith("DELETE", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task What_another_request_has_locked_is_asked_for_again_until_it_takes_too_long()
    {
        _server.AddFile("a.txt", [1]);
        var storage = Storage();

        _server.Locked = 3;
        var moved = await storage.MoveAsync((await storage.GetAsync("a.txt", Token))!, "new/b.txt", Token);
        _server.Locked = int.MaxValue;
        var refused = await Assert.ThrowsAnyAsync<TransferException>(() => storage.DeleteAsync(moved, Token));

        Assert.Equal("new/b.txt", moved.Path);
        Assert.Equal(["new", "new/b.txt"], _server.Paths());
        Assert.Equal((TransferErrorKind.AccessDenied, true), (refused.Kind, refused.IsTransient));
    }

    [Fact]
    public async Task A_folder_the_server_redirects_to_with_its_slash_is_asked_again_that_way_with_the_credentials()
    {
        _server.RedirectsFolders = true;
        _server.AddFile("photos/a.jpg", [1]);
        var storage = Storage();

        var folder = await storage.GetAsync("photos", Token);

        Assert.True(folder!.IsFolder);
        Assert.Equal("photos", folder.Path);
        Assert.Equal(["PROPFIND /remote.php/dav/files/me/photos", "PROPFIND /remote.php/dav/files/me/photos/"], _server.Requests);
    }

    [Fact]
    public async Task Wrong_credentials_and_a_server_that_isnt_webdav_are_errors_that_say_so()
    {
        var wrong = await Assert.ThrowsAsync<HttpTransferException>(() => Storage("me:wrong").GetAsync("", Token));
        using var plain = new FakeHttpServer();
        using var client = plain.CreateClient();
        var notDav = new WebDavStorage(new Uri("http://test.local/"), new HttpTransport(client));
        var protocol = await Assert.ThrowsAsync<HttpTransferException>(() => notDav.GetAsync("file.bin", Token));

        Assert.Equal(TransferErrorKind.Unauthorized, wrong.Kind);
        Assert.Equal("The server refused the user name or password", wrong.Message);
        Assert.Equal(TransferErrorKind.Protocol, protocol.Kind);
        Assert.Contains("WebDAV", protocol.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Its_root_is_an_http_folder_and_paths_stay_inside_it()
    {
        var storage = new WebDavStorage(new Uri("https://cloud.example.com/dav/files/me"));

        Assert.Equal(new Uri("https://cloud.example.com/dav/files/me/"), storage.Root);
        Assert.Equal(new Uri("https://cloud.example.com/dav/files/me/a%20b/c%3Ad.txt"), storage.UriOf("a b/c:d.txt"));
        Assert.Throws<ArgumentException>(() => new WebDavStorage(new Uri("ftp://example.com/")));
        Assert.Throws<ArgumentException>(() => storage.UriOf("../outside.txt"));
        Assert.Throws<ArgumentException>(() => storage.OpenWrite("sub/../../outside.txt", WriteMode.Overwrite, null));
    }

    [Theory]
    [InlineData(5_000L, 3_000L, 5_000L, 8_000L)]
    [InlineData(-3L, 3_000L, null, null)]
    public async Task The_folders_quota_is_its_room_and_none_when_the_server_says_none(long available, long used, long? room, long? total)
    {
        _server.Quota = (available, used);

        var space = await Storage().GetDetailsAsync(Token);

        Assert.Equal(room, space.Available);
        Assert.Equal(total, space.Total);
    }

    [Fact]
    public async Task A_server_that_doesnt_say_its_quota_has_no_room_to_tell()
    {
        var details = await Storage().GetDetailsAsync(Token);
        Assert.Equal((null, null), (details.Available, details.Total));
        // Where it is, it says all the same
        Assert.Equal((Storage().Root.GetComponents(UriComponents.SchemeAndServer, UriFormat.Unescaped), "WebDAV"), (details.Backend, details.BackendType));
        Assert.Equal("/" + Storage().Root.GetComponents(UriComponents.Path, UriFormat.Unescaped).TrimEnd('/'), details.Path);
        await Assert.ThrowsAsync<HttpTransferException>(() => Storage("me:wrong").GetDetailsAsync(Token));
    }
}
