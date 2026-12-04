using Naqel.Desktop.Integration;

namespace Naqel.Desktop.Host;

/// <summary>
/// What the page may ask of the app, through the window's folder picker and the system's integration.
/// </summary>
internal sealed class BridgeHost(WindowServices window, IDesktopIntegration? integration) : IBridgeHost
{
    public IDesktopIntegration? Integration => integration;

    public Task<string?> PickFolderAsync(string title) => window.PickFolderAsync(title);
}
