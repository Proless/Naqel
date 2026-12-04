using Naqel.Client;
using Naqel.Contracts;

namespace Naqel.Desktop.Connections;

/// <summary>Why the app can't add or open a server, in words for the user.</summary>
internal enum ConnectionProblem
{
    /// <summary>The address isn't one, or nothing answers there as a Naqel Server.</summary>
    Unreachable,

    /// <summary>The server has a password, and none was given.</summary>
    NeedsPassword,

    /// <summary>The password, or the key the app kept, isn't the server's.</summary>
    Unauthorized,

    /// <summary>The server's Naqel is too old or too new for this app.</summary>
    Incompatible
}

/// <summary>A server the app couldn't add or open, and why.</summary>
internal sealed class ConnectionException(ConnectionProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public ConnectionProblem Problem { get; } = problem;
}

/// <summary>
/// Adds, opens and forgets the servers the app connects to (ADR-0020): adding one checks it answers as a Naqel Server
/// this app can manage, and for one with a password makes an API key with it, keeping only the key; opening one asks
/// it, with the key, for a link that signs the window in once; forgetting one removes its key there too.
/// </summary>
/// <param name="store">The servers the app keeps</param>
/// <param name="keys">Where their keys are kept</param>
/// <param name="createHandler">Sends the requests, such as a test server's; <c>null</c> for the network</param>
internal sealed class ServerConnector(ConnectionStore store, IKeyStore keys, Func<HttpMessageHandler>? createHandler = null)
{
    /// <summary>The servers, in the order they were added.</summary>
    public IReadOnlyList<ServerConnection> Connections => store.List();

    /// <summary>Where the servers' keys are kept, for the user.</summary>
    public string KeysWhere => keys.Where;

    /// <summary>
    /// Adds a server, after checking it answers as a Naqel Server this app can manage. One with a password needs it,
    /// to make the app's key; the password isn't kept.
    /// </summary>
    /// <exception cref="ConnectionException">Why it can't be added</exception>
    public async Task<ServerConnection> AddAsync(string name, string address, string? password, CancellationToken cancellationToken = default)
    {
        var server = AddressOf(address);
        await using var client = Client(server, null);
        await CheckAsync(client, cancellationToken).ConfigureAwait(false);
        var access = await Guard(() => client.GetAccessAsync(cancellationToken), server).ConfigureAwait(false);
        var connection = new ServerConnection(Guid.NewGuid().ToString("N"), string.IsNullOrWhiteSpace(name) ? server.Host : name.Trim(), server);
        if (access.PasswordSet)
        {
            if (string.IsNullOrEmpty(password))
            {
                throw new ConnectionException(ConnectionProblem.NeedsPassword, $"{connection.Name} has a password: type it, so Naqel can make a key of its own there");
            }
            var key = await Guard(() => NaqelClient.CreateApiKeyAsync(server, password, $"Naqel Desktop on {Environment.MachineName}",
                new NaqelClientOptions { CreateHandler = createHandler }, cancellationToken), server).ConfigureAwait(false);
            connection = connection with { KeyId = key.Id };
            await keys.SetAsync(connection.Id, $"Naqel: {connection.Name}", key.Key, cancellationToken).ConfigureAwait(false);
        }
        store.Save(connection);
        return connection;
    }

