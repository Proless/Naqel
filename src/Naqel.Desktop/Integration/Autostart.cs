using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace Naqel.Desktop.Integration;

/// <summary>
/// Starting Naqel with the system when the user signs in, in the tray: a value under the user's Run key on Windows,
/// a launch agent on macOS, and an autostart entry on Linux.
/// </summary>
internal interface IAutostart
{
    bool IsOn { get; }

    void Set(bool on);
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsAutostart(Launch launch, string runKey = WindowsAutostart.RunKey) : IAutostart
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Naqel";

    private string Command => launch.WindowsCommand(CommandLine.MinimizedOption);

    public bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(runKey);
            return key?.GetValue(ValueName) as string == Command;
        }
    }

    public void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(runKey) ?? throw new SecurityException($"The key {runKey} can't be opened");
        if (on)
        {
            key.SetValue(ValueName, Command);
        }
        else if (key.GetValue(ValueName) is string current && current == Command)
        {
            // Another Naqel's entry, such as one on another data folder, stays
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}

/// <summary>
/// A launch agent in the user's ~/Library/LaunchAgents, which macOS runs at sign-in.
/// </summary>
internal sealed class MacAutostart(Launch launch, string home) : IAutostart
{
    private string File => Path.Combine(home, "Library", "LaunchAgents", "io.github.proless.naqel.plist");

    private string Content => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>io.github.proless.naqel</string>
            <key>ProgramArguments</key>
            <array>
        {string.Join(Environment.NewLine, new[] { launch.Program }.Concat(launch.Arguments).Append(CommandLine.MinimizedOption).Select(argument => $"        <string>{SecurityElement.Escape(argument)}</string>"))}
            </array>
            <key>RunAtLoad</key>
            <true/>
        </dict>
        </plist>
        """;

    public bool IsOn => System.IO.File.Exists(File) && System.IO.File.ReadAllText(File) == Content;

    public void Set(bool on)
    {
        if (on)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllText(File, Content);
        }
        else if (IsOn)
        {
            System.IO.File.Delete(File);
        }
    }
}

/// <summary>
/// An entry in the user's XDG autostart folder, which Linux desktops run at sign-in.
/// </summary>
internal sealed class LinuxAutostart(Launch launch, string configHome) : IAutostart
{
    private string File => Path.Combine(configHome, "autostart", "naqel.desktop");

    private string Content => string.Join('\n',
        "[Desktop Entry]",
        "Type=Application",
        "Name=Naqel",
        "Comment=Downloads and uploads",
        $"Exec={launch.DesktopExec(CommandLine.MinimizedOption)}",
        "Terminal=false",
        "X-GNOME-Autostart-enabled=true",
        "");

    public bool IsOn => System.IO.File.Exists(File) && System.IO.File.ReadAllText(File) == Content;

    public void Set(bool on)
    {
        if (on)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllText(File, Content);
        }
        else if (IsOn)
        {
            System.IO.File.Delete(File);
        }
    }
}
