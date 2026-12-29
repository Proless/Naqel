using System.Net;
using System.Security.Cryptography;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Desktop.Localization;
using Tmds.DBus.Protocol;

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
    Incompatible,

    /// <summary>The server's key can't be read or kept, such as while the keyring stays locked.</summary>
    KeysUnavailable
}

/// <summary>A server the app couldn't add or open, and why.</summary>
internal sealed class ConnectionException(ConnectionProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public ConnectionProblem Problem { get; } = problem;
}

/// <summary>
/// Adds, opens and forgets the servers the app connects to: adding one checks it answers as a Naqel Server
/// this app can manage, and for one with a password makes an API key with it, keeping only the key; opening one asks
/// it, with the key, for a link that signs the window in once; forgetting one removes its key there too.
/// </summary>
/// <param name="store">The servers the app keeps</param>
/// <param name="keys">Where their keys are kept</param>
/// <param name="createHandler">Sends the requests, such as a test server's; <c>null</c> for the network</param>
internal sealed class ServerConnector(ConnectionStore store, IKeyStore keys, Func<HttpMessageHandler>? createHandler = null)
{
    private static readonly string[] LocalSuffixes = [".localhost", ".local", ".lan", ".home", ".home.arpa", ".internal"];

    // Those of home and office networks, those a computer gives itself, and those of private networks such as Tailscale's
    private static readonly IPNetwork[] PrivateNetworks =
        [IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("172.16.0.0/12"), IPNetwork.Parse("192.168.0.0/16"), IPNetwork.Parse("169.254.0.0/16"), IPNetwork.Parse("100.64.0.0/10")];

    /// <summary>The servers, in the order they were added.</summary>
    public IReadOnlyList<ServerConnection> Connections => store.List();

    /// <summary>Where the servers' keys are kept, for the user.</summary>
    public string KeysWhere => keys.Where;

