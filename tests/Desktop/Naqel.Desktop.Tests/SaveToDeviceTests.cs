using System.Net;
using System.Text.Json;
using Naqel.Application;
using Naqel.Contracts;
using Naqel.Desktop.Connections;
using Naqel.Desktop.Host;
using Naqel.Plugins;

namespace Naqel.Desktop.Tests;

/// <summary>
/// Files and folders of a server saved on this computer from the server's page in the window: what the page may ask of the
/// app, and this computer's transfers reading them from the server by their links.
/// </summary>
public sealed class SaveToDeviceTests : IAsyncLifetime
{
    private static readonly ServerConnection Nas = new("1", "NAS", new Uri("http://nas:8080/"));

    private readonly TestServers _servers = new();
    private readonly List<string> _scripts = [];
    private readonly List<string> _pickers = [];
    private int _shown;
    private int _settings;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _servers.DisposeAsync();

    private ServerPageBridge Bridge(ServerConnection server, INaqel naqel, Func<Task<string?>> pick) => new(server, title =>
    {
        _pickers.Add(title);
        return pick();
    }, new TransferSaver(naqel.Transfers), () => Task.FromResult(++_shown), () => _settings++, (_, script) =>
    {
        _scripts.Add(script);
        return Task.CompletedTask;
    });

    private Task<NaqelApp> StartAsync(params BuiltInPlugin[] builtIns)
    {
        var options = new NaqelAppOptions { DataDirectory = Path.Combine(_servers.Temp, "local"), DefaultPluginSources = [] };
        foreach (var builtIn in builtIns)
        {
            options.BuiltIns.Add(builtIn);
        }
        return NaqelApp.StartAsync(options, Token);
    }

    // What the page is answered: the result and the error
    private (JsonElement Result, string? Error) Answer(int index)
    {
        var script = _scripts[index];
        var arguments = JsonSerializer.Deserialize<JsonElement[]>("[" + script[(script.IndexOf('(', StringComparison.Ordinal) + 1)..^2] + "]")!;
        return (arguments[1], arguments[2].GetString());
    }

