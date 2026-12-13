using System.Security;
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
}

/// <summary>
/// The bridge between the web UI in the window and the app (ADR-0018). The page sends JSON messages through the web
/// view's <c>invokeCSharpAction</c>, each a <c>call</c> with an <c>id</c> to answer; the app answers, and hands the
/// page links from another start of Naqel, by running a script that calls <c>window.naqelHost</c>. Links wait until
/// the page says it's <c>ready</c>, as it does whenever it's loaded.
/// </summary>
/// <param name="host">What the app does for the page</param>
/// <param name="runScript">Runs a script in the page</param>
internal sealed class DesktopBridge(IBridgeHost host, Func<string, Task> runScript)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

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
        await runScript(Call("links", links)).ConfigureAwait(true);
    }

    /// <summary>Takes a message from the page, does what it asks, and answers it.</summary>
    public async Task ReceiveAsync(string body)
    {
        JsonElement message;
        try
        {
            message = JsonSerializer.Deserialize<JsonElement>(body, Json);
        }
        catch (JsonException)
        {
            return;
        }
        if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("call", out var call) || call.ValueKind != JsonValueKind.String)
        {
            return;
        }
        var id = message.TryGetProperty("id", out var number) && number.TryGetInt32(out var value) ? value : (int?)null;

        object? result = null;
        string? error = null;
        try
        {
            switch (call.GetString())
            {
                case "ready":
                    await ReadyAsync().ConfigureAwait(true);
                    break;
                case "pickFolder":
                    var title = message.TryGetProperty("title", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString()! : Localizer.Format("pickers.folder");
                    result = await host.PickFolderAsync(title).ConfigureAwait(true) is { } path ? new PickedFolder(path, FolderUri(path)) : null;
                    break;
                case "pickFiles":
                    var heading = message.TryGetProperty("title", out var words) && words.ValueKind == JsonValueKind.String ? words.GetString()! : Localizer.Format("pickers.files");
                    result = (await host.PickFilesAsync(heading).ConfigureAwait(true)).Select(file => new PickedFile(file, Path.GetFileName(file), FileUri(file))).ToList();
                    break;
                case "desktopOptions":
                    result = Options();
                    break;
                case "setDesktopOption":
                    result = SetOption(message);
                    break;
                default:
                    error = $"The app doesn't know '{call.GetString()}'";
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or InvalidOperationException or ArgumentException or FormatException)
        {
            error = ex.Message;
        }
        if (id is { } answered)
        {
            await runScript(Call("answer", answered, result, error)).ConfigureAwait(true);
        }
    }

    /// <summary>A file as a job reads it: a <c>file:</c> link.</summary>
    public static string FileUri(string path) =>
        Path.IsPathFullyQualified(path) ? new Uri(path).AbsoluteUri : throw new ArgumentException($"'{path}' isn't a full path to a file", nameof(path));

    /// <summary>A folder as jobs save to it: a <c>file:</c> link ending with a slash.</summary>
    public static string FolderUri(string path) => new Uri(Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar).AbsoluteUri;

    // The page is loaded and listens: the links handed over meanwhile go to it
    private async Task ReadyAsync()
    {
        _ready = true;
        var waiting = _waiting.ToList();
        _waiting.Clear();
        foreach (var links in waiting)
        {
            await runScript(Call("links", links)).ConfigureAwait(true);
        }
    }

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

    // A call of window.naqelHost's, with its arguments as JSON, which escapes what could end the script early
    private static string Call(string function, params object?[] arguments) =>
        $"window.naqelHost && window.naqelHost.{function}({string.Join(", ", arguments.Select(argument => JsonSerializer.Serialize(argument, Json)))});";

    private sealed record PickedFolder(string Path, string Uri);

    private sealed record PickedFile(string Path, string Name, string Uri);

    private sealed record DesktopOptions(bool CanStartWithSystem, bool StartsWithSystem, bool CanOpenTorrents, bool OpensTorrents);
}
