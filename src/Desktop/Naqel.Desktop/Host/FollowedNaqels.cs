using Naqel.Client;
using Naqel.Contracts;
using Naqel.Desktop.Connections;

namespace Naqel.Desktop.Host;

/// <summary>
/// The Naqels the app follows itself: this computer's always, as its transfers go on whatever the window
/// shows, and the server the window shows, if any, through a client with its key. The tray acts on the one shown.
/// </summary>
/// <param name="local">This computer's, or <c>null</c> with only the servers</param>
/// <param name="clientOf">A client for a server, with its key</param>
/// <param name="notify">Tells the user, with a title and a message</param>
internal sealed class FollowedNaqels(DesktopEvents? local, Func<ServerConnection, Task<NaqelClient>> clientOf, Action<string, string> notify) : IAsyncDisposable
{
    private readonly SemaphoreSlim _changing = new(1, 1);
    private DesktopEvents? _server;
    private ServerConnection? _followed;

    /// <summary>This computer's, if there is one.</summary>
    public DesktopEvents? Local => local;

    /// <summary>The one the window shows: a server's, or this computer's, or <c>null</c> without either.</summary>
    public DesktopEvents? Shown => _server ?? local;

    /// <summary>The name of the server shown, or <c>null</c> for this computer.</summary>
    public string? ShownName { get; private set; }

    /// <summary>Told of a server's settings, such as its language, where this computer has none of its own.</summary>
    public Action<NaqelSettings>? OnServerSettings { get; init; }

    /// <summary>How long to wait before trying a lost connection to a server again, the first time.</summary>
    public TimeSpan FirstRetry { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Follows the server shown now, instead of the one before; <c>null</c> for this computer only.</summary>
    public async Task FollowAsync(ServerConnection? shown)
    {
        await _changing.WaitAsync().ConfigureAwait(false);
        try
        {
            // With another name, address or key, it's followed anew
            if (shown == _followed)
            {
                return;
            }
            if (_server != null)
            {
                await _server.DisposeAsync().ConfigureAwait(false);
                _server = null;
            }
            (_followed, ShownName) = (null, shown?.Name);
            if (shown != null)
            {
                // Where its key can't be read, it isn't followed yet, so the next time tries again
                var client = await clientOf(shown).ConfigureAwait(false);
                _followed = shown;
                _server = new DesktopEvents(client, notify, shown.Name, client) { FirstRetry = FirstRetry, OnSettings = OnServerSettings };
                _server.Start();
            }
        }
        finally
        {
            _changing.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_server != null)
        {
            await _server.DisposeAsync().ConfigureAwait(false);
        }
        if (local != null)
        {
            await local.DisposeAsync().ConfigureAwait(false);
        }
        _changing.Dispose();
    }
}
