using System.Text.Json;
using Naqel.Contracts;
using Naqel.Desktop.Connections;
using Naqel.Desktop.Localization;
using Naqel.Manager;

namespace Naqel.Desktop.Host;

/// <summary>
/// What a server's page in the window may ask of the app, which is little, as the page is the server's and not the app's: to
/// save files and folders of the server's locations on this computer, and to show this computer's transfers, which save them.
/// Where they go, only the user says, in the system's own dialog, and the page never learns.
/// </summary>
/// <param name="server">The server whose page it is</param>
/// <param name="pickFolder">Lets the user pick a folder of this computer, under a title; <c>null</c> when none was picked</param>
/// <param name="transfers">This computer's transfers</param>
/// <param name="showTransfers">Shows them in place of the page</param>
/// <param name="runScript">Runs a script in the page</param>
internal sealed class ServerPageBridge(ServerConnection server, Func<string, Task<string?>> pickFolder, ITransferOperations transfers, Func<Task> showTransfers, Func<PageBridge, string, Task> runScript) : PageBridge(runScript)
{
    private bool _picking;

    protected override async Task<object?> DoAsync(string call, JsonElement message)
    {
        switch (call)
        {
            case "saveToDevice":
                return await SaveAsync(message.Deserialize<SaveRequest>(Json)!).ConfigureAwait(true);
            case "showTransfers":
                await showTransfers().ConfigureAwait(true);
                return null;
            default:
                return await base.DoAsync(call, message).ConfigureAwait(true);
        }
    }

    // A transfer for each, whose errors are the answer, in their order; nothing when no folder was picked
    private async Task<IReadOnlyList<NaqelError?>?> SaveAsync(SaveRequest request)
    {
        if (request is not { Location.Length: > 0, Items.Count: > 0 } || request.Items.Any(item => item is not { Path.Length: > 0 } || !RelativePath.IsValid(item.Path)))
        {
            throw new ArgumentException("There's nothing to save");
        }
        // However often the page asks, there's one dialog at a time
        if (_picking)
        {
            return null;
        }
        _picking = true;
        string? folder;
        try
        {
            folder = await pickFolder(Localizer.Format("pickers.saveFrom", ("server", server.Name))).ConfigureAwait(true);
        }
        finally
        {
            _picking = false;
        }
        if (folder == null)
        {
            return null;
        }
        var destination = new Uri(DesktopBridge.FolderUri(folder));
        var added = await transfers.AddManyAsync([.. request.Items.Select(item => new AddTransferRequest(ServerFiles.LinkTo(server, request.Location, item.Path, item.IsFolder))
        {
            Destination = destination,
            Folder = item.IsFolder ? item.Path[(item.Path.LastIndexOf('/') + 1)..] : "",
            Resolver = NaqelEngine.EngineName
        })]).ConfigureAwait(true);
        return [.. added.Select(each => each.Error)];
    }

    private sealed record SaveRequest(string Location, IReadOnlyList<SavedItem> Items);

    private sealed record SavedItem(string Path, bool IsFolder);
}
