using Avalonia.Controls;
using Avalonia.Interactivity;
using Microsoft.AspNetCore.Mvc.Testing;
using Naqel.Desktop.Connections;

namespace Naqel.Desktop.Tests;

/// <summary>
/// Which Naqel the window shows: this computer's or a server's, the one shown last when the app starts, and
/// why a server can't be shown, with what the user can do; and the switcher, the servers' panel and the window saying
/// so, headless.
/// </summary>
public sealed class SwitcherTests : IAsyncLifetime
{
    private const string Password = "server password";

    private static readonly Uri LocalAddress = new("http://127.0.0.1:5555/");

    private readonly TestServers _servers = new();
    private readonly FakeView _view = new();
    private int _localSignIns;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _servers.DisposeAsync();

    private (ConnectionSwitcher Switcher, FileKeyStore Keys) Switcher(WebApplicationFactory<global::Program>? server, IConnectionView? view = null, bool onlyServers = false)
    {
        var keys = new FileKeyStore(_servers.Desktop);
        var store = new ConnectionStore(_servers.Desktop);
        var connector = new ServerConnector(store, keys, server == null ? null : server.Server.CreateHandler);
        (Uri, Func<Uri>)? local = onlyServers ? null : (LocalAddress, () => new Uri(LocalAddress, $"api/v1/auth/link?token=local-{++_localSignIns}"));
        return (new ConnectionSwitcher(connector, store, local, view ?? _view), keys);
    }

    [Fact]
    public async Task It_starts_on_this_computer_and_opens_a_server_added_and_again_on_the_next_start()
    {
        var server = _servers.Start(password: null);
        var (switcher, _) = Switcher(server);
        var changes = 0;
        switcher.Changed += (_, _) => changes++;

        await switcher.StartAsync(Token);
        Assert.Null(switcher.Current);
        var shown = Assert.Single(_view.Pages);
        Assert.Equal((LocalAddress, true), (shown.Site, shown.Local));
        Assert.StartsWith(LocalAddress.AbsoluteUri, shown.Link.AbsoluteUri, StringComparison.Ordinal);

        var added = await switcher.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, null, Token);
        Assert.Equal(added, switcher.Current);
        Assert.Equal((server.Server.BaseAddress, false), (_view.Pages[^1].Site, _view.Pages[^1].Local));
        Assert.True(changes >= 2);

        // The next start shows it again
        var (next, _) = Switcher(server);
        _view.Pages.Clear();
        await next.StartAsync(Token);
        Assert.Equal(added.Id, next.Current?.Id);
        Assert.False(Assert.Single(_view.Pages).Local);

