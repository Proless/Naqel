using System.Text.Json;
using Naqel.Contracts;
using Naqel.Desktop.Connections;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop.Host;

/// <summary>
/// What a server's page in the window may ask of the app, which is little, as the page is the server's and not the app's: to
/// save files and folders of the server's locations on this computer,
/// to show this computer's transfers, where those save them, and with only servers to open the app's own settings, which it can't read or change.
/// Where they go, only the user says, in the system's own dialog, and the page never learns.
/// </summary>
/// <param name="server">The server whose page it is</param>
/// <param name="pickFolder">Lets the user pick a folder of this computer, under a title; <c>null</c> when none was picked</param>
/// <param name="saver">Saves them there</param>
/// <param name="showTransfers">Shows this computer's transfers in place of the page; <c>null</c> where it has none</param>
/// <param name="showSettings">Opens the app's own settings in place of the page; <c>null</c> where this computer's page has them</param>
/// <param name="runScript">Runs a script in the page</param>
internal sealed class ServerPageBridge(ServerConnection server, Func<string, Task<string?>> pickFolder, IFileSaver saver, Func<Task>? showTransfers, Action? showSettings, Func<PageBridge, string, Task> runScript) : PageBridge(runScript)
{
    private bool _picking;

    protected override async Task<object?> DoAsync(string call, JsonElement message)
    {
        switch (call)
        {
            case "saveToDevice":
                return await SaveAsync(message.Deserialize<SaveRequest>(Json)!).ConfigureAwait(true);
            case "showTransfers" when showTransfers != null:
                await showTransfers().ConfigureAwait(true);
                return null;
            case "offersSettings":
                return showSettings != null;
            case "showSettings" when showSettings != null:
                showSettings();
                return null;
            default:
                return await base.DoAsync(call, message).ConfigureAwait(true);
        }
    }

    // Why each can't be saved, in their order, and whether this computer's transfers show them; nothing when no folder was picked
    private async Task<SaveAnswer?> SaveAsync(SaveRequest request)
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
        var errors = await saver.SaveAsync(
            [.. request.Items.Select(item => new SavedItem(ServerFiles.LinkTo(server, request.Location, item.Path, item.IsFolder), item.IsFolder ? item.Path[(item.Path.LastIndexOf('/') + 1)..] : ""))],
            new Uri(DesktopBridge.FolderUri(folder))).ConfigureAwait(true);
        return new SaveAnswer(errors, showTransfers != null);
    }

    private sealed record SaveRequest(string Location, IReadOnlyList<RequestedItem> Items);

    private sealed record RequestedItem(string Path, bool IsFolder);

    private sealed record SaveAnswer(IReadOnlyList<NaqelError?> Errors, bool ShowsTransfers);
}
