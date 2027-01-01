using System.Text.Json;
using Naqel.Desktop.Integration;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop.Host;

/// <summary>
/// What the page in the window may ask of the app it runs in: what only the app can do on this computer.
/// </summary>
internal interface IBridgeHost
{
    /// <summary>Lets the user pick a folder of this computer; its full path, or <c>null</c> when none was picked.</summary>
    Task<string?> PickFolderAsync(string title);

    /// <summary>Lets the user pick files of this computer; their full paths, none when none were picked.</summary>
    Task<IReadOnlyList<string>> PickFilesAsync(string title);

    /// <summary>Starting with the system and opening magnet links and torrent files, or <c>null</c> where it can't.</summary>
    IDesktopIntegration? Integration { get; }

    /// <summary>Uses only servers from now on, without this computer's Naqel, which the app restarts for.</summary>
    void UseOnlyServers();
}

/// <summary>
/// What this computer's page may ask of the app: the system's pickers and the app's own options. The app also hands it links
/// from another start of Naqel, which wait until the page says it's <c>ready</c>, as it does whenever it's loaded.
/// </summary>
/// <param name="host">What the app does for the page</param>
/// <param name="runScript">Runs a script in the page</param>
internal sealed class DesktopBridge(IBridgeHost host, Func<PageBridge, string, Task> runScript) : PageBridge(runScript)
{
    private readonly List<IReadOnlyList<string>> _waiting = [];
    private bool _ready;

    /// <summary>The page is about to change, such as on a reload; links wait until the new one is ready.</summary>
    public void PageChanged() => _ready = false;

    /// <summary>Hands the page links, such as from another start of Naqel, now or once it's ready.</summary>
    public async Task HandOverAsync(IReadOnlyList<string> links)
    {
        if (!_ready)
        {
            _waiting.Add(links);
            return;
        }
        await CallAsync("links", links).ConfigureAwait(true);
    }

    protected override async Task<object?> DoAsync(string call, JsonElement message)
    {
        switch (call)
        {
            case "ready":
                await ReadyAsync().ConfigureAwait(true);
                return null;
            case "pickFolder":
                return await host.PickFolderAsync(TitleIn(message) ?? Localizer.Format("pickers.folder")).ConfigureAwait(true) is { } path ? new PickedFolder(path, FolderUri(path)) : null;
            case "pickFiles":
                var files = await host.PickFilesAsync(TitleIn(message) ?? Localizer.Format("pickers.files")).ConfigureAwait(true);
                return files.Select(file => new PickedFile(file, Path.GetFileName(file), FileUri(file))).ToList();
            case "desktopOptions":
                return Options();
            case "setDesktopOption":
                return SetOption(message);
            case "useOnlyServers":
                host.UseOnlyServers();
                return null;
            default:
                return await base.DoAsync(call, message).ConfigureAwait(true);
        }
    }

    /// <summary>A file as a transfer reads it: a <c>file:</c> link.</summary>
    public static string FileUri(string path) =>
        Path.IsPathFullyQualified(path) ? new Uri(path).AbsoluteUri : throw new ArgumentException($"'{path}' isn't a full path to a file", nameof(path));

    /// <summary>A folder as transfers save to it: a <c>file:</c> link ending with a slash.</summary>
    public static string FolderUri(string path) => new Uri(Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar).AbsoluteUri;

    // The page is loaded and listens: the links handed over meanwhile go to it
    private async Task ReadyAsync()
    {
        _ready = true;
        var waiting = _waiting.ToList();
        _waiting.Clear();
        foreach (var links in waiting)
        {
            await CallAsync("links", links).ConfigureAwait(true);
        }
    }

    private static string? TitleIn(JsonElement message) =>
        message.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String ? title.GetString() : null;

    private DesktopOptions Options() => host.Integration is { } integration
        ? new DesktopOptions(integration.CanStartWithSystem, integration.StartsWithSystem, integration.CanOpenTorrents, integration.OpensTorrents)
        : new DesktopOptions(false, false, false, false);

    private DesktopOptions SetOption(JsonElement message)
    {
        if (host.Integration is not { } integration)
        {
            throw new InvalidOperationException("This computer has none of Naqel's options");
        }
        var on = message.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.True;
        switch (message.TryGetProperty("option", out var option) ? option.GetString() : null)
        {
            case "startsWithSystem":
                integration.SetStartsWithSystem(on);
                break;
            case "opensTorrents":
                integration.SetOpensTorrents(on);
                break;
            default:
                throw new ArgumentException("There's no such option");
        }
        return Options();
    }

    private sealed record PickedFolder(string Path, string Uri);

    private sealed record PickedFile(string Path, string Name, string Uri);

    private sealed record DesktopOptions(bool CanStartWithSystem, bool StartsWithSystem, bool CanOpenTorrents, bool OpensTorrents);
}
