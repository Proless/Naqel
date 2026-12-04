namespace Naqel.Desktop.Connections;

/// <summary>What shows the Naqel the switcher picks: the window.</summary>
internal interface IConnectionView
{
    /// <summary>
    /// Shows a page: opens <paramref name="link"/>, and keeps the pages on <paramref name="site"/>'s address. Only this
    /// computer's page may use the bridge to the app.
    /// </summary>
    void ShowPage(Uri link, Uri site, bool local);

    /// <summary>Says why a server can't be shown, in place of its page.</summary>
    void ShowProblem(ServerConnection connection, ConnectionException problem);
}

/// <summary>
/// Which Naqel the window shows, one at a time: this computer's, or one of the servers (ADR-0020). It opens the one
/// shown last when the app starts, and says why a server can't be shown, such as a version too old or a key that no
/// longer works, so the user can try again, sign in again, or go back to this computer.
/// </summary>
/// <param name="connector">The servers, and opening them</param>
/// <param name="store">Which was shown last</param>
/// <param name="local">This computer's Naqel: its address, and a new link that signs the window in to it</param>
/// <param name="view">The window</param>
internal sealed class ConnectionSwitcher(ServerConnector connector, ConnectionStore store, (Uri Address, Func<Uri> SignIn) local, IConnectionView view)
{
    /// <summary>The server shown, or <c>null</c> for this computer.</summary>
    public ServerConnection? Current { get; private set; }

    /// <summary>The servers, in the order they were added.</summary>
    public IReadOnlyList<ServerConnection> Servers => connector.Connections;

    /// <summary>Where the servers' keys are kept, for the user.</summary>
    public string KeysWhere => connector.KeysWhere;

    /// <summary>The server shown, or the servers, changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Shows the Naqel shown last: a server, if it's still kept, or this computer.</summary>
    public Task StartAsync(CancellationToken cancellationToken = default) =>
        Servers.FirstOrDefault(each => each.Id == store.CurrentId) is { } last ? ShowAsync(last, cancellationToken) : ShowLocalAsync();

    /// <summary>Shows this computer's Naqel.</summary>
    public Task ShowLocalAsync()
    {
        Current = null;
        store.CurrentId = null;
        Changed?.Invoke(this, EventArgs.Empty);
        view.ShowPage(local.SignIn(), local.Address, local: true);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Shows a server: checks it can be managed, and opens it with a link its key gets. Whether it's shown; when it
    /// can't be, the window says why. A switch made meanwhile wins.
    /// </summary>
    public async Task<bool> ShowAsync(ServerConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        Current = connection;
        store.CurrentId = connection.Id;
        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            var link = await connector.OpenAsync(connection, cancellationToken).ConfigureAwait(true);
            if (Current?.Id != connection.Id)
            {
                return false;
            }
            view.ShowPage(link, connection.Address, local: false);
            return true;
        }
        catch (ConnectionException ex)
        {
            if (Current?.Id == connection.Id)
            {
                view.ShowProblem(connection, ex);
            }
            return false;
        }
    }

    /// <summary>Shows the Naqel shown now again, such as after its page was lost.</summary>
    public Task ReloadAsync(CancellationToken cancellationToken = default) =>
        Current is { } server ? ShowAsync(server, cancellationToken) : ShowLocalAsync();

    /// <summary>A client for a server, with its key, for the app's own use, such as its notifications.</summary>
    public Task<Naqel.Client.NaqelClient> ClientAsync(ServerConnection connection, CancellationToken cancellationToken = default) =>
        connector.ClientAsync(connection, cancellationToken);

    /// <summary>
    /// Hands links to the server shown, such as from another start of Naqel: its page opens New download with them,
    /// as a server's page has no bridge. Whether a server took them; for this computer, the bridge does.
    /// </summary>
    public bool HandOver(IReadOnlyList<string> links)
    {
        ArgumentNullException.ThrowIfNull(links);
        if (Current is not { } server)
        {
            return false;
        }
        view.ShowPage(LinksAddress(server.Address, links), server.Address, local: false);
        return true;
    }

    /// <summary>A server's page that opens New download with links: its downloads, with them as <c>add</c>.</summary>
    public static Uri LinksAddress(Uri server, IReadOnlyList<string> links) =>
        new(server, "downloads/all?add=" + Uri.EscapeDataString(string.Join('\n', links)));

    /// <summary>Adds a server and shows it.</summary>
    /// <exception cref="ConnectionException">Why it can't be added</exception>
    public async Task<ServerConnection> AddAsync(string name, string address, string? password, CancellationToken cancellationToken = default)
    {
        var added = await connector.AddAsync(name, address, password, cancellationToken).ConfigureAwait(true);
        await ShowAsync(added, cancellationToken).ConfigureAwait(true);
        return added;
    }

    /// <summary>Makes a new key for a server with its password, and shows it.</summary>
    /// <exception cref="ConnectionException">Why it can't</exception>
    public async Task SignInAgainAsync(ServerConnection connection, string password, CancellationToken cancellationToken = default)
    {
        var renewed = await connector.RenewKeyAsync(connection, password, cancellationToken).ConfigureAwait(true);
        await ShowAsync(renewed, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Renames a server.</summary>
    public void Rename(ServerConnection connection, string name)
    {
        var renamed = connector.Rename(connection, name);
        if (Current?.Id == renamed.Id)
        {
            Current = renamed;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Forgets a server, there and here; when it's shown, this computer is shown instead.</summary>
    public async Task ForgetAsync(ServerConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await connector.RemoveAsync(connection, cancellationToken).ConfigureAwait(true);
        if (Current?.Id == connection.Id)
        {
            await ShowLocalAsync().ConfigureAwait(true);
        }
        else
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
