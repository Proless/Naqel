using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Naqel.Desktop.Host;
using Naqel.Server;

namespace Naqel.Desktop;

/// <summary>
/// The window, showing the web UI from the app's own API in the system's web view (ADR-0018): WebView2 on Windows,
/// WebKitGTK on Linux. It signs in with a link the app hands it, stays on the app's own pages, opens every other link
/// in the user's browser, and passes the page's messages to the bridge. Until Naqel has started, or when it can't be
/// shown, it says why.
/// </summary>
internal sealed class WebWindow : NaqelWindow
{
    private readonly TextBlock _status = new() { Text = "Starting Naqel…", HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 480, TextAlignment = TextAlignment.Center };
    private readonly StackPanel _starting;
    private readonly Panel _content = new();
    private NativeWebView? _page;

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
            Children = { new Image { Source = AppIcon.Render(128), Width = 64, Height = 64 }, _status }
        };
        _content.Children.Add(_starting);
        Content = _content;
    }

    /// <summary>The web view, once <see cref="Open"/> has made it.</summary>
    public NativeWebView? Page => _page;

    /// <summary>Says why Naqel can't be shown, in place of it.</summary>
    public void ShowProblem(string problem)
    {
        _status.Text = problem;
        _starting.IsVisible = true;
        if (_page != null)
        {
            _page.IsVisible = false;
        }
    }

    /// <summary>
    /// Shows the web UI the server serves, signed in, with the page's messages going to the bridge.
    /// </summary>
    /// <param name="server">The app's own API</param>
    /// <param name="bridge">What the page may ask of the app</param>
    /// <param name="dataDirectory">Naqel's data folder, where the web view keeps what the page stores, such as its theme</param>
    /// <param name="openExternally">Opens a link in the user's browser</param>
    public void Open(DesktopServer server, DesktopBridge bridge, string dataDirectory, Func<Uri, Task> openExternally)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(bridge);
        var page = new NativeWebView { IsVisible = false };
        page.EnvironmentRequested += (_, e) => Configure(e, dataDirectory);
        page.NavigationStarted += (_, e) =>
        {
            // Only the app's own pages show here; any other goes to the browser
            if (e.Request is { } to && !IsOwn(server.Address, to))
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
            _starting.IsVisible = !e.IsSuccess;
            page.IsVisible = e.IsSuccess;
            if (!e.IsSuccess)
            {
                _status.Text = "Naqel's page didn't load.";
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
            if (e.Body is { } body && page.Source is { } at && IsOwn(server.Address, at))
            {
                _ = bridge.ReceiveAsync(body);
            }
        };
        // The web view's process can end, such as after a crash; it starts again with a new sign-in
        page.ProcessTerminated += (_, _) => Dispatcher.UIThread.Post(() => page.Navigate(server.NewSignInAddress()));
        _page = page;
        _content.Children.Add(page);
        page.Navigate(server.NewSignInAddress());
        // A system without a web view, such as Linux without WebKitGTK, can't show the page: the window says what's missing
        Dispatcher.UIThread.Post(() =>
        {
            if (page.AdapterInfo is DetailedWebViewAdapterInfo { IsSupported: false } info)
            {
                ShowProblem(Missing(info));
            }
        }, DispatcherPriority.Background);
    }

    /// <summary>What the window says when the system has no web view it can use.</summary>
    public static string Missing(DetailedWebViewAdapterInfo info) =>
        $"Naqel can't show its page here: {info.UnavailableReason?.TrimEnd('.') ?? "this system has no web view"}. "
        + (OperatingSystem.IsWindows()
            ? "Install Microsoft's WebView2 runtime"
            : "Install WebKitGTK (webkit2gtk 4.1)")
        + ", or start Naqel with --classic.";

    /// <summary>Runs a script in the page, once it's loaded; one before then, or on another page, is dropped.</summary>
    public async Task RunScriptAsync(string script)
    {
        if (_page == null)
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
