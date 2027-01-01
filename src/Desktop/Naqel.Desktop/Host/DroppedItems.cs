using Naqel.Client;
using Naqel.Desktop.Connections;

namespace Naqel.Desktop.Host;

/// <summary>
/// What's dropped on the window or opened with the app, as links New transfer opens with. This computer's Naqel reads a file or folder itself, by its path. A
/// server can't, so the app sends it there for as long as it runs, as a transfer there reads it.
/// </summary>
/// <param name="client">A client for a server, with its key</param>
internal sealed class DroppedItems(Func<ServerConnection, Task<NaqelClient>> client) : IAsyncDisposable
{
    private readonly List<DeviceFileSender> _senders = [];

    /// <summary>
    /// The links for what was dropped or opened.
    /// </summary>
    /// <param name="items">Files' and folders' full paths or <c>file:</c> links, as Linux opens them, or other links</param>
    /// <param name="server">The server shown, or <c>null</c> for this computer</param>
    /// <exception cref="IOException">A file or folder can't be read</exception>
    /// <exception cref="UnauthorizedAccessException">A file or folder may not be read</exception>
    /// <exception cref="NaqelException">The server doesn't take them</exception>
    /// <exception cref="ConnectionException">The server can't be reached</exception>
    public async Task<IReadOnlyList<string>> LinksAsync(IReadOnlyList<string> items, ServerConnection? server)
    {
        ArgumentNullException.ThrowIfNull(items);
        items = [.. items.Select(PathOr)];
        var paths = items.Where(Path.IsPathFullyQualified).ToList();
        var links = items.Except(paths, StringComparer.Ordinal).ToList();
        if (server == null || paths.Count == 0)
        {
            return [.. links, .. paths.Select(path => Directory.Exists(path) ? DesktopBridge.FolderUri(path) : DesktopBridge.FileUri(path))];
        }
        // One for each drop, as the server's key can be another by the next
        var sender = new DeviceFileSender((await client(server).ConfigureAwait(true)).DeviceFiles);
        try
        {
            // Finding a folder's files takes a while
            var announced = await Task.Run(() => sender.AddAsync(paths)).ConfigureAwait(true);
            _senders.Add(sender);
            return [.. links, .. announced.Select(files => files.Link.AbsoluteUri)];
        }
        catch
        {
            await sender.DisposeAsync().ConfigureAwait(true);
            throw;
        }
    }

    // A file: link's path, unless it's on another computer
    private static string PathOr(string item) =>
        item.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(item, UriKind.Absolute, out var link) && link is { IsFile: true, Host.Length: 0 } ? link.LocalPath : item;

    /// <summary>Stops sending; what still needs the files waits on its server.</summary>
    public async ValueTask DisposeAsync() => await Task.WhenAll(_senders.Select(sender => sender.DisposeAsync().AsTask())).ConfigureAwait(false);
}
