using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Naqel.Desktop.Connections;
using Naqel.Desktop.Host;
using Naqel.Server;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop;

/// <summary>
/// The window, showing the web UI in the system's web view: WebView2 on Windows, WebKitGTK on Linux. It
/// shows this computer's Naqel from the app's own API, or a server's, whichever the switcher in its title
/// bar picks, signed in with a link the app hands it. It stays on the pages of what it shows, opens every other link in
/// the user's browser, and passes only this computer's page's messages to the bridge. Until Naqel has started, or when
/// a server can't be shown, it says why.
/// </summary>
internal sealed class WebWindow : NaqelWindow, IConnectionView
{
    private readonly TextBlock _status = new() { Text = Localizer.Format("window.starting"), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 480, TextAlignment = TextAlignment.Center };
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _starting;
    // Drops are taken only where something is drawn
    private readonly Panel _content = new() { Background = Brushes.Transparent };
    private NativeWebView? _page;
    private ServersPanel? _servers;
    private ConnectionSwitcher? _switcher;
    private Uri? _localAddress;
    private Uri? _site;
    private bool _local = true;

    public WebWindow()
    {
        Title = "Naqel";
        Width = 1180;
        Height = 760;
        MinWidth = 380;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _starting = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 12,
            Children = { new Image { Source = AppIcon.Render(128), Width = 64, Height = 64 }, _status, _actions }
        };
        _content.Children.Add(_starting);
        Content = _content;
        // On Linux everything dropped comes here, wherever on the window, as WebKitGTK tells the page nothing of files. On Windows the
        // web view takes what's dropped on the page itself
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = ItemsOf(e.DataTransfer).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (ItemsOf(e.DataTransfer) is { Count: > 0 } items)
            {
                Dropped?.Invoke(this, items);
            }
        });
    }

    /// <summary>Files and folders were dropped on the window, by their full paths, or links.</summary>
    public event EventHandler<IReadOnlyList<string>>? Dropped;

    /// <summary>The web view, once <see cref="Open"/> has made it.</summary>
    public NativeWebView? Page => _page;

    /// <summary>The servers' panel, once it was opened.</summary>
    internal ServersPanel? Servers => _servers;

    /// <summary>
    /// Which Naqel the window shows; set once the app has its servers, it puts the switcher in the title bar.
    /// </summary>
    public ConnectionSwitcher? Switcher
    {
        get => _switcher;
        set
        {
            _switcher = value;
            TitleBarLeftContent = value == null ? null : new SwitcherButton(value, ShowServers);
        }
    }

    /// <summary>Says why Naqel can't be shown, in place of it.</summary>
    public void ShowProblem(string problem) => ShowMessage(problem, []);

    /// <summary>Says why a server can't be shown, with what can be done: try again, sign in again, or this computer.</summary>
    public void ShowProblem(ServerConnection connection, ConnectionException problem)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(problem);
        var actions = new List<(string, Action)> { (Localizer.Format("window.tryAgain"), () => _ = _switcher?.ShowAsync(connection)) };
        if (problem.Problem == ConnectionProblem.Unauthorized)
        {
            actions.Insert(0, (Localizer.Format("window.signInAgain"), () => ShowServers(connection)));
        }
        actions.Add((Localizer.Format("switcher.thisComputer"), () => _ = _switcher?.ShowLocalAsync()));
        ShowMessage(Localizer.Format("window.cantShow", ("server", connection.Name), ("problem", problem.Message.TrimEnd('.'))), actions);
    }

    /// <summary>Says why what was dropped couldn't be sent to the server shown.</summary>
    public void ShowNotSent(string server, string problem) =>
        ShowMessage(Localizer.Format("window.cantSend", ("server", server), ("problem", problem.TrimEnd('.'))), [(Localizer.Format("window.back"), () => _ = _switcher?.ReloadAsync())]);

    /// <summary>Opens the servers in place of the page: to add one, or with one to sign in to again.</summary>
    public void ShowServers(ServerConnection? signInAgain)
    {
        if (_switcher == null)
        {
            return;
        }
        if (_servers == null)
        {
            _servers = new ServersPanel(_switcher, CloseServers);
            _content.Children.Add(_servers);
        }
        _servers.Show(signInAgain);
        _servers.IsVisible = true;
        _starting.IsVisible = false;
        if (_page != null)
        {
            _page.IsVisible = false;
        }
    }

    /// <summary>
    /// Makes the web view, with the page's messages going to the bridge while it's this computer's, and its other
    /// links going to the browser. What it shows comes from <see cref="ShowPage"/>.
    /// </summary>
    /// <param name="server">The app's own API</param>
    /// <param name="bridge">What this computer's page may ask of the app</param>
    /// <param name="dataDirectory">Naqel's data folder, where the web view keeps what the page stores, such as its theme</param>
    /// <param name="openExternally">Opens a link in the user's browser</param>
    public void Open(DesktopServer server, DesktopBridge bridge, string dataDirectory, Func<Uri, Task> openExternally)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(bridge);
        _localAddress = server.Address;
        _site = server.Address;
        var page = new NativeWebView { IsVisible = false };
        page.EnvironmentRequested += (_, e) => Configure(e, dataDirectory);
        page.NavigationStarted += (_, e) =>
        {
            // Only the pages of what's shown show here; any other goes to the browser
            if (e.Request is { } to && _site is { } site && !IsOwn(site, to))
            {
                e.Cancel = true;
                if (to.Scheme is "http" or "https")
                {
                    _ = openExternally(to);
                }
                return;
            }
            bridge.PageChanged();
        };
        page.NavigationCompleted += (_, e) =>
        {
            if (_servers is { IsVisible: true })
            {
                return;
            }
            _starting.IsVisible = !e.IsSuccess;
            page.IsVisible = e.IsSuccess;
            if (!e.IsSuccess)
            {
                ShowMessage(_local || _switcher?.Current?.Name is not { } server ? Localizer.Format("window.pageDidntLoad") : Localizer.Format("window.serverPageDidntLoad", ("server", server)),
                    [(Localizer.Format("window.tryAgain"), () => _ = _switcher?.ReloadAsync())]);
            }
        };
        // A page that opens another window, such as a plugin's sign-in page, opens it in the browser
        page.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (e.Request is { Scheme: "http" or "https" } to)
            {
                _ = openExternally(to);
            }
        };
        // Only this computer's page talks to the app; a server's page has no say in it
        page.WebMessageReceived += (_, e) =>
        {
            if (e.Body is { } body && IsLocalPage())
            {
                _ = bridge.ReceiveAsync(body);
            }
        };
        // The web view's process can end, such as after a crash; it starts again with a new sign-in
        page.ProcessTerminated += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (_switcher != null)
            {
                _ = _switcher.ReloadAsync();
            }
            else
            {
                ShowPage(server.NewSignInAddress(), server.Address, local: true);
            }
        });
        _page = page;
        _content.Children.Insert(0, page);
        // A system without a web view, such as Linux without WebKitGTK, can't show the page: the window says what's missing
        Dispatcher.UIThread.Post(() =>
        {
            if (page.AdapterInfo is DetailedWebViewAdapterInfo { IsSupported: false } info)
            {
                ShowProblem(Missing(info));
            }
        }, DispatcherPriority.Background);
    }

    /// <summary>Opens a page, keeping to <paramref name="site"/>'s pages; only this computer's may use the bridge.</summary>
    public void ShowPage(Uri link, Uri site, bool local)
    {
        ArgumentNullException.ThrowIfNull(link);
        _site = site;
        _local = local;
        if (_servers != null)
        {
            _servers.IsVisible = false;
        }
        ShowMessage(local || _switcher?.Current?.Name is not { } name ? Localizer.Format("window.opening") : Localizer.Format("window.openingServer", ("server", name)), []);
        if (_page != null)
        {
            _page.IsVisible = false;
            _page.Navigate(link);
        }
    }

    /// <summary>What the window says when the system has no web view it can use.</summary>
    public static string Missing(DetailedWebViewAdapterInfo info) =>
        Localizer.Format("window.noWebView",
            ("reason", info.UnavailableReason?.TrimEnd('.') ?? Localizer.Format("window.noWebViewReason")),
            ("install", Localizer.Format(OperatingSystem.IsWindows() ? "window.installWebView2" : "window.installWebKit")));

    /// <summary>Runs a script in the page, once it's loaded; one before then, or on another page, is dropped.</summary>
    public async Task RunScriptAsync(string script)
    {
        if (_page == null || !IsLocalPage())
        {
            return;
        }
        try
        {
            await _page.InvokeScript(script).ConfigureAwait(true);
        }
        catch (InvalidOperationException)
        {
            // No page yet; the bridge hands over again once the page says it's ready
        }
    }

    /// <summary>What's dropped: files and folders by their full paths, or else the links among a text's lines.</summary>
    internal static IReadOnlyList<string> ItemsOf(IDataTransfer dropped) =>
        dropped.TryGetFiles() is { Length: > 0 } files
            ? [.. files.Select(file => file.TryGetLocalPath()).OfType<string>()]
            : [.. (dropped.TryGetText() ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(line => Uri.TryCreate(line, UriKind.Absolute, out var link) && !link.IsFile)];

    private bool IsLocalPage() => _localAddress is { } address && TalksToApp(address, _local, _page?.Source);

    /// <summary>
    /// Whether the page at <paramref name="source"/> may talk to the app through the bridge: only this computer's,
    /// while it's what the window shows, never a server's.
    /// </summary>
    public static bool TalksToApp(Uri localAddress, bool localShown, Uri? source) => localShown && source != null && IsOwn(localAddress, source);

    // In place of the page: what's going on, or why it can't be shown, with what can be done
    private void ShowMessage(string text, IReadOnlyList<(string Label, Action Act)> actions)
    {
        _status.Text = text;
        _actions.Children.Clear();
        foreach (var (label, act) in actions)
        {
            var button = new Button { Content = label };
            button.Click += (_, _) => act();
            _actions.Children.Add(button);
        }
        _starting.IsVisible = true;
        if (_page != null)
        {
            _page.IsVisible = false;
        }
        if (_servers != null)
        {
            _servers.IsVisible = false;
        }
    }

    // Back from the servers to the page, or to what was said in its place
    private void CloseServers()
    {
        if (_servers != null)
        {
            _servers.IsVisible = false;
        }
        _ = _switcher?.ReloadAsync();
    }

    /// <summary>Whether a link is one of the app's own pages, on its address: the same scheme, host and port.</summary>
    public static bool IsOwn(Uri address, Uri link) =>
        link.IsAbsoluteUri && Uri.Compare(link, address, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;

    // What the page stores, such as its theme, stays in Naqel's data folder, not the web view's own
    private static void Configure(WebViewEnvironmentRequestedEventArgs e, string dataDirectory)
    {
#if DEBUG
        e.EnableDevTools = true;
#endif
        var folder = Path.Combine(dataDirectory, "web-view");
        switch (e)
        {
            case WindowsWebView2EnvironmentRequestedEventArgs webView2:
                webView2.UserDataFolder = folder;
                break;
            case GtkWebViewEnvironmentRequestedEventArgs gtk:
                gtk.BaseDataDirectory = folder;
                gtk.BaseCacheDirectory = Path.Combine(folder, "cache");
                break;
        }
    }
}
