using System.Text;
using System.Text.Json.Nodes;
using Naqel.Plugins;

namespace Naqel.Plugin.Notifications;

/// <summary>
/// What the notification plugins share, compiled into each, as a plugin shares nothing but the contracts: whether a
/// transfer's event is one to tell of, as an entry of the plugin's list says, such as a topic, a server or a webhook,
/// what to say, in Naqel's language, and sending it over HTTP to each entry that wants it.
/// </summary>
/// <param name="Event">The event</param>
/// <param name="Completed">Whether the transfer completed, rather than failed</param>
/// <param name="Name">The transfer's name, as the web UI shows it</param>
/// <param name="Title">What happened: the transfer completed or failed</param>
/// <param name="Message">Its name, and why it failed</param>
internal sealed record TransferNotification(TransferEvent Event, bool Completed, string Name, string Title, string Message)
{
    /// <summary>The setting for the service's URL.</summary>
    public const string UrlSetting = "url";

    /// <summary>The setting for telling of a transfer that completes.</summary>
    public const string CompletedSetting = "completed";

    /// <summary>The setting for telling of a transfer that fails.</summary>
    public const string FailedSetting = "failed";

    /// <summary>The settings for which transfers to tell of: both, until one is turned off.</summary>
    public static SettingDefinition[] WhenSettings() =>
    [
        new(CompletedSetting, "When a transfer completes", SettingKind.Boolean) { Default = "true" },
        new(FailedSetting, "When a transfer fails", SettingKind.Boolean) { Default = "true" }
    ];

    /// <summary>The action that sends a test notification to an entry with its settings as they're typed, saved or not.</summary>
    public const string TestAction = "test";

    /// <summary>
    /// The test notification's title and message, in Naqel's language, to show where notifications arrive.
    /// </summary>
    public static (string Title, string Message) Test(IPluginLocalizer localizer) =>
        (localizer.Format("test.title", "Test from Naqel"), localizer.Format("test.message", "This is a test notification."));

    /// <summary>What the user is told once a test notification is sent, in Naqel's language.</summary>
    public static string Sent(IPluginLocalizer localizer) => localizer.Format("test.sent", "Test notification sent");

    /// <summary>
    /// A client for one plugin's notifications, its connections renewed now and then. It follows no redirect, which would hand
    /// an entry's key, and the notification, to whichever server it names.
    /// </summary>
    public static HttpClient NewClient() => new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    /// <summary>
    /// The notification for <paramref name="transferEvent"/>, or <c>null</c> when it isn't a transfer that completed or
    /// failed, or the settings, read through <paramref name="setting"/>, don't want it told.
    /// </summary>
    public static TransferNotification? Of(TransferEvent transferEvent, Func<string, string?> setting, IPluginLocalizer localizer)
    {
        var completed = transferEvent.Kind == TransferEventKind.Completed;
        if (!(completed && IsOn(setting, CompletedSetting)) && !(transferEvent.Kind == TransferEventKind.Failed && IsOn(setting, FailedSetting)))
        {
            return null;
        }
        var transfer = transferEvent.Transfer;
        var name = NameOf(transfer);
        var title = completed ? localizer.Format("completed.title", "Transfer completed") : localizer.Format("failed.title", "Transfer failed");
        var message = completed || transfer.Error == null
            ? name
            : localizer.Format("failed.message", "{name}: {reason}", new Dictionary<string, object?> { ["name"] = name, ["reason"] = transfer.Error.Message });
        return new TransferNotification(transferEvent, completed, name, title, message);
    }

    /// <summary>
    /// An entry's URL, read through <paramref name="setting"/>.
    /// </summary>
    /// <exception cref="ArgumentException">It isn't an http or https URL, which it says in Naqel's language</exception>
    public static Uri UrlOf(Func<string, string?> setting, IPluginLocalizer localizer)
    {
        var value = ValueOf(setting, UrlSetting) ?? "";
        return HttpUrlOf(value) ?? throw new ArgumentException(NotAUrl(value, localizer));
    }

    /// <summary>That <paramref name="url"/> isn't an http or https URL, in Naqel's language.</summary>
    public static string NotAUrl(string url, IPluginLocalizer localizer) =>
        localizer.Format("notAUrl", "{url} isn't an http or https URL", new Dictionary<string, object?> { ["url"] = url });