    /// <summary>
    /// Adds a server, after checking it answers as a Naqel Server this app can manage. One with a password needs it,
    /// to make the app's key; the password isn't kept. Typed without http or https, it's reached over https, and only where
    /// it doesn't answer there and is on the local network, over http.
    /// </summary>
    /// <exception cref="ConnectionException">Why it can't be added</exception>
    public async Task<ServerConnection> AddAsync(string name, string address, string? password, CancellationToken cancellationToken = default)
    {
        var server = await ReachAsync(address, cancellationToken).ConfigureAwait(false);
        await using var client = Client(server, null);
        var access = await Guard(() => client.GetAccessAsync(cancellationToken), server).ConfigureAwait(false);
        var connection = new ServerConnection(Guid.NewGuid().ToString("N"), string.IsNullOrWhiteSpace(name) ? server.Host : name.Trim(), server);
        if (access.PasswordSet)
        {
            if (string.IsNullOrEmpty(password))
            {
                throw new ConnectionException(ConnectionProblem.NeedsPassword, Localizer.Format("connections.hasPassword", ("server", connection.Name)));
            }
            var key = await Guard(() => NaqelClient.CreateApiKeyAsync(server, password, $"Naqel Desktop on {Environment.MachineName}",
                new NaqelClientOptions { CreateHandler = createHandler }, cancellationToken), server).ConfigureAwait(false);
            connection = connection with { KeyId = key.Id };
            await KeepKeyAsync(connection, key.Key, cancellationToken).ConfigureAwait(false);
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
            throw new ConnectionException(ConnectionProblem.NeedsPassword, Localizer.Format("connections.typePassword", ("server", connection.Name)));
        }
        var key = await Guard(() => NaqelClient.CreateApiKeyAsync(connection.Address, password, $"Naqel Desktop on {Environment.MachineName}",
            new NaqelClientOptions { CreateHandler = createHandler }, cancellationToken), connection.Address).ConfigureAwait(false);
        var renewed = connection with { KeyId = key.Id };
        await KeepKeyAsync(renewed, key.Key, cancellationToken).ConfigureAwait(false);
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
    /// <exception cref="ConnectionException">Its key can't be read</exception>
    public async Task<NaqelClient> ClientAsync(ServerConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var key = connection.KeyId == null ? null : await KeysAsync(() => keys.GetAsync(connection.Id, cancellationToken)).ConfigureAwait(false);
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
            catch (Exception ex) when (ex is NaqelException or ConnectionException)
            {
                // The server can't be reached, forgot the key already, or the key can't be read: it's forgotten here anyway
            }
            try
            {
                await KeysAsync(async () =>
                {
                    await keys.RemoveAsync(connection.Id, cancellationToken).ConfigureAwait(false);
                    return true;
                }).ConfigureAwait(false);
            }
            catch (ConnectionException)
            {
                // What's left of it in the keyring is the user's to delete there
            }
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
            ? Localizer.Format("connections.tooOld", ("version", info.Version))
            : Localizer.Format("connections.tooNew", ("version", info.Version));
    }

    // The server's address, once a Naqel Server this app can manage answered there. Nothing secret is sent before
    private async Task<Uri> ReachAsync(string address, CancellationToken cancellationToken)
    {
        var server = AddressOf(address);
        var typed = address.Contains("://", StringComparison.Ordinal);
        try
        {
            await using var client = Client(server, null);
            await CheckAsync(client, cancellationToken).ConfigureAwait(false);
            return server;
        }
        catch (ConnectionException ex) when (!typed && ex.Problem == ConnectionProblem.Unreachable)
        {
            var plain = AddressOf("http://" + address.Trim());
            // Elsewhere, whoever is in between could have https fail to read the password, so there it's the user's to say
            if (!IsLocal(server.Host))
            {
                throw new ConnectionException(ConnectionProblem.Unreachable, Localizer.Format("connections.onlyHttp", ("server", server.Authority), ("address", plain.AbsoluteUri.TrimEnd('/'))), ex);
            }
            await using var client = Client(plain, null);
            await CheckAsync(client, cancellationToken).ConfigureAwait(false);
            return plain;
        }
    }

    /// <summary>
    /// Whether a server is on this computer, the local network or a private one: by its address, or a name that only a local
    /// network gives.
    /// </summary>
    internal static bool IsLocal(string host)
    {
        var name = host.TrimEnd('.');
        if (!IPAddress.TryParse(name.Trim('[', ']'), out var address))
        {
            return !name.Contains('.', StringComparison.Ordinal) || LocalSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        }
        address = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal || PrivateNetworks.Any(network => network.Contains(address));
    }

    /// <summary>
    /// A server's address as the app keeps it: absolute, http or https, ending with a slash; https unless it says.
    /// </summary>
    /// <exception cref="ConnectionException">It isn't such an address</exception>
    public static Uri AddressOf(string address)
    {
        var text = address?.Trim() ?? "";
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "https://" + text;
        }
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0)
        {
            throw new ConnectionException(ConnectionProblem.Unreachable, Localizer.Format("connections.notAnAddress", ("address", address)));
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

    // Keeps a key just made on the server, or takes it back there, so none is left that nobody has
    private async Task KeepKeyAsync(ServerConnection connection, string key, CancellationToken cancellationToken)
    {
        try
        {
            await KeysAsync(async () =>
            {
                await keys.SetAsync(connection.Id, $"Naqel: {connection.Name}", key, cancellationToken).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                await using var client = Client(connection.Address, key);
                await client.RemoveApiKeyAsync(connection.KeyId!, CancellationToken.None).ConfigureAwait(false);
            }
            catch (NaqelException)
            {
                // Why it couldn't be kept is what matters
            }
            throw;
        }
    }

    // What goes wrong where the keys are kept, such as a keyring the user didn't unlock, as the user is told it
    private static async Task<T> KeysAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or CryptographicException or DBusExceptionBase)
        {
            throw new ConnectionException(ConnectionProblem.KeysUnavailable, ex.Message, ex);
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
            throw new ConnectionException(ConnectionProblem.Unauthorized, Localizer.Format("connections.refused", ("server", server.Authority), ("problem", ex.Message)), ex);
        }
        catch (NaqelException ex)
        {
            throw new ConnectionException(ConnectionProblem.Unreachable, ex.Message, ex);
        }
    }
}
