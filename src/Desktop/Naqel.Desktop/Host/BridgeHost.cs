using Naqel.Presentation;

namespace Naqel.Desktop.Host;

/// <summary>
/// What the page may ask of the app, through Avalonia's folder picker and the system's integration.
/// </summary>
internal sealed class BridgeHost(IDesktopServices services, IDesktopIntegration? integration) : IBridgeHost
{
    public IDesktopIntegration? Integration => integration;

    public Task<string?> PickFolderAsync(string title) => services.PickFolderAsync(title);
}
