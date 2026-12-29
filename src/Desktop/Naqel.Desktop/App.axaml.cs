using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using Naqel.Application;
using Naqel.Contracts;
using Naqel.Desktop.Connections;
using Naqel.Desktop.Host;
using Naqel.Desktop.Integration;
using Naqel.Server;
using Naqel.Desktop.Localization;
using Naqel.Plugins;

namespace Naqel.Desktop;

/// <summary>
/// The app: starts Naqel on its data folder and serves it to the window, which shows the web UI, this computer's or a
/// server's, and keeps a tray icon, so closing the window hides it while the jobs go on. Links another start of Naqel
/// hands over open in the window.
/// </summary>
// Avalonia never disposes the application; QuitAsync stops what it holds before the app ends
#pragma warning disable CA1001
internal sealed partial class App : Avalonia.Application
#pragma warning restore CA1001
{
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private WebWindow? _window;
    private NaqelApp? _naqel;
    private DesktopServer? _server;
    private FollowedNaqels? _followed;
    private DroppedItems? _dropped;
    private NativeMenuItem? _show;
    private NativeMenuItem? _pauseAll;
    private NativeMenuItem? _resumeAll;
    private NativeMenuItem? _quit;
    private IKeyStore? _keys;
    private ServerFiles? _serverFiles;
    private bool _quitting;

    /// <summary>What <see cref="Program"/> started the app with; the tests leave it unset.</summary>
    public static AppStartup? Startup { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Only the real app starts Naqel, not the tests
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Startup is { } startup)
        {
            _desktop = desktop;
            _window = new WebWindow();
            _window.Closing += (_, e) =>
            {
                // Closing the window hides it; the jobs go on, and the tray brings it back
                if (!_quitting)
                {
                    e.Cancel = true;
                    _window.Hide();
                }
            };
            desktop.MainWindow = _window;
            AddTrayIcon();
            // Started with the system, Naqel waits in the tray
            if (!startup.Command.Minimized || startup.Instance == null)
            {
                _window.Show();
            }
            _ = StartAsync(startup);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartAsync(AppStartup startup)
    {
        var command = startup.Command;
        try
        {
            if (startup.Instance is not { } instance)
            {
                ShowProblem(Localizer.Format("app.alreadyRunning", ("folder", command.DataDirectory)));
                return;
            }
            // The plugins that come with the app, and the user's Downloads folder as the first location. The transfers go on as
            // Naqel starts, and those from servers once the app has their keys
            var connectorReady = new TaskCompletionSource<ServerConnector>(TaskCreationOptions.RunContinuationsAsynchronously);
            var serverFiles = _serverFiles = new ServerFiles(connectorReady.Task);
            var options = new NaqelAppOptions
            {
                DataDirectory = command.DataDirectory,
                BundledPlugins = Path.Combine(AppContext.BaseDirectory, "plugins"),
                DefaultLocation = KnownFolders.Downloads(),
                BuiltIns = { new BuiltInPlugin("servers", registry => registry.AddSourceResolver(serverFiles, ResolverRole.Protocol)) }
            };
            // Opening the database and loading the plugins happen off the UI thread, so the window stays responsive
            _naqel = await Task.Run(() => NaqelApp.StartAsync(options)).ConfigureAwait(true);
            Use(await _naqel.Settings.GetAsync().ConfigureAwait(true));
            // Naqel's API, events and web UI on the loopback address, for the window to show
            _server = await DesktopServer.StartAsync(_naqel, options, Path.Combine(AppContext.BaseDirectory, "wwwroot")).ConfigureAwait(true);
            var notifier = SystemNotifier.Create(SaveIcon(command.DataDirectory));
            var integration = SystemIntegration.Create(Launch.Current(command.DataArguments));
            var services = new WindowServices(_window!);
            // The page asks the app for what only it can do; the app tells the user through the system while they
            // don't look at the page, which tells them itself
            _window!.LocalBridge = new DesktopBridge(new BridgeHost(services, integration), _window.RunScriptAsync);
            Action<string, string> NotifyUnless(Func<bool> seen) => (title, message) => Dispatcher.UIThread.Post(() =>
            {
                if (!seen())
                {
                    notifier?.TryShow(title, message);
                }
            });
            // A server's page says nothing of this computer's transfers, such as those that save its files here
            var local = new DesktopEvents(_naqel, NotifyUnless(() => IsLookedAt() && _window.Switcher?.Current == null)) { OnSettings = settings => Dispatcher.UIThread.Post(() => Use(settings)) };
            local.Start();
            _window.Open(_server, command.DataDirectory, services.OpenUrlAsync);
            // This computer's Naqel or one of the servers, whichever was shown last. The app follows this
            // computer's always, as its downloads go on, and the server shown; the tray acts on the one shown
            _keys = await KeyStores.OpenAsync(command.DataDirectory).ConfigureAwait(true);
            var connections = new ConnectionStore(command.DataDirectory);
            var server = _server;
            var connector = new ServerConnector(connections, _keys);
            connectorReady.SetResult(connector);
            var switcher = new ConnectionSwitcher(connector, connections, (server.Address, server.NewSignInAddress), _window);
            var jobs = _naqel.Jobs;
            _window.ServerBridge = shown => new ServerPageBridge(shown, services.PickFolderAsync, jobs, switcher.ShowLocalAsync, _window.RunScriptAsync);
            _followed = new FollowedNaqels(local, connection => switcher.ClientAsync(connection), NotifyUnless(IsLookedAt));
            switcher.Changed += (_, _) => _ = FollowShownAsync(switcher);
            _window.Switcher = switcher;
            _dropped = new DroppedItems(connection => switcher.ClientAsync(connection));
            _window.Dropped += (_, items) => _ = TakeDroppedAsync(_dropped, items, switcher.Current);
            await switcher.StartAsync().ConfigureAwait(true);
            if (command.Links.Count > 0)
            {
                await HandOverAsync(command.Links).ConfigureAwait(true);
            }
            // Another start of Naqel shows the window, with the links it was given
            instance.OnLinks(links => Dispatcher.UIThread.Post(() =>
            {
                ShowWindow();
                if (links.Count > 0)
                {
                    _ = HandOverAsync(links);
                }
            }));
        }
#pragma warning disable CA1031 // Whatever stops Naqel from starting, the window says what it was
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ShowProblem(Localizer.Format("app.couldntStart", ("problem", ex.Message)));
        }
    }

    /// <summary>
    /// Speaks this computer's Naqel's language, and is light or dark as it is, as the page does.
    /// </summary>
    internal void Use(NaqelSettings settings)
    {
        Localizer.SetLanguage(settings.Language);
        RequestedThemeVariant = settings.Scheme switch
        {
            ColorScheme.Light => ThemeVariant.Light,
            ColorScheme.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }

    private void ShowProblem(string problem) => _window?.ShowProblem(problem);

    // Links open in New transfer: through the bridge on this computer's page, on a server's own page for a server
    private async Task HandOverAsync(IReadOnlyList<string> links)
    {
        if (_window?.Switcher?.HandOver(links) != true && _window?.LocalBridge is { } bridge)
        {
            await bridge.HandOverAsync(links).ConfigureAwait(true);
        }
    }

    // What was dropped opens in New transfer, where its server is still shown
    private async Task TakeDroppedAsync(DroppedItems dropped, IReadOnlyList<string> items, ServerConnection? server)
    {
        try
        {
            var links = await dropped.LinksAsync(items, server).ConfigureAwait(true);
            if (_window?.Switcher?.Current?.Id == server?.Id && links.Count > 0)
            {
                await HandOverAsync(links).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NaqelException or ConnectionException or HttpRequestException)
        {
            if (server != null && _window?.Switcher?.Current?.Id == server.Id)
            {
                _window.ShowNotSent(server.Name, ex.Message);
            }
        }
    }

    // The app follows the server shown, and the tray says which Naqel it acts on
    private async Task FollowShownAsync(ConnectionSwitcher switcher)
    {
        if (_followed == null)
        {
            return;
        }
        try
        {
            await _followed.FollowAsync(switcher.Current).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is ConnectionException or IOException or InvalidOperationException or Tmds.DBus.Protocol.DBusExceptionBase)
        {
            // Its key can't be read: the window says so when it opens the server
        }
        Dispatcher.UIThread.Post(UpdateTrayMenu);
    }

    // The tray menu's items, localized, naming the Naqel they act on
    private void UpdateTrayMenu()
    {
        var name = _followed?.ShownName;
        _show?.Header = Localizer.Format("tray.show");
        _pauseAll?.Header = name == null ? Localizer.Format("tray.pauseAll") : Localizer.Format("tray.pauseAllOn", ("server", name));
        _resumeAll?.Header = name == null ? Localizer.Format("tray.resumeAll") : Localizer.Format("tray.resumeAllOn", ("server", name));
        _quit?.Header = Localizer.Format("tray.quit");
    }

    // Whether the user looks at the window: it's shown, in front, and not minimized
    private bool IsLookedAt() => _window is { IsVisible: true, IsActive: true } window && window.WindowState != WindowState.Minimized;

    private void AddTrayIcon()
    {
        var show = _show = new NativeMenuItem();
        show.Click += (_, _) => ShowWindow();
        var pauseAll = _pauseAll = new NativeMenuItem();
        pauseAll.Click += (_, _) => Run(_followed == null ? null : _followed.Shown.PauseAllAsync);
        var resumeAll = _resumeAll = new NativeMenuItem();
        resumeAll.Click += (_, _) => Run(_followed == null ? null : _followed.Shown.ResumeAllAsync);
        var quit = _quit = new NativeMenuItem();
        quit.Click += (_, _) => _ = QuitAsync();
        UpdateTrayMenu();
        Localizer.LanguageChanged += () => Dispatcher.UIThread.Post(UpdateTrayMenu);

        var tray = new TrayIcon
        {
            Icon = AppIcon.Create(),
            ToolTipText = "Naqel",
            Menu = [show, pauseAll, resumeAll, new NativeMenuItemSeparator(), quit]
        };
        tray.Clicked += (_, _) => ShowWindow();
        TrayIcon.SetIcons(this, [tray]);
    }

    // A tray item acts on Naqel itself, once it runs, and the page shows what changed; what fails stays as it was
    private static void Run(Func<Task>? act)
    {
        if (act != null)
        {
            _ = act().ContinueWith(static _ => { }, TaskScheduler.Default);
        }
    }

    private void ShowWindow()
    {
        if (_window == null)
        {
            return;
        }
        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }
        _window.Activate();
    }

    // Stops Naqel before the app ends, so the jobs keep where they are for the next start; it ends also when that fails
    private async Task QuitAsync()
    {
        if (_quitting)
        {
            return;
        }
        _quitting = true;
        _window?.Hide();
        await Stopping.AllAsync(Stopping.Patience,
            () => _dropped?.DisposeAsync() ?? default,
            () => _followed?.DisposeAsync() ?? default,
            () => _server?.DisposeAsync() ?? default,
            () =>
            {
                (_keys as IDisposable)?.Dispose();
                return default;
            },
            () => _naqel?.DisposeAsync() ?? default,
            () => _serverFiles?.DisposeAsync() ?? default).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() => _desktop?.Shutdown());
    }

    // The icon notifications show, as a file the system can read
    private static string SaveIcon(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, "naqel-icon.png");
        using var icon = AppIcon.Render(128);
        icon.Save(path, PngBitmapEncoderOptions.Default);
        return path;
    }
}
