using Naqel.Desktop.Integration;

namespace Naqel.Desktop.Host;

/// <summary>
/// What the page may ask of the app, through the window's pickers and the system's integration.
/// </summary>
internal sealed class BridgeHost(WindowServices window, IDesktopIntegration? integration, Action useOnlyServers) : IBridgeHost
{
    public IDesktopIntegration? Integration => integration;

    public void UseOnlyServers() => useOnlyServers();

    public Task<string?> PickFolderAsync(string title) => window.PickFolderAsync(title);

    public Task<IReadOnlyList<string>> PickFilesAsync(string title) => window.PickFilesAsync(title);
}
