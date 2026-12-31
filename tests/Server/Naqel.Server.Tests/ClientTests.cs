using Naqel.Application;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Storage;

namespace Naqel.Server.Tests;

/// <summary>
/// What only <see cref="NaqelClient"/> has to get right, beyond the contract tests: failing as Naqel does when the
/// server isn't Naqel or can't be reached, and its events following the server and the reader.
/// </summary>
public sealed class ClientTests : IAsyncLifetime
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelClientTests", Guid.NewGuid().ToString("N"));
    private ServerFactory? _server;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_server != null)
        {
            await _server.DisposeAsync();
        }
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // SQLite may still be letting go of the database
        }
    }

    private NaqelClient Connect(string path = "")
    {
        _server ??= new ServerFactory(Path.Combine(_temp, "data"));
        var test = _server.Server;
        return new NaqelClient(new Uri(test.BaseAddress, path), new NaqelClientOptions { CreateHandler = test.CreateHandler });
    }

    [Fact]
    public async Task An_answer_that_isnt_naqels_fails_as_failed_and_says_what_came_back()
    {
        // As behind a proxy that serves something else at that path
        await using var client = Connect("elsewhere/");

        var error = await Assert.ThrowsAsync<NaqelException>(() => client.Transfers.GetAsync("any", Token));

        Assert.Equal(NaqelErrorCode.Failed, error.Code);
        Assert.Contains("404", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_that_cant_be_reached_fails_its_operations_and_events_as_failed()
    {
        // Nothing listens on port 1
        await using var client = new NaqelClient(new Uri("http://127.0.0.1:1/"));

        Assert.Equal(NaqelErrorCode.Failed, (await Assert.ThrowsAsync<NaqelException>(() => client.GetInfoAsync(Token))).Code);
        var events = client.SubscribeAsync(Token);
        var error = await Assert.ThrowsAsync<NaqelException>(async () =>
        {
            await foreach (var _ in events)
            {
            }
        });
        Assert.Equal(NaqelErrorCode.Failed, error.Code);
        // A subscription that failed doesn't hold up the operations
        Assert.Equal(NaqelErrorCode.Failed, (await Assert.ThrowsAsync<NaqelException>(() => client.Settings.GetAsync(Token))).Code);
    }

    [Fact]
    public async Task A_servers_location_is_a_storage_whose_files_are_read_from_anywhere_as_long_as_they_are_the_same()
    {
        await using var client = Connect();
        var folder = Directory.CreateDirectory(Path.Combine(_temp, "media", "a & b", "deeper")).Parent!.FullName;
        await client.Locations.AddAsync(new AddLocationRequest("media", NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = Path.Combine(_temp, "media") } }, Token);
        await File.WriteAllTextAsync(Path.Combine(folder, "50%.txt"), "0123456789", Token);
        var storage = client.GetStorage("media");
        async Task<List<string>> ListAsync(string path, bool recursive)
        {
            var items = new List<string>();
            await foreach (var item in storage.ListAsync(path, recursive, Token))
            {
                items.Add(item.Path);
            }
            return items;
        }

        Assert.Equal(["a & b"], await ListAsync("", recursive: false));
        Assert.Equal(["a & b", "a & b/50%.txt", "a & b/deeper"], (await ListAsync("", recursive: true)).Order(StringComparer.Ordinal));
        Assert.True((await storage.GetAsync("", Token))!.IsFolder);
        Assert.True((await storage.GetAsync("a & b", Token))!.IsFolder);
        Assert.Null(await storage.GetAsync("a & b/gone.txt", Token));
        Assert.Null(await storage.GetAsync("gone/gone.txt", Token));
        var file = (await storage.GetAsync("a & b/50%.txt", Token))!;
        Assert.Equal((10, false), (file.Size, file.IsFolder));

        var source = storage.OpenRead(file);
        var info = await source.GetInfoAsync(Token);
        Assert.Equal((10, true, "50%.txt"), (info.Length, info.SupportsRanges, info.Name));
        using (var middle = await source.OpenReadAsync(new ReadRequest(new ByteRange(4, 3), info.Version), Token))
        {
            Assert.Equal("456", await new StreamReader(middle.Content).ReadToEndAsync(Token));
        }
        await File.WriteAllTextAsync(Path.Combine(folder, "50%.txt"), "something else", Token);
        var changed = await Assert.ThrowsAnyAsync<TransferException>(() => source.OpenReadAsync(new ReadRequest(new ByteRange(4, 3), info.Version), Token));
        Assert.Equal(TransferErrorKind.SourceChanged, changed.Kind);

        Assert.Equal(TransferErrorKind.NotFound, (await Assert.ThrowsAnyAsync<TransferException>(() => ListAsync("gone", recursive: false))).Kind);
        Assert.Equal(TransferErrorKind.Unsupported, Assert.ThrowsAny<TransferException>(() => storage.OpenWrite("b.txt", WriteMode.KeepBoth, null)).Kind);
    }

    [Fact]
    public async Task A_reader_that_stops_ends_its_subscription_on_the_server()
    {
        await using var client = Connect();
        await using (var events = client.SubscribeAsync(Token).GetAsyncEnumerator(Token))
        {
            var moving = events.MoveNextAsync();
            await client.Settings.SetAsync(new NaqelSettings(), Token);
            Assert.True(await moving.AsTask().WaitAsync(TimeSpan.FromSeconds(10), Token));
            Assert.IsType<SettingsChanged>(events.Current);
            Assert.True(_server!.App.Events.HasSubscribers);
        }

        await Eventually.Async(() => Task.FromResult(!_server.App.Events.HasSubscribers), "the server's subscription ended");
    }

    [Fact]
    public async Task When_the_server_stops_the_events_end()
    {
        await using var client = Connect();
        var events = client.SubscribeAsync(Token);
        await client.Settings.GetAsync(Token);
        var reading = Task.Run(async () =>
        {
            await foreach (var _ in events)
            {
            }
        }, Token);

        await _server!.DisposeAsync();
        _server = null;

        // Ending is enough: as the server stopped, or as the connection went with it
        var ended = await Record.ExceptionAsync(() => reading.WaitAsync(TimeSpan.FromSeconds(10), Token));
        Assert.True(ended is null or NaqelException { Code: NaqelErrorCode.Failed }, $"The events ended with {ended}");
    }
}