    [Fact]
    public async Task A_servers_files_and_folders_are_saved_where_the_user_picks_and_its_page_never_learns_where()
    {
        var server = _servers.Start("server password");
        var connector = new ServerConnector(new ConnectionStore(_servers.Desktop), new FileKeyStore(_servers.Desktop), server.Server.CreateHandler);
        var nas = await connector.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, "server password", Token);
        var films = Directory.CreateDirectory(Path.Combine(_servers.Temp, "films")).FullName;
        await using (var client = await connector.ClientAsync(nas, Token))
        {
            await client.Locations.AddAsync(new AddLocationRequest("films", NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = films } }, Token);
        }
        var content = System.Security.Cryptography.RandomNumberGenerator.GetBytes(3_000_000);
        Directory.CreateDirectory(Path.Combine(films, "new", "Movie #1 & más", "empty"));
        await File.WriteAllBytesAsync(Path.Combine(films, "new", "Movie #1 & más", "film.mkv"), content, Token);
        await File.WriteAllTextAsync(Path.Combine(films, "new", "notes 100%.txt"), "hello", Token);
        var picked = Directory.CreateDirectory(Path.Combine(_servers.Temp, "My downloads")).FullName;

        // As Naqel starts, before the app has the servers' keys
        var ready = new TaskCompletionSource<ServerConnector>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var files = new ServerFiles(ready.Task);
        await using var naqel = await StartAsync(new BuiltInPlugin("servers", registry => registry.AddResolver(new TransferResolver { Sources = files, Role = ResolverRole.Protocol })));
        await Bridge(nas, naqel, () => Task.FromResult<string?>(picked)).ReceiveAsync("""
            {"id":1,"call":"saveToDevice","location":"films","items":[{"path":"new/Movie #1 & más","isFolder":true},{"path":"new/notes 100%.txt","isFolder":false},{"path":"new/gone.txt","isFolder":false}]}
            """);

        Assert.Equal(["Choose a folder for the files from NAS"], _pickers);
        var (result, error) = Answer(0);
        Assert.Null(error);
        Assert.Equal([JsonValueKind.Null, JsonValueKind.Null, JsonValueKind.Null], result.GetProperty("errors").EnumerateArray().Select(each => each.ValueKind));
        Assert.True(result.GetProperty("showsTransfers").GetBoolean());
        Assert.DoesNotContain("My downloads", string.Concat(_scripts), StringComparison.Ordinal);

        ready.SetResult(connector);
        var until = DateTime.UtcNow.AddSeconds(60);
        IReadOnlyList<TransferInfo> transfers;
        while (!(transfers = await naqel.Transfers.ListAsync(Token)).All(transfer => transfer.State is TransferStatus.Completed or TransferStatus.Failed))
        {
            Assert.True(DateTime.UtcNow < until, "Waited in vain for " + string.Join(", ", transfers.Select(transfer => $"{transfer.Source}: {transfer.State} {transfer.Error?.Message}")));
            await Task.Delay(50, Token);
        }
        Assert.Equal([(TransferStatus.Completed, null), (TransferStatus.Completed, null), (TransferStatus.Failed, TransferErrorKind.NotFound)], transfers.OrderBy(transfer => transfer.Source.AbsoluteUri.Contains("gone", StringComparison.Ordinal)).Select(transfer => (transfer.State, transfer.Error?.Kind)));
        Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(picked, "Movie #1 & más", "film.mkv"), Token));
        Assert.True(Directory.Exists(Path.Combine(picked, "Movie #1 & más", "empty")));
        Assert.Equal("hello", await File.ReadAllTextAsync(Path.Combine(picked, "notes 100%.txt"), Token));
    }

    // A server with a location of these files, by their paths, and the app's connection to it; a folder's path ends with a slash
    private async Task<(ServerConnector Connector, ServerConnection Server)> ServerWithAsync(params (string Path, byte[] Content)[] files)
    {
        var server = _servers.Start("server password");
        var connector = new ServerConnector(new ConnectionStore(_servers.Desktop), new FileKeyStore(_servers.Desktop), server.Server.CreateHandler);
        var nas = await connector.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, "server password", Token);
        var media = Directory.CreateDirectory(Path.Combine(_servers.Temp, "media")).FullName;
        foreach (var (path, content) in files)
        {
            var full = Path.Combine(media, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            if (!path.EndsWith('/'))
            {
                await File.WriteAllBytesAsync(full, content, Token);
            }
        }
        await using var client = await connector.ClientAsync(nas, Token);
        await client.Locations.AddAsync(new AddLocationRequest("media", NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = media } }, Token);
        return (connector, nas);
    }

    private static async Task UntilSavedAsync(DirectSaver saver)
    {
        for (var until = DateTime.UtcNow.AddSeconds(30); saver.IsSaving; await Task.Delay(20, Token))
        {
            Assert.True(DateTime.UtcNow < until, "Waited in vain for the files to be saved");
        }
    }

    [Fact]
    public async Task Without_a_naqel_on_this_computer_the_app_saves_them_itself_beside_what_is_there()
    {
        var content = System.Security.Cryptography.RandomNumberGenerator.GetBytes(3_000_000);
        var (connector, nas) = await ServerWithAsync(("new/Movie #1 & más/film.mkv", content), ("new/Movie #1 & más/empty/", []), ("new/notes 100%.txt", "hello"u8.ToArray()));
        var picked = Directory.CreateDirectory(Path.Combine(_servers.Temp, "My downloads")).FullName;
        await File.WriteAllTextAsync(Path.Combine(picked, "notes 100%.txt"), "mine", Token);
        Directory.CreateDirectory(Path.Combine(picked, "Movie #1 & más"));
        var told = new System.Collections.Concurrent.ConcurrentQueue<(string, string)>();
        await using var files = new ServerFiles(Task.FromResult(connector));
        await using var saver = new DirectSaver(files, (title, message) => told.Enqueue((title, message)));
        var bridge = new ServerPageBridge(nas, _ => Task.FromResult<string?>(picked), saver, showTransfers: null, showSettings: null, (_, script) =>
        {
            _scripts.Add(script);
            return Task.CompletedTask;
        });

        await bridge.ReceiveAsync("""
            {"id":1,"call":"saveToDevice","location":"media","items":[{"path":"new/Movie #1 & más","isFolder":true},{"path":"new/gone.txt","isFolder":false},{"path":"new/notes 100%.txt","isFolder":false}]}
            """);
        var (result, error) = Answer(0);
        Assert.Null(error);
        Assert.Equal(3, result.GetProperty("errors").GetArrayLength());
        Assert.False(result.GetProperty("showsTransfers").GetBoolean());
        await UntilSavedAsync(saver);

        Assert.Equal([("Transfer completed", "Movie #1 & más"), ("Transfer failed", told.ElementAt(1).Item2), ("Transfer completed", "notes 100%.txt")], told);
        Assert.StartsWith("gone.txt: ", told.ElementAt(1).Item2, StringComparison.Ordinal);
        Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(picked, "Movie #1 & más", "film.mkv"), Token));
        Assert.True(Directory.Exists(Path.Combine(picked, "Movie #1 & más", "empty")));
        Assert.Equal("mine", await File.ReadAllTextAsync(Path.Combine(picked, "notes 100%.txt"), Token));
        Assert.Equal("hello", await File.ReadAllTextAsync(Path.Combine(picked, "notes 100% (1).txt"), Token));

        // It has no transfers to show
        await bridge.ReceiveAsync("""{"id":4,"call":"offersSettings"}""");
        Assert.False(Answer(_scripts.Count - 1).Result.GetBoolean());
        await bridge.ReceiveAsync("""{"id":2,"call":"showTransfers"}""");
        Assert.False(string.IsNullOrEmpty(Answer(_scripts.Count - 1).Error));
    }

    [Fact]
    public async Task What_the_app_was_still_saving_as_it_quits_leaves_nothing_behind()
    {
        var (connector, nas) = await ServerWithAsync(("film.mkv", new byte[5_000_000]));
        var picked = Directory.CreateDirectory(Path.Combine(_servers.Temp, "My downloads")).FullName;
        var told = 0;
        await using var files = new ServerFiles(Task.FromResult(connector));
        var saver = new DirectSaver(files, (_, _) => told++, TransferOptions.Default with { MaxBytesPerSecond = 200_000 });
        await saver.SaveAsync([new SavedItem(ServerFiles.LinkTo(nas, "media", "film.mkv", isFolder: false), "")], new Uri(DesktopBridge.FolderUri(picked)));
        for (var until = DateTime.UtcNow.AddSeconds(20); !Directory.EnumerateFiles(picked).Any(); await Task.Delay(20, Token))
        {
            Assert.True(DateTime.UtcNow < until, "Waited in vain for the file to begin");
        }
        Assert.True(saver.IsSaving);

        await saver.DisposeAsync();

        Assert.False(saver.IsSaving);
        Assert.Empty(Directory.EnumerateFiles(picked));
        Assert.Equal(0, told);
    }

    [Fact]
    public async Task A_servers_page_may_ask_for_nothing_else()
    {
        await using var naqel = await StartAsync();
        var picking = new TaskCompletionSource<string?>();
        var bridge = Bridge(Nas, naqel, () => picking.Task);
        string[] refused =
        [
            """{"id":1,"call":"pickFolder"}""",
            """{"id":1,"call":"pickFiles"}""",
            """{"id":1,"call":"desktopOptions"}""",
            """{"id":1,"call":"setDesktopOption","option":"startsWithSystem","value":true}""",
            """{"id":1,"call":"saveToDevice"}""",
            """{"id":1,"call":"saveToDevice","location":"films","items":[]}""",
            """{"id":1,"call":"saveToDevice","location":"films","items":[null]}""",
            """{"id":1,"call":"saveToDevice","location":"films","items":[{"path":"","isFolder":true}]}""",
            """{"id":1,"call":"saveToDevice","location":"films","items":[{"path":"a/../../b","isFolder":false}]}""",
            """{"id":1,"call":"saveToDevice","location":"films","items":"a"}"""
        ];
        foreach (var message in refused)
        {
            await bridge.ReceiveAsync(message);
            Assert.False(string.IsNullOrEmpty(Answer(_scripts.Count - 1).Error), message);
        }
        Assert.Empty(_pickers);

        // One dialog at a time, and nothing is saved when it's canceled
        const string save = """{"id":2,"call":"saveToDevice","location":"films","items":[{"path":"a.txt","isFolder":false}]}""";
        var first = bridge.ReceiveAsync(save);
        await bridge.ReceiveAsync(save);
        picking.SetResult(null);
        await first;
        Assert.Single(_pickers);
        Assert.All(_scripts[^2..], script => Assert.EndsWith("(2, null, null);", script, StringComparison.Ordinal));
        Assert.Empty(await naqel.Transfers.ListAsync(Token));

        // The app's settings are opened, and neither read nor changed
        await bridge.ReceiveAsync("""{"id":4,"call":"offersSettings"}""");
        Assert.True(Answer(_scripts.Count - 1).Result.GetBoolean());
        await bridge.ReceiveAsync("""{"id":5,"call":"showSettings"}""");
        Assert.Equal(1, _settings);
        await bridge.ReceiveAsync("""{"id":6,"call":"desktopOptions"}""");
        Assert.NotNull(Answer(_scripts.Count - 1).Error);
        await bridge.ReceiveAsync("""{"id":7,"call":"useOnlyServers"}""");
        Assert.NotNull(Answer(_scripts.Count - 1).Error);
        await bridge.ReceiveAsync("""{"id":3,"call":"showTransfers"}""");
        Assert.Equal(1, _shown);
    }

    [Theory]
    [InlineData("naqel://nas:8080/films/a.txt", "http://nas:8080/api/v1/locations/films/items")]
    [InlineData("naqel://NAS:8080/naqel/films/a.txt", "http://nas:8080/naqel/api/v1/locations/films/items")]
    [InlineData("naqel://nas:443/films/a.txt", "https://nas/api/v1/locations/films/items")]
    [InlineData("naqel://nas:80/films/a.txt", null)]
    public async Task A_link_is_read_from_the_server_at_its_address(string link, string? asked)
    {
        var store = new ConnectionStore(_servers.Desktop);
        store.Save(Nas);
        store.Save(new ServerConnection("2", "Behind a proxy", new Uri("http://nas:8080/naqel/")));
        store.Save(new ServerConnection("3", "Safe", new Uri("https://nas/")));
        var requests = new List<Uri>();
        await using var files = new ServerFiles(Task.FromResult(new ServerConnector(store, new FileKeyStore(_servers.Desktop), () => new Unreachable(requests))));

        var error = await Assert.ThrowsAsync<TransferException>(async () =>
        {
            await foreach (var _ in files.ResolveAsync(new Uri(link), ResolveContext.Default, Token))
            {
            }
        });

        Assert.Equal(asked, requests.SingleOrDefault()?.GetLeftPart(UriPartial.Path));
        Assert.Equal(asked == null ? (TransferErrorKind.Unauthorized, false) : (TransferErrorKind.Network, true), (error.Kind, error.IsTransient));
    }

    [Fact]
    public void A_link_is_a_servers_only_with_an_address()
    {
        var files = new ServerFiles(new TaskCompletionSource<ServerConnector>().Task);
        Assert.True(files.CanResolve(ServerFiles.LinkTo(Nas, "films", "a b/c#d", isFolder: true)));
        Assert.Equal("naqel://nas:8080/films/a%20b/c%23d/", ServerFiles.LinkTo(Nas, "films", "a b/c#d", isFolder: true).AbsoluteUri);
        Assert.False(files.CanResolve(new Uri("naqel:sites")));
        Assert.False(files.CanResolve(new Uri("http://nas:8080/films/a.txt")));
    }

    private sealed class Unreachable(List<Uri> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Add(request.RequestUri!);
            throw new HttpRequestException("Nothing answers", null, HttpStatusCode.ServiceUnavailable);
        }
    }
}