    /// <summary>
    /// Makes the app a new key on a server, with its password, such as when the one kept was lost or removed there.
    /// </summary>
    /// <exception cref="ConnectionException">Why it can't</exception>
    public async Task<ServerConnection> RenewKeyAsync(ServerConnection connection, string password, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.IsNullOrEmpty(password))
        {
            throw new ConnectionException(ConnectionProblem.NeedsPassword, $"Type {connection.Name}'s password, so Naqel can make a new key there");
        }
        var key = await Guard(() => NaqelClient.CreateApiKeyAsync(connection.Address, password, $"Naqel Desktop on {Environment.MachineName}",
            new NaqelClientOptions { CreateHandler = createHandler }, cancellationToken), connection.Address).ConfigureAwait(false);
        var renewed = connection with { KeyId = key.Id };
        await keys.SetAsync(renewed.Id, $"Naqel: {renewed.Name}", key.Key, cancellationToken).ConfigureAwait(false);
        store.Save(renewed);
        return renewed;
    }

    /// <summary>Renames a server.</summary>
    public ServerConnection Rename(ServerConnection connection, string name)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var renamed = connection with { Name = string.IsNullOrWhiteSpace(name) ? connection.Address.Host : name.Trim() };
        store.Save(renamed);
        return renamed;
    }

    /// <summary>
    /// A link that signs the window in to the server once and goes on to its web UI, after checking the server can be
    /// managed by this app.
    /// </summary>
    /// <exception cref="ConnectionException">Why it can't be opened</exception>
    public async Task<Uri> OpenAsync(ServerConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var client = await ClientAsync(connection, cancellationToken).ConfigureAwait(false);
        await CheckAsync(client, cancellationToken).ConfigureAwait(false);
        return await Guard(() => client.CreateSignInLinkAsync(cancellationToken), connection.Address).ConfigureAwait(false);
    }

    /// <summary>A client for a server, with its key, for the app's own use, such as its notifications.</summary>
    public async Task<NaqelClient> ClientAsync(ServerConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var key = connection.KeyId == null ? null : await keys.GetAsync(connection.Id, cancellationToken).ConfigureAwait(false);
        return Client(connection.Address, key);
    }

    /// <summary>
    /// Forgets a server: removes the app's key there, if the server can be reached, and here.
    /// </summary>
    public async Task RemoveAsync(ServerConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.KeyId is { } keyId)
        {
            try
            {
                await using var client = await ClientAsync(connection, cancellationToken).ConfigureAwait(false);
                await client.RemoveApiKeyAsync(keyId, cancellationToken).ConfigureAwait(false);
            }
            catch (NaqelException)
            {
                // The server can't be reached, or forgot the key already: it's forgotten here anyway
            }
            await keys.RemoveAsync(connection.Id, cancellationToken).ConfigureAwait(false);
        }
        store.Remove(connection.Id);
    }

    /// <summary>
    /// Why this app can't manage a server, or <c>null</c> when it can: the server must support the contracts' version
    /// the app speaks.
    /// </summary>
    public static string? VersionProblem(NaqelInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (info.ContractVersions.Contains(NaqelContract.Version))
        {
            return null;
        }
        return info.ContractVersions.Count > 0 && info.ContractVersions.Max() < NaqelContract.Version
            ? $"The server runs Naqel {info.Version}, which is too old for this app: update the server"
            : $"The server runs Naqel {info.Version}, which is too new for this app: update Naqel on this computer";
    }

    /// <summary>A server's address as the app keeps it: absolute, http or https, ending with a slash.</summary>
    /// <exception cref="ConnectionException">It isn't such an address</exception>
    public static Uri AddressOf(string address)
    {
        var text = address?.Trim() ?? "";
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "http://" + text;
        }
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0)
        {
            throw new ConnectionException(ConnectionProblem.Unreachable, $"\"{address}\" isn't a server's address, such as http://nas:8080");
        }
        return uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");
    }

    private NaqelClient Client(Uri server, string? key) => new(server, new NaqelClientOptions { CreateHandler = createHandler, ApiKey = key });

    private static async Task CheckAsync(NaqelClient client, CancellationToken cancellationToken)
    {
        var info = await Guard(() => client.GetInfoAsync(cancellationToken), client.Server).ConfigureAwait(false);
        if (VersionProblem(info) is { } problem)
        {
            throw new ConnectionException(ConnectionProblem.Incompatible, problem);
        }
    }

    // What the client throws, as the user is told it
    private static async Task<T> Guard<T>(Func<Task<T>> call, Uri server)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (NaqelException ex) when (ex.Code == NaqelErrorCode.Unauthorized)
        {
            throw new ConnectionException(ConnectionProblem.Unauthorized, $"{server.Authority} didn't take the password, or the key Naqel kept for it: {ex.Message}", ex);
        }
        catch (NaqelException ex)
        {
            throw new ConnectionException(ConnectionProblem.Unreachable, ex.Message, ex);
        }
    }
}
