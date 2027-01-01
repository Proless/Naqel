using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Naqel.Desktop.Tests;

/// <summary>
/// Naqel Servers in the tests' process, as they run in production, each on a data folder of its own in a temporary
/// folder, with a password or without; all stopped and deleted with this.
/// </summary>
internal sealed class TestServers : IAsyncDisposable
{
    private readonly List<WebApplicationFactory<global::Program>> _servers = [];

    public string Temp { get; } = Path.Combine(Path.GetTempPath(), "NaqelDesktopServerTests", Guid.NewGuid().ToString("N"));

    /// <summary>The desktop app's data folder, beside the servers'.</summary>
    public string Desktop => Path.Combine(Temp, "desktop");

    /// <summary>The one started first.</summary>
    public WebApplicationFactory<global::Program> First => _servers[0];

    public WebApplicationFactory<global::Program> Start(string? password)
    {
        var data = Path.Combine(Temp, "server-" + _servers.Count);
        var server = new WebApplicationFactory<global::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseWebRoot(Directory.CreateDirectory(data + "-web").FullName);
            builder.UseSetting("Data", data);
            if (password != null)
            {
                builder.UseSetting("Password", password);
            }
        });
        _servers.Add(server);
        _ = server.Server;
        return server;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var server in _servers)
        {
            await server.DisposeAsync();
        }
        try
        {
            Directory.Delete(Temp, recursive: true);
        }
        catch (IOException)
        {
            // SQLite may still be letting go of a server's database
        }
    }
}