    /// <summary><paramref name="value"/> as an http or https URL, or <c>null</c> when it isn't one.</summary>
    public static Uri? HttpUrlOf(string value) =>
        Uri.TryCreate(value.Trim(), UriKind.Absolute, out var url) && url.Scheme is "http" or "https" ? url : null;

    /// <summary>A setting's value, or <c>null</c> when it's empty.</summary>
    public static string? ValueOf(Func<string, string?> setting, string key) => setting(key)?.Trim() is { Length: > 0 } value ? value : null;

    /// <summary>
    /// Sends <paramref name="transferEvent"/>'s notification to each of <paramref name="entries"/> that wants it, all at once,
    /// with <paramref name="send"/>.
    /// </summary>
    /// <param name="transferEvent">What happened</param>
    /// <param name="entries">The plugin's entries, such as its topics</param>
    /// <param name="localizer">The plugin's messages</param>
    /// <param name="service">What an entry is called where it failed, such as <c>The webhook Home Assistant</c></param>
    /// <param name="send">Sends the notification to the entry</param>
    /// <param name="cancellationToken">Stops sending</param>
    /// <exception cref="HttpRequestException">One or more couldn't be sent, named with why; the others got it</exception>
    public static async Task SendToEachAsync(TransferEvent transferEvent, IEnumerable<PluginEntry> entries, IPluginLocalizer localizer, Func<PluginEntry, string> service,
        Func<PluginEntry, TransferNotification, CancellationToken, Task> send, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transferEvent);
        var sent = entries
            .Select(entry => (entry, notification: Of(transferEvent, entry.GetValue, localizer)))
            .Where(wanted => wanted.notification != null)
            .Select(wanted => TryAsync(wanted.entry, wanted.notification!))
            .ToList();
        var failures = (await Task.WhenAll(sent).ConfigureAwait(false)).OfType<string>().ToList();
        if (failures.Count > 0)
        {
            throw new HttpRequestException(string.Join("; ", failures));
        }

        // Why it failed, or null when it was sent
        async Task<string?> TryAsync(PluginEntry entry, TransferNotification notification)
        {
            try
            {
                await send(entry, notification, cancellationToken).ConfigureAwait(false);
                return null;
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                return $"{service(entry)} can't be sent: {ex.Message}";
            }
            catch (HttpRequestException ex)
            {
                return ex.Message;
            }
        }
    }

    /// <summary>
    /// <paramref name="json"/> as a request's body, with its length, as some receivers don't read a body sent in chunks.
    /// </summary>
    public static HttpContent JsonOf(JsonNode json) => new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json");

    /// <summary>
    /// Sends <paramref name="request"/> to <paramref name="service"/>.
    /// </summary>
    /// <exception cref="HttpRequestException">It couldn't be reached, or didn't take it</exception>
    public static async Task SendAsync(HttpClient client, string service, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new HttpRequestException($"{service} couldn't be reached: {ex.Message}", ex);
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var moved = response.Headers.Location is { } location && (int)response.StatusCode is >= 300 and < 400
                    ? $", as it's at {new Uri(request.RequestUri!, location).GetLeftPart(UriPartial.Path)} now: change its URL"
                    : "";
                throw new HttpRequestException($"{service} responded with {(int)response.StatusCode} {response.ReasonPhrase}{moved}", null, response.StatusCode);
            }
        }
    }

    /// <summary>
    /// A transfer's name, as the web UI shows it: its one file's, what it was called when it was added, or the last part of
    /// what it transfers.
    /// </summary>
    public static string NameOf(TransferInfo transfer)
    {
        if (transfer.Progress.Files is [var file])
        {
            return file.Name;
        }
        if (transfer.Title is { } title)
        {
            return title;
        }
        var reference = transfer.Reference;
        if (!reference.IsAbsoluteUri)
        {
            return reference.OriginalString;
        }
        var path = Uri.UnescapeDataString(reference.AbsolutePath).TrimEnd('/');
        var name = path[(path.LastIndexOf('/') + 1)..];
        return name.Length > 0 ? name : reference.Host.Length > 0 ? reference.Host : reference.OriginalString;
    }

    private static bool IsOn(Func<string, string?> setting, string key) => string.Equals(setting(key), "true", StringComparison.OrdinalIgnoreCase);
}
