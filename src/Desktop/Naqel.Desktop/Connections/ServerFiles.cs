using System.Runtime.CompilerServices;
using Naqel.Client;
using Naqel.Desktop.Localization;
using Naqel.Storage;
using Tmds.DBus.Protocol;

namespace Naqel.Desktop.Connections;

/// <summary>
/// The files and folders in the locations of the servers the app connects to, which this computer's Naqel transfers as those
/// of any other source, by links such as <c>naqel://nas:8080/films/Movie%20night/</c>: the server's address with its port, the
/// location's name, and the path in it. A link has no key in it, and is one only to a server the app has.
/// </summary>
/// <param name="connector">The servers, once the app can open them, which is after Naqel started and went on with its transfers</param>
internal sealed class ServerFiles(Task<ServerConnector> connector) : ISourceResolver, IAsyncDisposable
{
    public const string Scheme = "naqel";

    private readonly SemaphoreSlim _opening = new(1, 1);
    // By the server and its key, which is another after signing in again
    private readonly Dictionary<(string Id, string? KeyId), NaqelClient> _clients = [];
    // Those whose key wasn't taken, which a transfer may still use
    private readonly List<NaqelClient> _refused = [];

    /// <summary>The link to a file or folder in one of a server's locations; a folder's ends with a slash.</summary>
    public static Uri LinkTo(ServerConnection server, string location, string path, bool isFolder)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(path);
        return new Uri(RootOf(server).AbsoluteUri + string.Join('/', path.Split('/').Prepend(location).Select(Uri.EscapeDataString)) + (isFolder ? "/" : ""));
    }

    // Only those with a server: the video plugin has links of this scheme of its own, without one
    public bool CanResolve(Uri reference) => reference is { IsAbsoluteUri: true, Scheme: Scheme, Host.Length: > 0 };

    public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var servers = await connector.WaitAsync(cancellationToken).ConfigureAwait(false);
        // The one served under the most of the link's path, where a proxy serves several at one address
        var server = servers.Connections.Where(each => IsAt(RootOf(each), reference)).MaxBy(each => each.Address.AbsolutePath.Length)
            ?? throw new TransferException(Localizer.Format("connections.notConnected", ("server", reference.Authority)), TransferErrorKind.Unauthorized, side: TransferSide.Source);
        var root = RootOf(server);
        var location = reference.AbsolutePath[root.AbsolutePath.Length..].Split('/')[0];
        if (location.Length == 0)
        {
            throw new TransferException($"{reference} is no location of the server", TransferErrorKind.NotFound, side: TransferSide.Source);
        }
        var client = await ClientAsync(servers, server, cancellationToken).ConfigureAwait(false);
        var files = new StorageSourceResolver(new Uri(root, location + "/"), client.GetStorage(Uri.UnescapeDataString(location)));
        await using var resolving = files.ResolveAsync(reference, context, cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            try
            {
                if (!await resolving.MoveNextAsync().ConfigureAwait(false))
                {
                    yield break;
                }
            }
            catch (TransferException ex) when (ex.Kind == TransferErrorKind.Unauthorized)
            {
                // Its key is read again the next time, such as from a keyring that was locked
                await ForgetAsync(server, client, cancellationToken).ConfigureAwait(false);
                throw;
            }
            yield return resolving.Current;
        }
    }

    /// <summary>Lets go of the servers, once nothing is transferred from them anymore.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients.Values.Concat(_refused))
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
        _opening.Dispose();
    }

    private async Task<NaqelClient> ClientAsync(ServerConnector servers, ServerConnection server, CancellationToken cancellationToken)
    {
        await _opening.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_clients.TryGetValue((server.Id, server.KeyId), out var client))
            {
                client = await servers.ClientAsync(server, cancellationToken).ConfigureAwait(false);
                _clients.Add((server.Id, server.KeyId), client);
            }
            return client;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or DBusExceptionBase)
        {
            throw new TransferException(ex.Message, TransferErrorKind.Unauthorized, side: TransferSide.Source, innerException: ex);
        }
        finally
        {
            _opening.Release();
        }
    }

    private async Task ForgetAsync(ServerConnection server, NaqelClient client, CancellationToken cancellationToken)
    {
        await _opening.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_clients.GetValueOrDefault((server.Id, server.KeyId)) == client)
            {
                _clients.Remove((server.Id, server.KeyId));
                _refused.Add(client);
            }
        }
        finally
        {
            _opening.Release();
        }
    }

    // With the port always, which tells a server's http address from its https one
    private static Uri RootOf(ServerConnection server) => new($"{Scheme}://{server.Address.Host}:{server.Address.Port}{server.Address.AbsolutePath}");

    private static bool IsAt(Uri root, Uri reference) =>
        reference.Port == root.Port && string.Equals(reference.Host, root.Host, StringComparison.OrdinalIgnoreCase) && reference.AbsolutePath.StartsWith(root.AbsolutePath, StringComparison.Ordinal);
}
