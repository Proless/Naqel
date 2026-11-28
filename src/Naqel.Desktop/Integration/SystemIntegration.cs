using Naqel.Presentation;

namespace Naqel.Desktop.Integration;

/// <summary>
/// The desktop's own options, done the way the system Naqel runs on does them.
/// </summary>
internal sealed class SystemIntegration(IAutostart? autostart, ITorrentRegistration? torrents) : IDesktopIntegration
{
    public bool CanStartWithSystem => autostart != null;

    public bool StartsWithSystem => autostart?.IsOn == true;

    public void SetStartsWithSystem(bool start) => (autostart ?? throw new InvalidOperationException("Naqel can't start with this system")).Set(start);

    // macOS opens links and files with an app by its bundle, so that comes with packaging Naqel as one
    public bool CanOpenTorrents => torrents != null;

    public bool OpensTorrents => torrents?.IsOn == true;

    public void SetOpensTorrents(bool open) => (torrents ?? throw new InvalidOperationException("Naqel can't register for torrents on this system")).Set(open);

    /// <summary>
    /// The integration for this system, starting this Naqel as <paramref name="launch"/> says.
    /// </summary>
    public static SystemIntegration Create(Launch launch)
    {
        if (OperatingSystem.IsWindows())
        {
            return new SystemIntegration(new WindowsAutostart(launch), new WindowsTorrentRegistration(launch));
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS())
        {
            return new SystemIntegration(new MacAutostart(launch, home), torrents: null);
        }
        var config = XdgFolder("XDG_CONFIG_HOME", Path.Combine(home, ".config"));
        var data = XdgFolder("XDG_DATA_HOME", Path.Combine(home, ".local", "share"));
        return new SystemIntegration(new LinuxAutostart(launch, config), new LinuxTorrentRegistration(launch, data, config));
    }

    private static string XdgFolder(string variable, string fallback) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } folder && Path.IsPathFullyQualified(folder) ? folder : fallback;
}
