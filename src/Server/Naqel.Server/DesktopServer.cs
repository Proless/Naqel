using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Naqel.Application;
using Naqel.Contracts;
using Naqel.Server.Access;

namespace Naqel.Server;

/// <summary>
/// The server's API and events, and the web UI, as the desktop app serves them to its window (ADR-0018): on the
/// loopback address, at a port the system picks, with only <c>127.0.0.1</c> taken as the host, and only for whoever
/// opens a sign-in link the app hands out. Local files are the app's to allow, as its Naqel does.
/// </summary>
public sealed class DesktopServer : IAsyncDisposable
{
    private readonly WebApplication _web;
    private readonly DesktopAccess _access;

    private DesktopServer(WebApplication web, DesktopAccess access, Uri address)
    {
        _web = web;
        _access = access;
        Address = address;
    }

    /// <summary>Where it's served, such as <c>http://127.0.0.1:52817/</c>.</summary>
    public Uri Address { get; }

    /// <summary>
    /// Starts serving Naqel as the app runs it; stopping it leaves Naqel running, as it's the app's.
    /// </summary>
    /// <param name="naqel">Naqel, as the app runs it</param>
    /// <param name="options">What it was started with</param>
    /// <param name="webRoot">The folder with the web UI's files</param>
    /// <param name="cancellationToken">Stops starting</param>
    public static async Task<DesktopServer> StartAsync(INaqel naqel, NaqelAppOptions options, string webRoot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(naqel);
        ArgumentNullException.ThrowIfNull(options);
        var access = new DesktopAccess(options.TimeProvider);
        var web = NaqelServer.CreateForDesktop(naqel, options, webRoot, access);
        await web.StartAsync(cancellationToken).ConfigureAwait(false);
        var address = web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        // Kestrel says 127.0.0.1, the only host it takes
        return new DesktopServer(web, access, new Uri(address.TrimEnd('/') + "/"));
    }

    /// <summary>
    /// A link that signs the window in once, within a minute, and goes on to the web UI; each call makes a new one.
    /// </summary>
    public Uri NewSignInAddress() => new(Address, $"api/{NaqelServer.ApiVersion}/auth/desktop?token={_access.NewToken()}");

    /// <summary>Stops serving; Naqel goes on.</summary>
    public async ValueTask DisposeAsync()
    {
        await _web.StopAsync().ConfigureAwait(false);
        await _web.DisposeAsync().ConfigureAwait(false);
    }
}
