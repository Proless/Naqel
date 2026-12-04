using Avalonia;
using Avalonia.Controls;
using Naqel.Desktop.Integration;
using ReactiveUI.Avalonia.Reactive;

namespace Naqel.Desktop;

/// <summary>
/// Starts the desktop app:
///   Naqel [&lt;link&gt; ...] [--data &lt;folder&gt;] [--minimized] [--classic]
/// Links on the command line open in the window for adding links. The data folder defaults to Naqel's folder in the
/// user's local application data. With --minimized, as when Naqel starts with the system, only the tray icon shows.
/// The window shows the web UI; with --classic, the Avalonia UI it had before, until that goes (phase 7d).
/// When Naqel already runs on the data folder, it gets the links and shows its window, and this start ends.
/// </summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var command = CommandLine.Parse(args);
        using var instance = SingleInstance.TryStart(command.DataDirectory);
        if (instance == null && SingleInstance.HandOverAsync(command.DataDirectory, command.Links, TimeSpan.FromSeconds(5)).GetAwaiter().GetResult())
        {
            return 0;
        }
        App.Startup = new AppStartup(command, instance);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    // Also what the designer and the tests use
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().UseReactiveUI(_ => { }).LogToTrace();
}

/// <summary>
/// What the app starts with: the command line, and the single instance it is, or <c>null</c> when another Naqel runs
/// on its data folder and didn't take its links.
/// </summary>
internal sealed record AppStartup(CommandLine Command, SingleInstance? Instance);

/// <summary>
/// What the command line asks for: where the data folder is, links to add, and whether to start in the tray.
/// </summary>
internal sealed record CommandLine(string DataDirectory, IReadOnlyList<string> Links, bool Minimized = false, bool Classic = false)
{
    public const string MinimizedOption = "--minimized";

    public const string ClassicOption = "--classic";

    public static string DefaultDataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Naqel");

    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        var data = DefaultDataDirectory;
        var links = new List<string>();
        var minimized = false;
        var classic = false;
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
            else if (args[i] == ClassicOption)
            {
                classic = true;
            }
            else
            {
                links.Add(args[i]);
            }
        }
        return new CommandLine(data, links, minimized, classic);
    }

    /// <summary>
    /// The arguments that start Naqel on the same data folder, such as from the system at sign-in.
    /// </summary>
    public IReadOnlyList<string> DataArguments =>
        string.Equals(Path.TrimEndingDirectorySeparator(DataDirectory), Path.TrimEndingDirectorySeparator(DefaultDataDirectory), StringComparison.OrdinalIgnoreCase)
            ? []
            : ["--data", DataDirectory];
}