        await next.ShowLocalAsync();
        var (afterThat, _) = Switcher(server);
        await afterThat.StartAsync(Token);
        Assert.Null(afterThat.Current);
    }

    [Fact]
    public async Task A_key_that_doesnt_work_asks_to_sign_in_again_and_a_server_gone_to_try_again()
    {
        var server = _servers.Start(Password);
        var (switcher, keys) = Switcher(server);
        var added = await switcher.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, Password, Token);
        Assert.Empty(_view.Problems);

        await keys.RemoveAsync(added.Id, Token);
        Assert.False(await switcher.ShowAsync(added, Token));
        var problem = Assert.Single(_view.Problems);
        Assert.Equal((added.Id, ConnectionProblem.Unauthorized), (problem.Connection.Id, problem.Problem.Problem));
        // It stays the one shown, so trying again or signing in again is about it
        Assert.Equal(added.Id, switcher.Current?.Id);

        var wrong = await Assert.ThrowsAsync<ConnectionException>(() => switcher.SignInAgainAsync(added, "not it", Token));
        Assert.Equal(ConnectionProblem.Unauthorized, wrong.Problem);
        _view.Pages.Clear();
        await switcher.SignInAgainAsync(added, Password, Token);
        Assert.False(Assert.Single(_view.Pages).Local);

        // A server that doesn't answer says so
        var gone = await switcher.AddAsync("Gone", server.Server.BaseAddress.AbsoluteUri, Password, Token);
        await server.DisposeAsync();
        var (offline, _) = Switcher(server: null);
        Assert.False(await offline.ShowAsync(gone, Token));
        Assert.Equal(ConnectionProblem.Unreachable, _view.Problems[^1].Problem.Problem);
    }

    [Fact]
    public async Task Forgetting_or_renaming_the_server_shown_follows_it()
    {
        var server = _servers.Start(password: null);
        var (switcher, _) = Switcher(server);
        var added = await switcher.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, null, Token);
        switcher.Rename(added, "Home NAS");
        Assert.Equal("Home NAS", switcher.Current?.Name);
        Assert.Equal("Home NAS", Assert.Single(switcher.Servers).Name);

        await switcher.ForgetAsync(switcher.Current!, Token);
        Assert.Empty(switcher.Servers);
        Assert.Null(switcher.Current);
        Assert.True(_view.Pages[^1].Local);
    }

    [Fact]
    public async Task With_only_servers_another_one_is_shown_in_place_of_this_computer_or_one_is_added()
    {
        var server = _servers.Start(password: null);
        var (switcher, _) = Switcher(server, onlyServers: true);
        Assert.False(switcher.HasLocal);
        await switcher.StartAsync(Token);
        Assert.Equal((null, 1), (switcher.Current, _view.NoServers));
        Assert.Empty(_view.Pages);
        await Assert.ThrowsAsync<InvalidOperationException>(switcher.ShowLocalAsync);

        var nas = await switcher.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, null, Token);
        var office = await switcher.AddAsync("Office", server.Server.BaseAddress.AbsoluteUri, null, Token);
        await switcher.ForgetAsync(office, Token);
        Assert.Equal(nas.Id, switcher.Current?.Id);

        // What was shown last isn't known, such as when this computer was
        File.Delete(Path.Combine(_servers.Desktop, ConnectionStore.CurrentFileName));
        var (next, _) = Switcher(server, onlyServers: true);
        await next.StartAsync(Token);
        Assert.Equal(nas.Id, next.Current?.Id);

        await next.ForgetAsync(nas, Token);
        Assert.Equal((null, 2), (next.Current, _view.NoServers));
        await next.ReloadAsync(Token);
        Assert.Equal(3, _view.NoServers);
        Assert.All(_view.Pages, page => Assert.False(page.Local));
    }

    [Fact]
    public Task With_only_servers_nothing_offers_this_computer() => TestApp.RunAsync(async () =>
    {
        var window = new WebWindow();
        window.Show();
        try
        {
            var server = _servers.Start(password: null);
            var (switcher, _) = Switcher(server, window, onlyServers: true);
            window.Switcher = switcher;
            await switcher.StartAsync(Token);
            Assert.True(window.Servers!.IsVisible);
            Assert.False(window.Servers.HasBack);
            var button = (SwitcherButton)window.TitleBarLeftContent!;
            Assert.Equal(["Add a server…", "Servers…"], button.Items.Select(item => (string)item.Header!));
            window.UpdateLayout();
            Assert.Contains("Servers", Text(button));

            var nas = await switcher.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, null, Token);
            Assert.False(window.Servers.IsVisible);
            window.ShowProblem(nas, new ConnectionException(ConnectionProblem.Unreachable, "nas:8080 doesn't answer"));
            Assert.Equal(["Try again", "Servers…"], Buttons(window));
            Click(window, "Servers…");
            Assert.True(window.Servers.IsVisible);
            Assert.True(window.Servers.HasBack);
            Assert.DoesNotContain("This computer", Texts(window));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task The_switcher_names_what_is_shown_and_offers_this_computer_the_servers_and_adding_one() => TestApp.RunAsync(async () =>
    {
        var server = _servers.Start(password: null);
        var (switcher, _) = Switcher(server);
        await switcher.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, null, Token);
        var shownServers = new List<ServerConnection?>();
        var button = new SwitcherButton(switcher, shownServers.Add);
        using var shown = new Shown(button);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.Contains("NAS", Text(button));
        Assert.Equal(["This computer", "NAS", "Add a server…", "Servers…"], button.Items.Select(item => (string)item.Header!));
        Assert.NotNull(button.Items[1].Icon);
        Assert.Null(button.Items[0].Icon);

        button.Items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Null(switcher.Current);
        Assert.Contains("This computer", Text(button));
        button.Items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal([null], shownServers);
    });

    [Fact]
    public Task The_servers_panel_adds_one_says_why_it_cant_and_forgets_one_after_asking() => TestApp.RunAsync(async () =>
    {
        var server = _servers.Start(Password);
        var (switcher, _) = Switcher(server);
        var closed = 0;
        var panel = new ServersPanel(switcher, () => closed++);
        using var shown = new Shown(panel);
        var (name, address, password, submit, problem, list) = panel.Parts;

        address.Text = "ftp://nas";
        await panel.SubmitAsync();
        Assert.True(problem.IsVisible);
        Assert.Contains("isn't a valid address", problem.Text, StringComparison.Ordinal);

        address.Text = server.Server.BaseAddress.AbsoluteUri;
        await panel.SubmitAsync();
        Assert.Contains("requires a password", problem.Text, StringComparison.Ordinal);
        name.Text = "NAS";
        password.Text = Password;
        await panel.SubmitAsync();
        Assert.False(problem.IsVisible);
        Assert.Equal("", password.Text);
        Assert.Equal("NAS", switcher.Current?.Name);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var row = Assert.Single(list.Children.OfType<Border>());
        Assert.Contains(Texts(row), text => text.Contains("API key", StringComparison.Ordinal));

        // Removing asks first
        Click(row, "Remove");
        Assert.Single(switcher.Servers);
        Click(row, "Remove", last: true);
        // It's shown until it's forgotten
        await WaitAsync(() => switcher.Current == null);
        Assert.Empty(switcher.Servers);

        // Signing in again shows only the password
        panel.Show(new ServerConnection("x", "Office", new Uri("http://office:8080/")) { KeyId = "k" });
        Assert.False(address.IsEffectivelyVisible);
        Assert.True(password.IsEffectivelyVisible);
        Assert.Equal("Sign in", submit.Content);
    });

    [Fact]
    public Task The_window_says_why_a_server_cant_be_shown_with_what_can_be_done() => TestApp.RunAsync(() =>
    {
        var window = new WebWindow();
        window.Show();
        try
        {
            var (switcher, _) = Switcher(server: null, window);
            window.Switcher = switcher;
            var nas = new ServerConnection("1", "NAS", new Uri("http://nas:8080/")) { KeyId = "k" };
            window.ShowProblem(nas, new ConnectionException(ConnectionProblem.Unauthorized, "nas:8080 rejected the API key"));
            var texts = Texts(window);
            Assert.True(texts.Contains("Couldn't open NAS. nas:8080 rejected the API key."), string.Join(" | ", texts));
            Assert.Equal(["Sign in again", "Try again", "This computer"], Buttons(window));

            window.ShowProblem(nas, new ConnectionException(ConnectionProblem.Incompatible, "The server runs Naqel 0.0.1, which is too old for this app: update the server"));
            Assert.Equal(["Try again", "This computer"], Buttons(window));

            // Signing in again opens the servers in the page's place, for that server
            window.ShowServers(nas);
            window.UpdateLayout();
            Assert.True(window.Servers!.IsVisible);
            Assert.Contains("Sign in to NAS again", Texts(window));
        }
        finally
        {
            window.Close();
        }
    });

    // A control in a window, as it has text to read only once it's laid out
    private sealed class Shown : IDisposable
    {
        private readonly Window _window;

        public Shown(Control control)
        {
            _window = new Window { Content = control };
            _window.Show();
        }

        public void Dispose() => _window.Close();
    }

    private static string Text(Control control) => string.Join(" ", Texts(control));

    private static List<string> Texts(Control control) =>
        [.. Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(control).OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text ?? "")];

    private static List<string> Buttons(Control control) =>
        [.. Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(control).OfType<Button>()
            .Where(button => button.IsEffectivelyVisible && button.Content is string && button is not SwitcherButton && button.Name is null or "")
            .Select(button => (string)button.Content!)];

    private static void Click(Control within, string label, bool last = false)
    {
        var buttons = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(within).OfType<Button>().Where(button => (button.Content as string) == label).ToList();
        (last ? buttons[^1] : buttons[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var until = DateTime.UtcNow.AddSeconds(10); !condition(); await Task.Delay(20))
        {
            Assert.True(DateTime.UtcNow < until, "It didn't happen in time");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
    }

    private sealed class FakeView : IConnectionView
    {
        public List<(Uri Link, Uri Site, bool Local)> Pages { get; } = [];

        public List<(ServerConnection Connection, ConnectionException Problem)> Problems { get; } = [];

        public void ShowPage(Uri link, Uri site, bool local) => Pages.Add((link, site, local));

        public void ShowProblem(ServerConnection connection, ConnectionException problem) => Problems.Add((connection, problem));

        public int NoServers { get; private set; }

        public void ShowNoServer() => NoServers++;
    }
}
