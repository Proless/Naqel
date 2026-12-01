using Naqel.Application;
using Naqel.Application.Tests;
using Naqel.Client;
using Naqel.Contracts;

namespace Naqel.Server.Tests;

/// <summary>
/// The app's contract tests through <see cref="NaqelClient"/>, on a server running Naqel with the tests' options:
/// every operation, its errors and the events behave over the API as they do in-process.
/// </summary>
public sealed class ClientContractTests : NaqelContractTests
{
    private readonly Dictionary<INaqel, ServerFactory> _servers = [];

    protected override Task<INaqel> StartNaqelAsync(NaqelAppOptions options)
    {
        var server = new ServerFactory(options);
        var test = server.Server;
        var client = new NaqelClient(test.BaseAddress, new NaqelClientOptions { CreateHandler = test.CreateHandler });
        _servers[client] = server;
        return Task.FromResult<INaqel>(client);
    }

    protected override async ValueTask StopNaqelAsync(INaqel naqel)
    {
        await ((NaqelClient)naqel).DisposeAsync();
        if (_servers.Remove(naqel, out var server))
        {
            await server.DisposeAsync();
        }
    }

    protected override NaqelApp AppOf(INaqel naqel) => _servers[naqel].App;
}
