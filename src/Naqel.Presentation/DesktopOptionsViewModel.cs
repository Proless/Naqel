using System.Reactive.Linq;
using System.Security;
using ReactiveUI.SourceGenerators;

namespace Naqel.Presentation;

/// <summary>
/// What the desktop app does with the system it runs on, which only it knows how to do: starting with the system,
/// and opening magnet links and torrent files.
/// </summary>
public interface IDesktopIntegration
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

/// <summary>
/// The desktop app's own options, which belong to this computer rather than to the Naqel it shows. Each one takes
/// effect as it's switched.
/// </summary>
public sealed partial class DesktopOptionsViewModel : ViewModel
{
    private readonly IDesktopIntegration _integration;
    private bool _applying;

    /// <summary>
    /// The options as the system has them now.
    /// </summary>
    public DesktopOptionsViewModel(IDesktopIntegration integration)
    {
        _integration = integration ?? throw new ArgumentNullException(nameof(integration));
        StartsWithSystem = integration.StartsWithSystem;
        OpensTorrents = integration.OpensTorrents;

        // Switched by the user, from here on, each goes to the system
        this.WhenAnyValue(static x => x.StartsWithSystem).Skip(1)
            .Subscribe(start => Apply(() => _integration.SetStartsWithSystem(start), () => StartsWithSystem = _integration.StartsWithSystem));
        this.WhenAnyValue(static x => x.OpensTorrents).Skip(1)
            .Subscribe(open => Apply(() => _integration.SetOpensTorrents(open), () => OpensTorrents = _integration.OpensTorrents));
    }

    /// <summary>Whether Naqel can start with the system here.</summary>
    public bool CanStartWithSystem => _integration.CanStartWithSystem;

    /// <summary>Whether Naqel can register for magnet links and torrent files here.</summary>
    public bool CanOpenTorrents => _integration.CanOpenTorrents;

    /// <summary>Whether Naqel starts with the system; changing it changes the system's at once.</summary>
    [Reactive]
    public partial bool StartsWithSystem { get; set; }

    /// <summary>Whether magnet links and torrent files open with Naqel; changing it changes the system's at once.</summary>
    [Reactive]
    public partial bool OpensTorrents { get; set; }

    // What the system refused shows as an error, and the switch goes back to what the system has
    private void Apply(Action change, Action reread)
    {
        if (_applying)
        {
            return;
        }
        Error = null;
        _applying = true;
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or InvalidOperationException)
        {
            Error = ex.Message;
        }
        finally
        {
            reread();
            _applying = false;
        }
    }
}
