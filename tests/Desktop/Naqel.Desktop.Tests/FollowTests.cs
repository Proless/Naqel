using System.Runtime.CompilerServices;
using Naqel.Application;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Desktop.Connections;
using Naqel.Desktop.Host;
using Naqel.Plugins;

namespace Naqel.Desktop.Tests;

/// <summary>
/// The Naqels the app follows itself: this computer's always and the server shown, whose notifications
/// carry its name, the tray acting on the one shown, links handed to a server's own page, and a lost connection to a
/// server tried again.
/// </summary>
public sealed class FollowTests : IAsyncLifetime
{
    private readonly TestServers _servers = new();
    private readonly List<(string Title, string Message)> _told = [];
    private readonly Lock _lock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _servers.DisposeAsync();

    private void Tell(string title, string message)
    {
        lock (_lock)
        {
            _told.Add((title, message));
        }
    }

    private List<(string Title, string Message)> Told()
    {
        lock (_lock)
        {
            return [.. _told];
        }
    }

    private static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        for (var until = DateTime.UtcNow.AddSeconds(20); !await condition(); await Task.Delay(50, Token))
        {
            Assert.True(DateTime.UtcNow < until, $"Waited in vain for {what}");
        }
    }

    // A server with a folder to copy from, holding a file, and one to copy to
    private async Task<(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<global::Program> Server, ServerConnection Connection, ConnectionSwitcher Switcher)> ServerWithFilesAsync()
    {
        var server = _servers.Start(password: null);
        var store = new ConnectionStore(_servers.Desktop);
        var switcher = new ConnectionSwitcher(new ServerConnector(store, new FileKeyStore(_servers.Desktop), server.Server.CreateHandler), store,
            (new Uri("http://127.0.0.1:5555/"), () => new Uri("http://127.0.0.1:5555/")), new NoView());
        var connection = await switcher.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, null, Token);
        await using var client = await switcher.ClientAsync(connection, Token);
        foreach (var name in new[] { "in", "out" })
        {
            var folder = Directory.CreateDirectory(Path.Combine(_servers.Temp, "files-" + name)).FullName;
            await client.Locations.AddAsync(new AddLocationRequest(name, NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = folder } }, Token);
        }
        await File.WriteAllBytesAsync(Path.Combine(_servers.Temp, "files-in", "movie.mkv"), new byte[2 * 1024 * 1024], Token);
        return (server, connection, switcher);
    }

    [Fact]
    public async Task A_server_shown_tells_of_its_downloads_by_its_name_and_the_tray_acts_on_it()
    {
        var (_, connection, switcher) = await ServerWithFilesAsync();
        var local = await NaqelApp.StartAsync(new NaqelAppOptions { DataDirectory = Path.Combine(_servers.Temp, "local"), DefaultPluginSources = [] }, Token);
        await using var followed = new FollowedNaqels(new DesktopEvents(local, Tell, owned: local), each => switcher.ClientAsync(each), Tell);
        followed.Local!.Start();
        Assert.Same(local, followed.Shown!.Naqel);

        await followed.FollowAsync(connection);
        Assert.Equal("NAS", followed.ShownName);
        Assert.IsType<NaqelClient>(followed.Shown!.Naqel);

        // A download on the server that finishes is told, by the server's name. Added through the client that follows the
        // server, whose requests wait until it's subscribed, so nothing is missed
        var client = followed.Shown!.Naqel;
        await client.Transfers.AddAsync(new AddTransferRequest(new Uri("location://in/movie.mkv")) { Destination = new Uri("location://out/") }, Token);
        await UntilAsync(() => Task.FromResult(Told().Any(told => told == ("NAS: Transfer completed", "movie.mkv"))), "the server's download to be told");

        // The tray pauses and resumes the server's, not this computer's
        var slow = await client.Transfers.AddAsync(new AddTransferRequest(new Uri("location://in/movie.mkv"))
        {
            Destination = new Uri("location://out/"),
            Limits = new TransferLimits { MaxBytesPerSecond = 20_000 }
        }, Token);
        await followed.Shown!.PauseAllAsync();
        await UntilAsync(async () => (await client.Transfers.GetAsync(slow.Id, Token)).State == TransferStatus.Paused, "the server's download to pause");
        await followed.Shown!.ResumeAllAsync();
        await UntilAsync(async () => (await client.Transfers.GetAsync(slow.Id, Token)).State != TransferStatus.Paused, "the server's download to resume");

        // Back on this computer, the server isn't followed any more
        await followed.FollowAsync(null);
        Assert.Null(followed.ShownName);
        Assert.Same(local, followed.Shown!.Naqel);
    }

    [Fact]
    public async Task With_only_servers_the_one_shown_is_followed_and_says_the_language()
    {
        var (_, connection, switcher) = await ServerWithFilesAsync();
        await using var client = await switcher.ClientAsync(connection, Token);
        await client.Settings.SetAsync((await client.Settings.GetAsync(Token)) with { Language = "de" }, Token);
        var languages = new List<string?>();
        await using var followed = new FollowedNaqels(local: null, each => switcher.ClientAsync(each), Tell)
        {
            OnServerSettings = settings =>
            {
                lock (languages)
                {
                    languages.Add(settings.Language);
                }
            }
        };
        Assert.Null(followed.Shown);
        Assert.Null(followed.Local);

        bool Said(string language)
        {
            lock (languages)
            {
                return languages.LastOrDefault() == language;
            }
        }

        await followed.FollowAsync(connection);
        await UntilAsync(() => Task.FromResult(Said("de")), "the server's language");
        await followed.Shown!.Naqel.Settings.SetAsync((await client.Settings.GetAsync(Token)) with { Language = "ar" }, Token);
        await UntilAsync(() => Task.FromResult(Said("ar")), "the language chosen on the server");

        await followed.FollowAsync(null);
        Assert.Null(followed.Shown);
    }

    [Fact]
    public async Task A_server_whose_key_couldnt_be_read_is_followed_the_next_time()
    {
        var server = new ServerConnection("1", "NAS", new Uri("http://nas:8080/"));
        var locked = true;
        await using var followed = new FollowedNaqels(new DesktopEvents(new FlakyNaqel(), Tell),
            _ => locked ? throw new ConnectionException(ConnectionProblem.KeysUnavailable, "The keyring is locked") : Task.FromResult(new NaqelClient(new Uri("http://127.0.0.1:1/"))), Tell);
        await Assert.ThrowsAsync<ConnectionException>(() => followed.FollowAsync(server));
        Assert.Same(followed.Local, followed.Shown);

        locked = false;
        await followed.FollowAsync(server);

        Assert.NotSame(followed.Local, followed.Shown);
    }

    [Fact]
    public async Task A_lost_connection_to_a_server_is_tried_again()
    {
        var naqel = new FlakyNaqel();
        await using var events = new DesktopEvents(naqel, Tell, "NAS") { FirstRetry = TimeSpan.FromMilliseconds(20) };
        events.Start();
        await UntilAsync(() => Task.FromResult(Told().Count == 1), "the event after trying again");
        Assert.Equal(("NAS: Response required", "Which quality?"), Told()[0]);
        Assert.True(naqel.Subscriptions >= 2);
    }

    [Fact]
    public async Task Links_handed_over_open_in_the_server_shown_or_go_to_this_computers_page()
    {
        var server = _servers.Start(password: null);
        var view = new RecordingView();
        var store = new ConnectionStore(_servers.Desktop);
        var switcher = new ConnectionSwitcher(new ServerConnector(store, new FileKeyStore(_servers.Desktop), server.Server.CreateHandler), store,
            (new Uri("http://127.0.0.1:5555/"), () => new Uri("http://127.0.0.1:5555/")), view);
        Assert.False(switcher.HandOver(["https://example.test/a.iso"]));
        Assert.Empty(view.Pages);

        var nas = await switcher.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, null, Token);
        Assert.True(switcher.HandOver(["https://example.test/a.iso", "magnet:?xt=urn:btih:abc&dn=b"]));
        var (link, site, local) = view.Pages[^1];
        Assert.Equal((nas.Address, false), (site, local));
        Assert.Equal(new Uri(nas.Address, "transfers"), new Uri(link.GetLeftPart(UriPartial.Path)));
        Assert.Equal("https://example.test/a.iso\nmagnet:?xt=urn:btih:abc&dn=b", Uri.UnescapeDataString(link.Query["?add=".Length..]));
    }

    [Fact]
    public async Task What_is_dropped_is_read_by_this_computer_itself_and_sent_to_a_server_shown()
    {
        var (_, nas, switcher) = await ServerWithFilesAsync();
        var trip = Directory.CreateDirectory(Path.Combine(_servers.Temp, "My trip", "day 1")).Parent!.FullName;
        var content = System.Security.Cryptography.RandomNumberGenerator.GetBytes(3_000_000);
        await File.WriteAllBytesAsync(Path.Combine(trip, "day 1", "a.jpg"), content, Token);
        var note = Path.Combine(_servers.Temp, "note.txt");
        await File.WriteAllTextAsync(note, "hello", Token);
        await using var dropped = new DroppedItems(connection => switcher.ClientAsync(connection, Token));

        Assert.Equal([DesktopBridge.FolderUri(trip), DesktopBridge.FileUri(note)], await dropped.LinksAsync([trip, note], server: null));
        Assert.Equal(["https://example.test/a.iso"], await dropped.LinksAsync(["https://example.test/a.iso"], nas));

        var links = await dropped.LinksAsync([trip, note], nas);
        Assert.Equal(2, links.Count);
        Assert.All(links, link => Assert.StartsWith("location://device-", link, StringComparison.Ordinal));
        await using var client = await switcher.ClientAsync(nas, Token);
        var added = await client.Transfers.AddAsync(new AddTransferRequest(new Uri(links[0])) { Destination = new Uri("location://out/"), Folder = "My trip" }, Token);
        await UntilAsync(async () => (await client.Transfers.GetAsync(added.Id, Token)).State == TransferStatus.Completed, "the folder to arrive");
        Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(_servers.Temp, "files-out", "My trip", "day 1", "a.jpg"), Token));

        await Assert.ThrowsAnyAsync<IOException>(() => dropped.LinksAsync([Path.Combine(_servers.Temp, "gone.txt")], nas));
    }

    [Fact]
    public async Task A_torrent_file_opened_with_the_app_is_sent_to_the_server_shown_once_its_page_is_there()
    {
        var (_, nas, _) = await ServerWithFilesAsync();
        var (switcher, view) = Recording(onlyServers: false);
        var torrent = Path.Combine(_servers.Temp, "My 100% torrent #1.torrent");
        await File.WriteAllTextAsync(torrent, "d4:infoe", Token);
        await using var dropped = new DroppedItems(connection => switcher.ClientAsync(connection, Token));
        var (loaded, local, problems) = (false, new List<string>(), new List<string>());
        var handed = new HandedItems(switcher, dropped, () => loaded, links =>
        {
            local.AddRange(links);
            return Task.CompletedTask;
        }, (server, problem) => problems.Add($"{server}: {problem}"));

        // This computer reads it itself, whether the system gives its path or its link
        await handed.TakeAsync([torrent, DesktopBridge.FileUri(torrent), "magnet:?xt=urn:btih:abc"]);
        Assert.Equal(["magnet:?xt=urn:btih:abc", DesktopBridge.FileUri(torrent), DesktopBridge.FileUri(torrent)], local);

        // A server's page has to be signed in to first
        await switcher.ShowAsync(nas, Token);
        var pages = view.Pages.Count;
        await handed.TakeAsync([torrent]);
        await handed.TakeAsync(["magnet:?xt=urn:btih:abc"]);
        Assert.Equal(pages, view.Pages.Count);
        loaded = true;
        await handed.PageLoadedAsync();
        Assert.Equal(pages + 1, view.Pages.Count);
        var links = Uri.UnescapeDataString(view.Pages[^1].Link.Query["?add=".Length..]).Split('\n');
        Assert.Equal("magnet:?xt=urn:btih:abc", links[0]);
        Assert.StartsWith("location://device-", links[1], StringComparison.Ordinal);
        Assert.EndsWith(".torrent", links[1], StringComparison.Ordinal);

        // Once only
        await handed.PageLoadedAsync();
        Assert.Equal(pages + 1, view.Pages.Count);

        await handed.TakeAsync([torrent + ".gone.torrent"]);
        Assert.StartsWith("NAS: ", Assert.Single(problems), StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_only_servers_links_wait_until_one_is_added()
    {
        var server = _servers.Start(password: null);
        var (switcher, view) = Recording(onlyServers: true, server);
        await using var dropped = new DroppedItems(connection => switcher.ClientAsync(connection, Token));
        var handed = new HandedItems(switcher, dropped, () => view.Pages.Count > 0, _ => throw new InvalidOperationException("There's no such page"), (_, _) => { });
        await handed.TakeAsync(["magnet:?xt=urn:btih:abc"]);
        Assert.Empty(view.Pages);

        await switcher.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, null, Token);
        await handed.PageLoadedAsync();
        Assert.EndsWith("?add=" + Uri.EscapeDataString("magnet:?xt=urn:btih:abc"), view.Pages[^1].Link.AbsoluteUri, StringComparison.Ordinal);
    }

    // A switcher with the servers kept, whose pages are recorded
    private (ConnectionSwitcher Switcher, RecordingView View) Recording(bool onlyServers, Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<global::Program>? server = null)
    {
        var view = new RecordingView();
        var store = new ConnectionStore(_servers.Desktop);
        (Uri, Func<Uri>)? local = onlyServers ? null : (new Uri("http://127.0.0.1:5555/"), () => new Uri("http://127.0.0.1:5555/"));
        return (new ConnectionSwitcher(new ServerConnector(store, new FileKeyStore(_servers.Desktop), (server ?? _servers.First).Server.CreateHandler), store, local, view), view);
    }

    private sealed class NoView : IConnectionView
    {
        public void ShowPage(Uri link, Uri site, bool local)
        {
        }

        public void ShowProblem(ServerConnection connection, ConnectionException problem)
        {
        }

        public void ShowNoServer()
        {
        }
    }

    private sealed class RecordingView : IConnectionView
    {
        public List<(Uri Link, Uri Site, bool Local)> Pages { get; } = [];

        public void ShowPage(Uri link, Uri site, bool local) => Pages.Add((link, site, local));

        public void ShowProblem(ServerConnection connection, ConnectionException problem)
        {
        }

        public void ShowNoServer()
        {
        }
    }

    // A server whose first connection is lost, and whose second brings a prompt
    private sealed class FlakyNaqel : INaqel
    {
        private int _subscriptions;

        public int Subscriptions => _subscriptions;

        public ITransferOperations Transfers => throw new NotSupportedException();

        public ILocationOperations Locations => throw new NotSupportedException();

        public IPromptOperations Prompts => throw new NotSupportedException();

        public IAccountOperations Accounts => throw new NotSupportedException();

        public IPluginOperations Plugins => throw new NotSupportedException();

        public IEngineOperations Engines => throw new NotSupportedException();

        public IResolverOperations Resolvers => throw new NotSupportedException();
        public IDeviceFileOperations DeviceFiles => throw new NotSupportedException();

        public ISettingsOperations Settings => throw new NotSupportedException();

        public Task<NaqelInfo> GetInfoAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public async IAsyncEnumerable<NaqelEvent> SubscribeAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _subscriptions) == 1)
            {
                throw new NaqelException(NaqelErrorCode.Failed, "The connection to the server was lost");
            }
            yield return new PromptOpened { Prompt = new PromptInfo("q1", new PromptRequest("prompts.quality", "Which quality?", new PluginView()), DateTimeOffset.UnixEpoch) };
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }
}
