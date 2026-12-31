using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace Naqel.Desktop.Integration;

/// <summary>
/// Opening magnet links and torrent files with Naqel. The system then starts Naqel with the link or the file, and a
/// Naqel that runs already gets it from that start.
/// </summary>
internal interface ITorrentRegistration
{
    bool IsOn { get; }

    void Set(bool on);
}

/// <summary>
/// On Windows, the user's own classes: the magnet: protocol, and a program id for .torrent files. A choice the user
/// made in Windows' settings for either still wins, so Windows may ask which app to use.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsTorrentRegistration(Launch launch, string classesKey = WindowsTorrentRegistration.ClassesKey) : ITorrentRegistration
{
    public const string ClassesKey = @"Software\Classes";
    private const string ProgId = "Naqel.Torrent";

    private string Command => launch.WindowsCommand("\"%1\"");

    public bool IsOn
    {
        get
        {
            using var magnet = Registry.CurrentUser.OpenSubKey($@"{classesKey}\magnet\shell\open\command");
            using var torrent = Registry.CurrentUser.OpenSubKey($@"{classesKey}\.torrent");
            return magnet?.GetValue(null) as string == Command && torrent?.GetValue(null) as string == ProgId;
        }
    }

    public void Set(bool on)
    {
        using var classes = Registry.CurrentUser.CreateSubKey(classesKey) ?? throw new SecurityException($"The key {classesKey} can't be opened");
        if (on)
        {
            using (var magnet = classes.CreateSubKey("magnet"))
            {
                magnet.SetValue(null, "URL:Magnet link");
                magnet.SetValue("URL Protocol", "");
                magnet.CreateSubKey("DefaultIcon").SetValue(null, $"\"{launch.Program}\",0");
                magnet.CreateSubKey(@"shell\open\command").SetValue(null, Command);
            }
            using (var progId = classes.CreateSubKey(ProgId))
            {
                progId.SetValue(null, "Torrent file");
                progId.CreateSubKey("DefaultIcon").SetValue(null, $"\"{launch.Program}\",0");
                progId.CreateSubKey(@"shell\open\command").SetValue(null, Command);
            }
            using (var torrent = classes.CreateSubKey(".torrent"))
            {
                torrent.SetValue(null, ProgId);
                torrent.CreateSubKey("OpenWithProgids").SetValue(ProgId, "");
            }
        }
        else
        {
            // Only Naqel's own: a magnet handler of another app stays
            string? magnetCommand;
            using (var command = classes.OpenSubKey(@"magnet\shell\open\command"))
            {
                magnetCommand = command?.GetValue(null) as string;
            }
            if (magnetCommand == Command)
            {
                classes.DeleteSubKeyTree("magnet", throwOnMissingSubKey: false);
            }
            classes.DeleteSubKeyTree(ProgId, throwOnMissingSubKey: false);
            using var torrent = classes.OpenSubKey(".torrent", writable: true);
            if (torrent != null)
            {
                if (torrent.GetValue(null) as string == ProgId)
                {
                    torrent.DeleteValue("", throwOnMissingValue: false);
                }
                torrent.OpenSubKey("OpenWithProgids", writable: true)?.DeleteValue(ProgId, throwOnMissingValue: false);
            }
        }
        // Explorer and the shell read associations again
        if (classesKey == ClassesKey)
        {
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }
    }

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}

/// <summary>
/// On Linux, a desktop entry for Naqel in the user's applications that handles magnet links and torrent files, and
/// Naqel as the default for both in the user's mimeapps.list.
/// </summary>
internal sealed class LinuxTorrentRegistration(Launch launch, string dataHome, string configHome) : ITorrentRegistration
{
    private const string Entry = "naqel.desktop";
    private const string DefaultsSection = "[Default Applications]";
    private static readonly string[] Types = ["x-scheme-handler/magnet", "application/x-bittorrent"];

    private string EntryFile => Path.Combine(dataHome, "applications", Entry);

    private string Defaults => Path.Combine(configHome, "mimeapps.list");

    private string Content => string.Join('\n',
        "[Desktop Entry]",
        "Type=Application",
        "Name=Naqel",
        "Comment=Transfers between links, servers and storage",
        $"Exec={launch.DesktopExec("%u")}",
        "Terminal=false",
        "Categories=Network;FileTransfer;",
        $"MimeType={string.Join(';', Types)};",
        "");

    public bool IsOn =>
        File.Exists(EntryFile) && File.ReadAllText(EntryFile) == Content
        && Types.All(type => ReadDefaults().Contains($"{type}={Entry}"));

    public void Set(bool on)
    {
        if (on)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(EntryFile)!);
            File.WriteAllText(EntryFile, Content);
        }
        else if (File.Exists(EntryFile))
        {
            File.Delete(EntryFile);
        }
        WriteDefaults(on);
    }

    private List<string> ReadDefaults() => File.Exists(Defaults) ? [.. File.ReadAllLines(Defaults)] : [];

    // Naqel's lines under [Default Applications] are set or taken out; the rest of the file stays as it was
    private void WriteDefaults(bool on)
    {
        var lines = ReadDefaults();
        lines.RemoveAll(line => Types.Any(type => line == $"{type}={Entry}"));
        if (on)
        {
            var section = lines.IndexOf(DefaultsSection);
            if (section < 0)
            {
                if (lines.Count > 0 && lines[^1].Length > 0)
                {
                    lines.Add("");
                }
                lines.Add(DefaultsSection);
                section = lines.Count - 1;
            }
            var end = lines.FindIndex(section + 1, line => line.StartsWith('['));
            end = end < 0 ? lines.Count : end;
            // Another app's default for these types is replaced, since the user asked for Naqel
            for (var i = end - 1; i > section; i--)
            {
                if (Types.Any(type => lines[i].StartsWith(type + "=", StringComparison.Ordinal)))
                {
                    lines.RemoveAt(i);
                }
            }
            lines.InsertRange(section + 1, Types.Select(type => $"{type}={Entry}"));
        }
        if (on || File.Exists(Defaults))
        {
            Directory.CreateDirectory(configHome);
            File.WriteAllText(Defaults, string.Join('\n', lines) + "\n");
        }
    }
}
