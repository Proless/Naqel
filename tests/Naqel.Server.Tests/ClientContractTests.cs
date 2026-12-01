using Naqel.Application;
using Naqel.Application.Tests;
using Naqel.Client;
using Microsoft.Extensions.DependencyInjection;
using Naqel.Contracts;
using Naqel.Server.Access;

namespace Naqel.Server.Tests;

/// <summary>
/// The app's contract tests through <see cref="NaqelClient"/>, on a server running Naqel with the tests' options:
/// every operation, its errors and the events behave over the API as they do in-process.
/// </summary>
public class ClientContractTests : NaqelContractTests
{
    private readonly Dictionary<INaqel, ServerFactory> _servers = [];

    /// <summary>The server's password, or <c>null</c> for an open server.</summary>
    protected virtual string? Password => null;

    protected override Task<INaqel> StartNaqelAsync(NaqelAppOptions options)
    {
        var server = new ServerFactory(options) { Password = Password };
        var test = server.Server;
        // With a password, the client uses an API key, as the desktop app does
        var key = Password == null ? null : server.Services.GetRequiredService<ServerAccess>().CreateKey("contract tests").Key;
        var client = new NaqelClient(test.BaseAddress, new NaqelClientOptions { CreateHandler = test.CreateHandler, ApiKey = key });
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

/// <summary>
/// The contract tests again, on a server with a password, through a client with one of its API keys: every
/// operation and the events work with a key as without a password.
/// </summary>
public sealed class ProtectedClientContractTests : ClientContractTests
{
    protected override string? Password => "contract-password";
}
