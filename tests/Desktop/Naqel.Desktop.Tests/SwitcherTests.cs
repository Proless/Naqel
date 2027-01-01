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

        var wrong = await Assert.ThrowsAsync<ConnectionException>(() => switcher.UpdateAsync(added, added.Name, added.Address.AbsoluteUri, "not it", Token));
        Assert.Equal(ConnectionProblem.Unauthorized, wrong.Problem);
        _view.Pages.Clear();
        Assert.False(switcher.IsConnected);
        Assert.True(await switcher.UpdateAsync(added, added.Name, added.Address.AbsoluteUri, Password, Token));
        Assert.True(switcher.IsConnected);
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
        var pages = _view.Pages.Count;
        Assert.False(await switcher.UpdateAsync(added, "Home NAS", added.Address.AbsoluteUri, null, Token));
        // Its page stays
        Assert.Equal(pages, _view.Pages.Count);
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
            window.MakeDesktopSettings = close => new DesktopSettingsPanel(new AppUse(_servers.Desktop), null, () => { }, close);
            await switcher.StartAsync(Token);
            Assert.False(window.Servers!.Form!.HasBack);
            var button = (SwitcherButton)window.TitleBarLeftContent!;
            Assert.Equal(["Add a server…"], button.Items.Select(item => (string)item.Header!));
            window.UpdateLayout();
            Assert.Contains("Servers", Text(button));
            // Nothing else leads to the app's settings yet
            Click(window, "Desktop settings");
            Assert.NotNull(window.DesktopSettings);
            await switcher.ReloadAsync(Token);
            Assert.NotNull(window.Servers!.Form);

            var nas = await switcher.AddAsync("NAS", server.Server.BaseAddress.AbsoluteUri, null, Token);
            Assert.Null(window.Servers);
            window.ShowProblem(nas, new ConnectionException(ConnectionProblem.Unreachable, "nas:8080 doesn't answer"));
            Assert.Equal(["Try again", "Servers…", "Desktop settings"], Buttons(window));
            Click(window, "Servers…");
            Assert.Single(window.Servers!.Rows);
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
        var opened = new List<string>();
        var button = new SwitcherButton(switcher, () => opened.Add("add"), () => opened.Add("servers"));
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
        button.Items[3].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(["add", "servers"], opened);
    });

    [Fact]
    public Task A_server_is_added_edited_and_removed_in_its_form_and_the_list_connects() => TestApp.RunAsync(async () =>
    {
        var server = _servers.Start(Password);
        var (switcher, _) = Switcher(server);
        var closed = 0;
        var panel = new ServersPanel(switcher, () => closed++);
        using var shown = new Shown(panel);
        Assert.Single(panel.Rows);

        panel.ShowAdd();
        var form = panel.Form!;
        Assert.True(form.HasBack);
        Assert.Null(form.Remove);
        form.Address.Text = "ftp://nas";
        await form.SubmitAsync();
        Assert.Contains("isn't a valid address", form.Problem.Text, StringComparison.Ordinal);
        form.Address.Text = server.Server.BaseAddress.AbsoluteUri;
        await form.SubmitAsync();
        Assert.Contains("requires a password", form.Problem.Text, StringComparison.Ordinal);
        (form.Name.Text, form.Password.Text) = ("NAS", Password);
        await form.SubmitAsync();
        Assert.False(form.Problem.IsVisible);
        Assert.Equal(("NAS", true), (switcher.Current?.Name, switcher.IsConnected));

        // Only a server that answered says it's connected, and its row leads back to its page
        panel.ShowList();
        Assert.Equal(2, panel.Rows.Count);
        panel.UpdateLayout();
        Assert.Contains("Connected", Texts(panel.Rows[1]));
        ClickNamed(panel.Rows[1], "NAS, Connected");
        Assert.Equal(1, closed);

        // Edited, it has all but its password, which isn't known
        ClickNamed(panel.Rows[1], "Edit NAS");
        form = panel.Form!;
        Assert.Equal(("NAS", server.Server.BaseAddress.AbsoluteUri.TrimEnd('/'), "Unchanged"), (form.Name.Text, form.Address.Text, form.Password.PlaceholderText));
        form.Name.Text = "Home";
        await form.SubmitAsync();
        Assert.Null(panel.Form);
        panel.UpdateLayout();
        Assert.Contains("Home", Texts(panel.Rows[1]));

        // Removing asks first
        ClickNamed(panel.Rows[1], "Edit Home");
        form = panel.Form!;
        form.Remove!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Single(switcher.Servers);
        Assert.True(form.ConfirmRemove!.IsEffectivelyVisible);
        form.ConfirmRemove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitAsync(() => switcher.Current == null);
        Assert.Empty(switcher.Servers);

        // Signing in again needs the password
        panel.ShowSignIn(new ServerConnection("x", "Office", new Uri("http://office:8080/")) { KeyId = "k" });
        await panel.Form!.SubmitAsync();
        Assert.Equal(("Sign in", "Enter the password for Office."), (panel.Form.Submit.Content, panel.Form.Problem.Text));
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
            Assert.True(texts.Contains("Couldn't connect to NAS. nas:8080 rejected the API key."), string.Join(" | ", texts));
            Assert.Equal(["Sign in again", "Try again", "Servers…", "This computer"], Buttons(window));

            window.ShowProblem(nas, new ConnectionException(ConnectionProblem.Incompatible, "The server runs Naqel 0.0.1, which is too old for this app: update the server"));
            Assert.Equal(["Try again", "Servers…", "This computer"], Buttons(window));

            // Signing in again opens the servers in the page's place, for that server
            window.ShowServers(panel => panel.ShowSignIn(nas));
            window.UpdateLayout();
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

    // A button by what it's called, as one with an icon has no text
    private static void ClickNamed(Control within, string name) =>
        Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(within).OfType<Button>().Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == name)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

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
