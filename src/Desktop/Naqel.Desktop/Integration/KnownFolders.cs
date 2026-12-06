using System.Runtime.InteropServices;

namespace Naqel.Desktop.Integration;

/// <summary>
/// The user's folders as the system names them.
/// </summary>
internal static partial class KnownFolders
{
    // FOLDERID_Downloads
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>
    /// The user's Downloads folder: Windows' known folder, which the user may have moved, and on Linux the one
    /// <c>XDG_DOWNLOAD_DIR</c> names in <c>user-dirs.dirs</c>, or <c>~/Downloads</c>.
    /// </summary>
    public static string Downloads()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            return WindowsDownloads() ?? Path.Combine(home, "Downloads");
        }
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } set && Path.IsPathFullyQualified(set)
            ? set
            : Path.Combine(home, ".config");
        return XdgDownloads(Path.Combine(config, "user-dirs.dirs"), home) ?? Path.Combine(home, "Downloads");
    }

    /// <summary>
    /// The folder <c>XDG_DOWNLOAD_DIR</c> names in a <c>user-dirs.dirs</c> file, such as <c>"$HOME/Downloads"</c>, or
    /// <c>null</c> when it doesn't name one, or names the home folder itself, which means there's none.
    /// </summary>
    public static string? XdgDownloads(string userDirs, string home)
    {
        if (!File.Exists(userDirs))
        {
            return null;
        }
        foreach (var line in File.ReadLines(userDirs))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("XDG_DOWNLOAD_DIR=", StringComparison.Ordinal))
            {
                continue;
            }
            var value = trimmed["XDG_DOWNLOAD_DIR=".Length..].Trim('"');
            var path = value.StartsWith("$HOME", StringComparison.Ordinal) ? home + value["$HOME".Length..] : value;
            return Path.IsPathFullyQualified(path) && Path.TrimEndingDirectorySeparator(path) != Path.TrimEndingDirectorySeparator(home) ? path : null;
        }
        return null;
    }

    private static string? WindowsDownloads()
    {
        if (SHGetKnownFolderPath(DownloadsId, 0, IntPtr.Zero, out var pointer) != 0)
        {
            return null;
        }
        try
        {
            return Marshal.PtrToStringUni(pointer);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid id, uint flags, IntPtr token, out IntPtr path);
}
