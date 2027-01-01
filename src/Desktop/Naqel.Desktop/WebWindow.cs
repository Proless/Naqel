using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Naqel.Desktop.Connections;
using Naqel.Desktop.Host;
using Naqel.Desktop.Integration;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop;

/// <summary>
/// The window, showing the web UI in the system's web view: WebView2 on Windows, WebKitGTK on Linux. It
/// shows this computer's Naqel from the app's own API, or a server's, whichever the switcher in its title
/// bar picks, signed in with a link the app hands it. It stays on the pages of what it shows, opens every other link in
/// the user's browser, and passes the page's messages to the bridge for it: this computer's page has one, and a server's
/// another, which does far less. Until Naqel has started, or when a server can't be shown, it says why.
/// </summary>
internal sealed class WebWindow : NaqelWindow, IConnectionView
{
    private readonly TextBlock _status = new() { Text = Localizer.Format("window.starting"), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 480, TextAlignment = TextAlignment.Center };
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _starting;
    // Drops are taken only where something is drawn
    private readonly Panel _content = new() { Background = Brushes.Transparent };
    private NativeWebView? _page;
    // One of the app's own views, while it's open in place of the page
    private Control? _panel;
    private ConnectionSwitcher? _switcher;
    private Uri? _site;
    private PageBridge? _bridge;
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

    /// <summary>Whether the page of what's shown has loaded, also while a view of the app's own is in its place.</summary>
    public bool IsPageLoaded { get; private set; }

    /// <summary>The page of what's shown has loaded.</summary>
    public event EventHandler? PageLoaded;

    /// <summary>Files and folders were dropped on the window, by their full paths, or links.</summary>
    public event EventHandler<IReadOnlyList<string>>? Dropped;

    /// <summary>The web view, once <see cref="Open"/> has made it.</summary>
    public NativeWebView? Page => _page;

    /// <summary>The servers, while they're open.</summary>
    internal ServersPanel? Servers => _panel as ServersPanel;

    /// <summary>The app's own settings, while they're open.</summary>
    internal DesktopSettingsPanel? DesktopSettings => _panel as DesktopSettingsPanel;

    /// <summary>What this computer's page may ask of the app.</summary>
    public DesktopBridge? LocalBridge { get; set; }

    /// <summary>Makes what a server's page may ask of the app, for each time one is shown.</summary>
    public Func<ServerConnection, PageBridge>? ServerBridge { get; set; }

    /// <summary>Makes the app's own settings, given the way back from them; only with only servers, as this computer's page has them else.</summary>
    public Func<Action, DesktopSettingsPanel>? MakeDesktopSettings { get; set; }

    /// <summary>The question at the first start, while it's asked.</summary>
    internal FirstStartPanel? FirstStart { get; private set; }

    /// <summary>Asks at the first start whether only servers are used, or this computer's Naqel too.</summary>
    public async Task<bool> AskOnlyServersAsync()
    {
        var chosen = new TaskCompletionSource<bool>();
        _content.Children.Add(FirstStart = new FirstStartPanel(onlyServers => chosen.TrySetResult(onlyServers)));
        _starting.IsVisible = false;
        var onlyServers = await chosen.Task.ConfigureAwait(true);
        _content.Children.Remove(FirstStart);
        FirstStart = null;
        _starting.IsVisible = true;
        return onlyServers;
    }

    /// <summary>
    /// Which Naqel the window shows; set once the app has its servers, it puts the switcher in the title bar.
    /// </summary>
    public ConnectionSwitcher? Switcher
    {
        get => _switcher;
        set
        {
            _switcher = value;
            TitleBarLeftContent = value == null ? null : new SwitcherButton(value, () => ShowServers(panel => panel.ShowAdd()), () => ShowServers());
        }
    }

    /// <summary>Says why Naqel can't be shown, in place of it.</summary>
    public void ShowProblem(string problem) => ShowMessage(problem, []);

