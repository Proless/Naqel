using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Naqel.Application;
using Naqel.Presentation;

namespace Naqel.Desktop;

/// <summary>
/// The app: starts Naqel on its data folder, shows the window, and keeps a tray icon, so closing the window hides it
/// while the jobs go on.
/// </summary>
// Avalonia never disposes the application; QuitAsync stops what it holds before the app ends
#pragma warning disable CA1001
internal sealed partial class App : Avalonia.Application
#pragma warning restore CA1001
{
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private MainWindow? _window;
    private NaqelApp? _naqel;
    private MainViewModel? _main;
    private DataLock? _lock;
    private bool _quitting;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // The tests run the views without a desktop; only the real app starts Naqel
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            var command = CommandLine.Parse(desktop.Args ?? []);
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
            _window.Show();
            _ = StartAsync(command);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartAsync(CommandLine command)
    {
        try
        {
            _lock = DataLock.TryTake(command.DataDirectory);
            if (_lock == null)
            {
                _window!.ShowProblem($"Naqel is already running on {command.DataDirectory}.");
                return;
            }
            // Opening the database and loading the plugins happen off the UI thread, so the window stays responsive
            _naqel = await Task.Run(() => NaqelApp.StartAsync(new NaqelAppOptions { DataDirectory = command.DataDirectory })).ConfigureAwait(true);
            _main = new MainViewModel(_naqel, new DesktopServices(_window!));
            _window!.DataContext = _main;
            await _main.StartAsync().ConfigureAwait(true);
            if (command.Links.Count > 0)
            {
                _main.AddLinks(command.Links);
            }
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
        pauseAll.Click += (_, _) => _main?.Jobs.PauseAllCommand.Execute(null);
        var resumeAll = new NativeMenuItem("Resume all");
        resumeAll.Click += (_, _) => _main?.Jobs.ResumeAllCommand.Execute(null);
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
        if (_naqel != null)
        {
            await _naqel.DisposeAsync().ConfigureAwait(true);
        }
        _lock?.Dispose();
        Dispatcher.UIThread.Post(() => _desktop?.Shutdown());
    }
}
