using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using Naqel.Application;
using Naqel.Desktop.Integration;
using Naqel.Presentation;
using Naqel.Server;

namespace Naqel.Desktop;

/// <summary>
/// The app: starts Naqel on its data folder, shows the window, and keeps a tray icon, so closing the window hides it
/// while the jobs go on. Links another start of Naqel hands over open in the window.
/// </summary>
// Avalonia never disposes the application; QuitAsync stops what it holds before the app ends
#pragma warning disable CA1001
internal sealed partial class App : Avalonia.Application
#pragma warning restore CA1001
{
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private MainWindow? _window;
    private NaqelApp? _naqel;
    private DesktopServer? _server;
    private MainViewModel? _main;
    private bool _quitting;

    /// <summary>What <see cref="Program"/> started the app with; the tests leave it unset.</summary>
    public static AppStartup? Startup { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // The tests run the views without a desktop; only the real app starts Naqel
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Startup is { } startup)
        {
            _desktop = desktop;
            _window = new MainWindow();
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
                _window!.ShowProblem($"Naqel is already running on {command.DataDirectory}, but didn't answer.");
                return;
            }
            // Opening the database and loading the plugins happen off the UI thread, so the window stays responsive
            var options = new NaqelAppOptions { DataDirectory = command.DataDirectory };
            _naqel = await Task.Run(() => NaqelApp.StartAsync(options)).ConfigureAwait(true);
            // Naqel's API, events and web UI on the loopback address, for the window to show (ADR-0018)
            _server = await DesktopServer.StartAsync(_naqel, options, Path.Combine(AppContext.BaseDirectory, "wwwroot")).ConfigureAwait(true);
            var notifier = SystemNotifier.Create(SaveIcon(command.DataDirectory));
            var integration = SystemIntegration.Create(Launch.Current(command.DataArguments));
            _main = new MainViewModel(_naqel, new DesktopServices(_window!, notifier), integration);
            _window!.DataContext = _main;
            await _main.StartAsync().ConfigureAwait(true);
            if (command.Links.Count > 0)
            {
                _main.AddLinks(command.Links);
            }
            // Another start of Naqel shows the window, with the links it was given
            instance.OnLinks(links => Dispatcher.UIThread.Post(() =>
            {
                ShowWindow();
                if (links.Count > 0)
                {
                    _main?.AddLinks(links);
                }
            }));
        }
#pragma warning disable CA1031 // Whatever stops Naqel from starting, the window says what it was
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _window!.ShowProblem($"Naqel couldn't start: {ex.Message}");
        }
    }

    private void AddTrayIcon()
    {
        var show = new NativeMenuItem("Show Naqel");
        show.Click += (_, _) => ShowWindow();
        var pauseAll = new NativeMenuItem("Pause all");
        pauseAll.Click += (_, _) => Run(_main?.Jobs.PauseAllCommand);
        var resumeAll = new NativeMenuItem("Resume all");
        resumeAll.Click += (_, _) => Run(_main?.Jobs.ResumeAllCommand);
        var quit = new NativeMenuItem("Quit");
        quit.Click += (_, _) => _ = QuitAsync();

        var tray = new TrayIcon
        {
            Icon = AppIcon.Create(),
            ToolTipText = "Naqel",
            Menu = [show, pauseAll, resumeAll, new NativeMenuItemSeparator(), quit]
        };
        tray.Clicked += (_, _) => ShowWindow();
        TrayIcon.SetIcons(this, [tray]);
    }

    // A tray item runs its command as a button would: only when it can, with its errors shown in the window
    private static void Run(System.Windows.Input.ICommand? command)
    {
        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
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

    // Stops Naqel before the app ends, so the jobs keep where they are for the next start
    private async Task QuitAsync()
    {
        _quitting = true;
        _window?.Hide();
        if (_main != null)
        {
            await _main.DisposeAsync().ConfigureAwait(true);
        }
        if (_server != null)
        {
            await _server.DisposeAsync().ConfigureAwait(true);
        }
        if (_naqel != null)
        {
            await _naqel.DisposeAsync().ConfigureAwait(true);
        }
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
