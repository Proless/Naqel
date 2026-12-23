namespace Naqel.Plugin.YtDlp;

/// <summary>
/// The browsers on the computer Naqel runs on, whose cookies yt-dlp can read, so a site they're signed in to needs no
/// export: those of the user the desktop app runs as, and none on most servers.
/// </summary>
/// <param name="folders">Where each browser keeps its profiles, by yt-dlp's name for it</param>
public sealed class Browsers(IReadOnlyDictionary<string, IReadOnlyList<string>> folders)
{
    /// <summary>The browsers' names to show, by yt-dlp's names for them.</summary>
    public static IReadOnlyDictionary<string, string> Titles { get; } = new Dictionary<string, string>
    {
        ["firefox"] = "Firefox",
        ["chrome"] = "Chrome",
        ["chromium"] = "Chromium",
        ["brave"] = "Brave",
        ["edge"] = "Edge",
        ["opera"] = "Opera",
        ["vivaldi"] = "Vivaldi"
    };

    /// <summary>This computer's, where yt-dlp looks for them.</summary>
    public static Browsers OfThisComputer => new(OperatingSystem.IsWindows() ? OnWindows() : OnLinux());

    /// <summary>Those that are here, by yt-dlp's names for them.</summary>
    public IReadOnlyList<string> Here => [.. Titles.Keys.Where(browser => folders.TryGetValue(browser, out var places) && places.Any(Directory.Exists))];

    // Only Firefox: on Windows the others encrypt their cookies for themselves alone, which yt-dlp can't read
    private static Dictionary<string, IReadOnlyList<string>> OnWindows()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new()
        {
            ["firefox"] =
            [
                Path.Combine(roaming, "Mozilla", "Firefox", "Profiles"),
                Path.Combine(local, "Packages", "Mozilla.Firefox_n80bbvh6b1yt2", "LocalCache", "Roaming", "Mozilla", "Firefox", "Profiles")
            ]
        };
    }

    private static Dictionary<string, IReadOnlyList<string>> OnLinux()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } set ? set : Path.Combine(home, ".config");
        return new()
        {
            ["firefox"] =
            [
                Path.Combine(config, "mozilla", "firefox"), Path.Combine(home, ".mozilla", "firefox"),
                Path.Combine(home, ".var", "app", "org.mozilla.firefox", "config", "mozilla", "firefox"),
                Path.Combine(home, ".var", "app", "org.mozilla.firefox", ".mozilla", "firefox"),
                Path.Combine(home, "snap", "firefox", "common", ".mozilla", "firefox")
            ],
            ["chrome"] = [Path.Combine(config, "google-chrome")],
            ["chromium"] = [Path.Combine(config, "chromium")],
            ["brave"] = [Path.Combine(config, "BraveSoftware", "Brave-Browser")],
            ["edge"] = [Path.Combine(config, "microsoft-edge")],
            ["opera"] = [Path.Combine(config, "opera")],
            ["vivaldi"] = [Path.Combine(config, "vivaldi")]
        };
    }
}
