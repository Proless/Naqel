using Naqel.Contracts;
using Naqel.Desktop.Connections;

namespace Naqel.Desktop.Host;

/// <summary>
/// What the app is handed, by a drop on its window, its command line or another start of Naqel: links, and files such as a torrent
/// file opened with Naqel. They open in New transfer of the Naqel shown. A server gets the files sent, as it can't read this
/// computer's; and until its page is there, or a server is added where there's nothing to show, they wait.
/// </summary>
/// <param name="switcher">Which Naqel is shown</param>
/// <param name="dropped">Makes links of them</param>
/// <param name="isLoaded">Whether the page of what's shown has loaded, signed in</param>
/// <param name="toLocal">Hands links to this computer's page</param>
/// <param name="notSent">Says that files couldn't be sent to a server, by its name, and why</param>
internal sealed class HandedItems(ConnectionSwitcher switcher, DroppedItems dropped, Func<bool> isLoaded, Func<IReadOnlyList<string>, Task> toLocal, Action<string, string> notSent)
{
    private readonly List<string> _waiting = [];

    /// <summary>Opens them in New transfer, now or once there's a page.</summary>
    public async Task TakeAsync(IReadOnlyList<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var server = switcher.Current;
        if (server == null ? !switcher.HasLocal : !isLoaded())
        {
            _waiting.AddRange(items);
            return;
        }
        try
        {
            var links = await dropped.LinksAsync(items, server).ConfigureAwait(true);
            // Where its server is still shown
            if (switcher.Current?.Id == server?.Id && links.Count > 0 && !switcher.HandOver(links))
            {
                await toLocal(links).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NaqelException or ConnectionException or HttpRequestException)
        {
            if (server != null && switcher.Current?.Id == server.Id)
            {
                notSent(server.Name, ex.Message);
            }
        }
    }

    /// <summary>The page of what's shown has loaded, so what waited opens in it.</summary>
    public async Task PageLoadedAsync()
    {
        if (_waiting.Count > 0)
        {
            string[] waited = [.. _waiting];
            _waiting.Clear();
            await TakeAsync(waited).ConfigureAwait(true);
        }
    }
}
