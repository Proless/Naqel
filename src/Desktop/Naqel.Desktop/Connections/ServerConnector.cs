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

    /// <summary>
    /// Adds a server, after checking it answers as a Naqel Server this app can manage. One with a password needs it,
    /// to make the app's key; the password isn't kept. Typed without http or https, it's reached over https, and only where
    /// it doesn't answer there and is on the local network, over http.
    /// </summary>
    /// <exception cref="ConnectionException">Why it can't be added</exception>
    public async Task<ServerConnection> AddAsync(string name, string address, string? password, CancellationToken cancellationToken = default)
    {
        var server = await ReachAsync(address, cancellationToken).ConfigureAwait(false);
        var connection = new ServerConnection(Guid.NewGuid().ToString("N"), NameOf(name, server), server);
        connection = await SignInAsync(connection, password, cancellationToken).ConfigureAwait(false);
        store.Save(connection);
        return connection;
    }

    /// <summary>
    /// Changes a server's name, its address, or with its password the app's key. Another address is checked as a new server's is,
    /// and needs the password where that has one, as the key kept is never sent there. What goes wrong leaves the server as it was.
    /// </summary>
    /// <param name="connection">The server as it's kept</param>
    /// <param name="name">What to call it; its host, when empty</param>
    /// <param name="address">Its address, as typed</param>
    /// <param name="password">Its password, to make a new key; empty to keep the one there is</param>
    /// <param name="cancellationToken">Stops it</param>
    /// <exception cref="ConnectionException">Why it can't be changed</exception>
    public async Task<ServerConnection> UpdateAsync(ServerConnection connection, string name, string address, string? password, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var server = AddressOf(address) == connection.Address ? connection.Address : await ReachAsync(address, cancellationToken).ConfigureAwait(false);
        var changed = connection with { Name = NameOf(name, server), Address = server };
        if (server == connection.Address && string.IsNullOrEmpty(password))
        {
            store.Save(changed);
            return changed;
        }
        var oldKey = await KeptKeyAsync(connection, cancellationToken).ConfigureAwait(false);
        changed = await SignInAsync(changed with { KeyId = null }, password, cancellationToken).ConfigureAwait(false);
        store.Save(changed);
        await RemoveOldKeyAsync(connection, oldKey, changed, cancellationToken).ConfigureAwait(false);
        return changed;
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

    private static string NameOf(string name, Uri server) => string.IsNullOrWhiteSpace(name) ? server.Host : name.Trim();

    // The server with a key of the app's, made with its password and kept, or without one where it has no password
    private async Task<ServerConnection> SignInAsync(ServerConnection connection, string? password, CancellationToken cancellationToken)
    {
        await using var client = Client(connection.Address, null);
        var access = await Guard(() => client.GetAccessAsync(cancellationToken), connection.Address).ConfigureAwait(false);
        if (!access.PasswordSet)
        {
            return connection;
        }
        if (string.IsNullOrEmpty(password))
        {
            throw new ConnectionException(ConnectionProblem.NeedsPassword, Localizer.Format("connections.hasPassword", ("server", connection.Name)));
        }
        var key = await Guard(() => NaqelClient.CreateApiKeyAsync(connection.Address, password, $"Naqel Desktop on {Environment.MachineName}",
            new NaqelClientOptions { CreateHandler = createHandler }, cancellationToken), connection.Address).ConfigureAwait(false);
        connection = connection with { KeyId = key.Id };
        await KeepKeyAsync(connection, key.Key, cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private async Task<string?> KeptKeyAsync(ServerConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            return connection.KeyId == null ? null : await KeysAsync(() => keys.GetAsync(connection.Id, cancellationToken)).ConfigureAwait(false);
        }
        catch (ConnectionException)
        {
            return null;
        }
    }

    // The key a server had before is of no more use. It's removed with the new one, as the server may only have another address now,
    // or else with itself where it was; one that can't be removed stays there, for the user to
    private async Task RemoveOldKeyAsync(ServerConnection before, string? oldKey, ServerConnection now, CancellationToken cancellationToken)
    {
        if (before.KeyId is not { } keyId)
        {
            return;
        }
        // The old address may be gone, which the user shouldn't have to wait for
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        soon.CancelAfter(TimeSpan.FromSeconds(5));
        await TryAsync(async () =>
        {
            if (now.KeyId == null)
            {
                await keys.RemoveAsync(now.Id, soon.Token).ConfigureAwait(false);
                return;
            }
            await using var signedIn = await ClientAsync(now, soon.Token).ConfigureAwait(false);
            await signedIn.RemoveApiKeyAsync(keyId, soon.Token).ConfigureAwait(false);
        }).ConfigureAwait(false);
        if (before.Address != now.Address && oldKey != null)
        {
            await TryAsync(async () =>
            {
                await using var old = Client(before.Address, oldKey);
                await old.RemoveApiKeyAsync(keyId, soon.Token).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }

        // The server is changed all the same
        static async Task TryAsync(Func<Task> remove)
        {
            try
            {
                await KeysAsync(async () =>
                {
                    await remove().ConfigureAwait(false);
                    return true;
                }).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is NaqelException or ConnectionException or OperationCanceledException)
            {
            }
        }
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
