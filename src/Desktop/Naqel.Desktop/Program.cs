using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Naqel.Application;
using Naqel.Desktop.Integration;

namespace Naqel.Desktop;

/// <summary>
/// Starts the desktop app:
///   Naqel [&lt;link&gt; ...] [--data &lt;folder&gt;] [--minimized]
/// Links on the command line open in the window for adding links. The data folder defaults to Naqel's folder in the
/// user's local application data. With --minimized, as when Naqel starts with the system, only the tray icon shows.
/// The window shows the web UI, the same as the server's.
/// When Naqel already runs on the data folder, it gets the links and shows its window, and this start ends.
/// </summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var command = CommandLine.Parse(args);
        var instance = SingleInstance.TryStart(command.DataDirectory);
        if (instance == null && SingleInstance.HandOverAsync(command.DataDirectory, command.Links, TimeSpan.FromSeconds(5)).GetAwaiter().GetResult())
        {
            return 0;
        }
        NaqelApp.SurvivePluginCrashes();
        App.Startup = new AppStartup(command, instance);
        int ended;
        try
        {
            ended = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
        }
        finally
        {
            // The next start needs the data folder
            instance?.Dispose();
        }
        if (App.Restarts)
        {
            var launch = Launch.Current(command.DataArguments);
            Process.Start(new ProcessStartInfo(launch.Program, launch.Arguments))?.Dispose();
        }
        return ended;
    }

    // Also what the designer and the tests use
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}

/// <summary>
/// What the app starts with: the command line, and the single instance it is, or <c>null</c> when another Naqel runs
/// on its data folder and didn't take its links.
/// </summary>
internal sealed record AppStartup(CommandLine Command, SingleInstance? Instance);

/// <summary>
/// What the command line asks for: where the data folder is, links to add, and whether to start in the tray.
/// </summary>
internal sealed record CommandLine(string DataDirectory, IReadOnlyList<string> Links, bool Minimized = false)
{
    public const string MinimizedOption = "--minimized";

    public static string DefaultDataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Naqel");

    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        var data = DefaultDataDirectory;
        var links = new List<string>();
        var minimized = false;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--data" && i + 1 < args.Count)
            {
                data = Path.GetFullPath(args[++i]);
            }
            else if (args[i] == MinimizedOption)
            {
                minimized = true;
            }
            else
            {
                links.Add(args[i]);
            }
        }
        return new CommandLine(data, links, minimized);
    }

    /// <summary>
    /// The arguments that start Naqel on the same data folder, such as from the system at sign-in.
    /// </summary>
    public IReadOnlyList<string> DataArguments =>
        string.Equals(Path.TrimEndingDirectorySeparator(DataDirectory), Path.TrimEndingDirectorySeparator(DefaultDataDirectory), StringComparison.OrdinalIgnoreCase)
            ? []
            : ["--data", DataDirectory];
}
