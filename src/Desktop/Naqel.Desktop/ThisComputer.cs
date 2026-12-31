using Naqel.Application;
using Naqel.Contracts;
using Naqel.Desktop.Connections;
using Naqel.Desktop.Host;
using Naqel.Desktop.Integration;
using Naqel.Plugins;
using Naqel.Server;

namespace Naqel.Desktop;

/// <summary>
/// This computer's own Naqel: its transfers and plugins on the app's data folder, and its API, events and web UI on the loopback
/// address, for the window to show.
/// </summary>
internal sealed class ThisComputer : IAsyncDisposable
{
    private readonly NaqelApp _naqel;
    private readonly DesktopServer _server;

    private ThisComputer(NaqelApp naqel, DesktopServer server)
    {
        _naqel = naqel;
        _server = server;
    }

    /// <summary>The Naqel itself.</summary>
    public INaqel Naqel => _naqel;

    /// <summary>Where its page is, and a new link that signs the window in to it.</summary>
    public (Uri Address, Func<Uri> SignIn) Page => (_server.Address, _server.NewSignInAddress);

    /// <summary>Starts it: its transfers go on at once.</summary>
    /// <param name="dataDirectory">Its data folder</param>
    /// <param name="serverFiles">The files of the servers, which it transfers once the app has their keys</param>
    /// <param name="webRoot">The folder with the web UI's files</param>
    /// <param name="cancellationToken">Stops starting</param>
    public static async Task<ThisComputer> StartAsync(string dataDirectory, ServerFiles serverFiles, string webRoot, CancellationToken cancellationToken = default)
    {
        // The user's Downloads folder is the first location
        var options = new NaqelAppOptions
        {
            DataDirectory = dataDirectory,
            DefaultLocation = KnownFolders.Downloads(),
            DefaultLocationName = "downloads",
            IncludedPlugins = NaqelAppOptions.IncludedPluginsBesideApp,
            BuiltIns = { new BuiltInPlugin("servers", registry => registry.AddResolver(new TransferResolver { Sources = serverFiles, Role = ResolverRole.Protocol })) }
        };
        var naqel = await NaqelApp.StartAsync(options, cancellationToken).ConfigureAwait(false);
        try
        {
            return new ThisComputer(naqel, await DesktopServer.StartAsync(naqel, options, webRoot, cancellationToken).ConfigureAwait(false));
        }
        catch
        {
            await naqel.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Stops serving its page; its transfers go on until it's disposed.</summary>
    public ValueTask StopServingAsync() => _server.DisposeAsync();

    /// <summary>Stops its transfers, which keep where they are for the next start.</summary>
    public ValueTask DisposeAsync() => _naqel.DisposeAsync();
}
