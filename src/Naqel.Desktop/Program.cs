using Avalonia;
using Avalonia.Controls;

namespace Naqel.Desktop;

/// <summary>
/// Starts the desktop app:
///   Naqel [&lt;link&gt; ...] [--data &lt;folder&gt;]
/// Links on the command line open in the window for adding links. The data folder defaults to Naqel's folder in the
/// user's local application data.
/// </summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);

    // Also what the designer and the tests use
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}

/// <summary>
/// What the command line asks for: where the data folder is, and links to add.
/// </summary>
internal sealed record CommandLine(string DataDirectory, IReadOnlyList<string> Links)
{
    public static string DefaultDataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Naqel");

    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        var data = DefaultDataDirectory;
        var links = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--data" && i + 1 < args.Count)
            {
                data = Path.GetFullPath(args[++i]);
            }
            else
            {
                links.Add(args[i]);
            }
        }
        return new CommandLine(data, links);
    }
}
