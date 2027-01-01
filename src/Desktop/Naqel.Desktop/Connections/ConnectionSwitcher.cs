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

    /// <summary>Has the user add a server, as there's nothing to show.</summary>
    void ShowNoServer();
}

/// <summary>
/// Which Naqel the window shows, one at a time: this computer's, or one of the servers. It opens the one
/// shown last when the app starts, and says why a server can't be shown, such as a version too old or a key that no
/// longer works, so the user can try again, sign in again, or go back to this computer. With only the servers, it shows another
/// one in place of this computer, or has the user add one.
/// </summary>
/// <param name="connector">The servers, and opening them</param>
/// <param name="store">Which was shown last</param>
/// <param name="local">This computer's Naqel: its address, and a new link that signs the window in to it; <c>null</c> with only the servers</param>
/// <param name="view">The window</param>
internal sealed class ConnectionSwitcher(ServerConnector connector, ConnectionStore store, (Uri Address, Func<Uri> SignIn)? local, IConnectionView view)
{
    /// <summary>Whether there's this computer's Naqel to show beside the servers.</summary>
    public bool HasLocal => local != null;

    /// <summary>The server shown, or <c>null</c> for this computer, or when there's nothing to show.</summary>
    public ServerConnection? Current { get; private set; }

    /// <summary>The servers, in the order they were added.</summary>
    public IReadOnlyList<ServerConnection> Servers => connector.Connections;

    /// <summary>Whether the server shown answered and let the app in.</summary>
    public bool IsConnected { get; private set; }

    /// <summary>The server shown, or the servers, changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Shows the Naqel shown last: a server, if it's still kept, or this computer, or what there is.</summary>
    public Task StartAsync(CancellationToken cancellationToken = default) =>
        Servers.FirstOrDefault(each => each.Id == store.CurrentId) is { } last ? ShowAsync(last, cancellationToken) : ShowWithoutServerAsync(cancellationToken);

    /// <summary>Shows this computer's Naqel.</summary>
    /// <exception cref="InvalidOperationException">There are only the servers</exception>
    public Task ShowLocalAsync()
    {
        var page = local ?? throw new InvalidOperationException("There's no Naqel on this computer");
        (Current, IsConnected) = (null, false);
        store.CurrentId = null;
        Changed?.Invoke(this, EventArgs.Empty);
        view.ShowPage(page.SignIn(), page.Address, local: true);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Shows a server: checks it can be managed, and opens it with a link its key gets. Whether it's shown; when it
    /// can't be, the window says why. A switch made meanwhile wins.
    /// </summary>
    public async Task<bool> ShowAsync(ServerConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        (Current, IsConnected) = (connection, false);
        store.CurrentId = connection.Id;
        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            var link = await connector.OpenAsync(connection, cancellationToken).ConfigureAwait(true);
            if (Current != connection)
            {
                return false;
            }
            IsConnected = true;
            view.ShowPage(link, connection.Address, local: false);
            return true;
        }
        catch (ConnectionException ex)
        {
            if (Current == connection)
            {
                view.ShowProblem(connection, ex);
            }
            return false;
        }
    }

    /// <summary>Shows the Naqel shown now again, such as after its page was lost.</summary>
    public Task ReloadAsync(CancellationToken cancellationToken = default) =>
        Current is { } server ? ShowAsync(server, cancellationToken) : ShowWithoutServerAsync(cancellationToken);

    /// <summary>A client for a server, with its key, for the app's own use, such as its notifications.</summary>
    public Task<Naqel.Client.NaqelClient> ClientAsync(ServerConnection connection, CancellationToken cancellationToken = default) =>
        connector.ClientAsync(connection, cancellationToken);

    /// <summary>
    /// Hands links to the server shown, such as from another start of Naqel: its page opens New transfer with them,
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

    /// <summary>A server's page that opens New transfer with links: its transfers, with them as <c>add</c>.</summary>
    public static Uri LinksAddress(Uri server, IReadOnlyList<string> links) =>
        new(server, "transfers?add=" + Uri.EscapeDataString(string.Join('\n', links)));

    /// <summary>Adds a server and shows it.</summary>
    /// <exception cref="ConnectionException">Why it can't be added</exception>
    public async Task<ServerConnection> AddAsync(string name, string address, string? password, CancellationToken cancellationToken = default)
    {
        var added = await connector.AddAsync(name, address, password, cancellationToken).ConfigureAwait(true);
        await ShowAsync(added, cancellationToken).ConfigureAwait(true);
        return added;
    }

    /// <summary>
    /// Changes a server's name, address or, with its password, the app's key. The one shown is connected to again where that
    /// takes it; whether it was.
    /// </summary>
    /// <exception cref="ConnectionException">Why it can't be changed</exception>
    public async Task<bool> UpdateAsync(ServerConnection connection, string name, string address, string? password, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var changed = await connector.UpdateAsync(connection, name, address, password, cancellationToken).ConfigureAwait(true);
        if (Current?.Id == changed.Id)
        {
            if (!IsConnected || changed with { Name = Current.Name } != Current)
            {
                await ShowAsync(changed, cancellationToken).ConfigureAwait(true);
                return true;
            }
            Current = changed;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return false;
    }

    /// <summary>Forgets a server, there and here; when it's shown, this computer is shown instead, or another server.</summary>
    public async Task ForgetAsync(ServerConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await connector.RemoveAsync(connection, cancellationToken).ConfigureAwait(true);
        if (Current?.Id == connection.Id)
        {
            await ShowWithoutServerAsync(cancellationToken).ConfigureAwait(true);
        }
        else
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    // This computer, or with only the servers the first of them, or none
    private async Task ShowWithoutServerAsync(CancellationToken cancellationToken)
    {
        if (HasLocal)
        {
            await ShowLocalAsync().ConfigureAwait(true);
        }
        else if (Servers is [var first, ..])
        {
            await ShowAsync(first, cancellationToken).ConfigureAwait(true);
        }
        else
        {
            (Current, IsConnected) = (null, false);
            store.CurrentId = null;
            Changed?.Invoke(this, EventArgs.Empty);
            view.ShowNoServer();
        }
    }
}