    /// <summary>Says why a server can't be shown, with what can be done: try again, sign in again, or this computer or the servers.</summary>
    public void ShowProblem(ServerConnection connection, ConnectionException problem)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(problem);
        // What was loaded before isn't this server's
        IsPageLoaded = false;
        var actions = new List<(string, Action)> { (Localizer.Format("window.tryAgain"), () => _ = _switcher?.ShowAsync(connection)) };
        if (problem.Problem == ConnectionProblem.Unauthorized)
        {
            actions.Insert(0, (Localizer.Format("window.signInAgain"), () => ShowServers(panel => panel.ShowSignIn(connection))));
        }
        actions.Add((Localizer.Format("switcher.servers"), () => ShowServers()));
        if (_switcher?.HasLocal == true)
        {
            actions.Add((Localizer.Format("switcher.thisComputer"), () => _ = _switcher.ShowLocalAsync()));
        }
        else if (MakeDesktopSettings != null)
        {
            actions.Add((Localizer.Format("use.settings"), ShowDesktopSettings));
        }
        ShowMessage(Localizer.Format("window.cantShow", ("server", connection.Name), ("problem", problem.Message.TrimEnd('.'))), actions);
    }

    /// <summary>Says why what was dropped couldn't be sent to the server shown.</summary>
    public void ShowNotSent(string server, string problem) =>
        ShowMessage(Localizer.Format("window.cantSend", ("server", server), ("problem", problem.TrimEnd('.'))), [(Localizer.Format("window.back"), () => _ = _switcher?.ReloadAsync())]);

    /// <summary>Asks before the app ends while files are being saved: whether to go on saving, or to stop.</summary>
    public void AskStopSaving(Action stop) => ShowMessage(Localizer.Format("window.stillSaving"),
        [(Localizer.Format("window.keepSaving"), () => _ = _switcher?.ReloadAsync()), (Localizer.Format("window.stopSaving"), stop)]);

    /// <summary>Opens the form to add a server, as there's nothing else to show.</summary>
    public void ShowNoServer()
    {
        IsPageLoaded = false;
        ShowServers(panel => panel.ShowAdd());
    }

    /// <summary>Opens the servers in place of the page: their list, or the form that <paramref name="open"/> opens.</summary>
    internal void ShowServers(Action<ServersPanel>? open = null)
    {
        if (_switcher == null)
        {
            return;
        }
        var panel = new ServersPanel(_switcher, ClosePanel, MakeDesktopSettings == null ? null : ShowDesktopSettings);
        open?.Invoke(panel);
        ShowPanel(panel);
    }

    /// <summary>Opens the app's own settings in place of the page.</summary>
    public void ShowDesktopSettings()
    {
        if (MakeDesktopSettings is { } make)
        {
            ShowPanel(make(ClosePanel));
        }
    }

    private void ShowPanel(Control panel)
    {
        RemovePanel();
        _content.Children.Add(_panel = panel);
        _starting.IsVisible = false;
        _page?.IsVisible = false;
    }

    private void RemovePanel()
    {
        if (_panel != null)
        {
            _content.Children.Remove(_panel);
            _panel = null;
        }
    }

    // Back to the page as it was, or to what was said in its place
    private void ClosePanel()
    {
        RemovePanel();
        if (_page != null && IsPageLoaded)
        {
            _starting.IsVisible = false;
            _page.IsVisible = true;
        }
        else
        {
            _ = _switcher?.ReloadAsync();
        }
    }

    /// <summary>
    /// Makes the web view, with the page's messages going to the bridge for it, and its other links going to the browser.
    /// What it shows comes from <see cref="ShowPage"/>.
    /// </summary>
    /// <param name="dataDirectory">Naqel's data folder, where the web view keeps what the page stores, such as its theme</param>
    /// <param name="openExternally">Opens a link in the user's browser</param>
    public void Open(string dataDirectory, Func<Uri, Task> openExternally)
    {
        var page = new NativeWebView { IsVisible = false };
        page.EnvironmentRequested += (_, e) => Configure(e, dataDirectory);
        page.AdapterCreated += (_, e) =>
        {
            if (OperatingSystem.IsWindows() && e.TryGetPlatformHandle() is IWindowsWebView2PlatformHandle webView2)
            {
                WebView2Settings.Apply(webView2);
            }
        };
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
            LocalBridge?.PageChanged();
        };
        page.NavigationCompleted += (_, e) =>
        {
            IsPageLoaded = e.IsSuccess;
            if (e.IsSuccess)
            {
                _ = page.InvokeScript(AppPage.Script);
                PageLoaded?.Invoke(this, EventArgs.Empty);
            }
            if (_panel != null)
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
        page.WebMessageReceived += (_, e) =>
        {
            if (e.Body is { } body && BridgeFor(page.Source) is { } bridge)
            {
                _ = bridge.ReceiveAsync(body);
            }
        };
        // The web view's process can end, such as after a crash; it starts again with a new sign-in
        page.ProcessTerminated += (_, _) => Dispatcher.UIThread.Post(() => _ = _switcher?.ReloadAsync());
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

    /// <summary>
    /// Opens a page, keeping to <paramref name="site"/>'s pages; this computer's talks to <see cref="LocalBridge"/>, and a
    /// server's to one of its own.
    /// </summary>
    public void ShowPage(Uri link, Uri site, bool local)
    {
        ArgumentNullException.ThrowIfNull(link);
        IsPageLoaded = false;
        _site = site;
        _local = local;
        _bridge = local ? LocalBridge : _switcher?.Current is { } shown ? ServerBridge?.Invoke(shown) : null;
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

    /// <summary>
    /// Runs a script of <paramref name="bridge"/>'s in the page that talks to it, once it's loaded; one before then, or when
    /// another page is shown, is dropped.
    /// </summary>
    public async Task RunScriptAsync(PageBridge bridge, string script)
    {
        if (_page == null || BridgeFor(_page.Source) != bridge)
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

    /// <summary>
    /// What the page at <paramref name="source"/> talks to the app through: the bridge for what the window shows, if it's one
    /// of its pages; <c>null</c> for any other, such as the one before while another is on its way.
    /// </summary>
    internal PageBridge? BridgeFor(Uri? source) => source != null && _site is { } site && IsOwn(site, source) ? _bridge : null;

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
        RemovePanel();
    }

    /// <summary>Whether a link is one of the app's own pages, on its address: the same scheme, host and port.</summary>
    public static bool IsOwn(Uri address, Uri link) =>
        link.IsAbsoluteUri && Uri.Compare(link, address, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;

    // What the page stores, such as its theme, stays in Naqel's data folder, not the web view's own
    private static void Configure(WebViewEnvironmentRequestedEventArgs e, string dataDirectory)
    {
        // Only for whoever works on Naqel, who asks for them
#if DEBUG
        e.EnableDevTools = Environment.GetEnvironmentVariable("NAQEL_DEVTOOLS") == "1";
#else
        e.EnableDevTools = false;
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
