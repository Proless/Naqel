using System.ComponentModel;
using System.Diagnostics;

namespace Naqel.Desktop.Integration;

/// <summary>
/// The system's own notifications, which reach the user while Naqel's window is hidden or behind others.
/// </summary>
internal interface ISystemNotifier
{
    /// <summary>Shows a notification, or returns <c>false</c> when the system can't.</summary>
    bool TryShow(string title, string message);
}

internal static class SystemNotifier
{
    /// <summary>The notifier for the system Naqel runs on, or <c>null</c> where it has none.</summary>
    public static ISystemNotifier? Create(string iconPath)
    {
#if WINDOWS
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
        {
            return WindowsToastNotifier.Create(iconPath);
        }
#endif
        if (OperatingSystem.IsMacOS())
        {
            return new CommandNotifier("osascript", (title, message) =>
                ["-e", $"display notification {AppleScriptString(message)} with title {AppleScriptString(title)}"]);
        }
        if (OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD())
        {
            return new CommandNotifier("notify-send", (title, message) => ["--app-name=Naqel", $"--icon={iconPath}", title, message]);
        }
        return null;
    }

    // An AppleScript string literal: quoted, with its backslashes and quotes escaped
    internal static string AppleScriptString(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}

/// <summary>
/// A notification through a command the system has, such as notify-send. The arguments go to the program as they
/// are, never through a shell. Once the command turns out to be missing, it isn't tried again.
/// </summary>
internal sealed class CommandNotifier(string program, Func<string, string, IReadOnlyList<string>> arguments) : ISystemNotifier
{
    private volatile bool _missing;

    public bool TryShow(string title, string message)
    {
        if (_missing)
        {
            return false;
        }
        var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments(title, message))
        {
            start.ArgumentList.Add(argument);
        }
        try
        {
            using var process = Process.Start(start);
            return process != null;
        }
        catch (Win32Exception)
        {
            _missing = true;
            return false;
        }
    }
}
