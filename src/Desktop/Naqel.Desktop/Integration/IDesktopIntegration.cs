namespace Naqel.Desktop.Integration;

/// <summary>
/// What the desktop app does with the system it runs on, which only it knows how to do: starting with the system,
/// and opening magnet links and torrent files. The web UI switches them through the bridge.
/// </summary>
internal interface IDesktopIntegration
{
    /// <summary>Whether Naqel can start with the system on this one.</summary>
    bool CanStartWithSystem { get; }

    /// <summary>Whether Naqel starts with the system, in the tray.</summary>
    bool StartsWithSystem { get; }

    /// <summary>Makes Naqel start with the system, or not.</summary>
    void SetStartsWithSystem(bool start);

    /// <summary>Whether Naqel can register for magnet links and torrent files on this system.</summary>
    bool CanOpenTorrents { get; }

    /// <summary>Whether magnet links and torrent files open with Naqel.</summary>
    bool OpensTorrents { get; }

    /// <summary>Makes magnet links and torrent files open with Naqel, or not.</summary>
    void SetOpensTorrents(bool open);
}
