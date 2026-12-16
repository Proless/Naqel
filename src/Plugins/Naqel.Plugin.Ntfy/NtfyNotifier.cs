using System.Text.Json.Nodes;
using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Ntfy;

/// <summary>
/// Publishes a notification to the ntfy topic the settings name, as JSON to the topic's server, so its title and
/// message may be in any language, which ntfy's headers can't carry: the topic is the URL's last part.
/// </summary>
public sealed class NtfyNotifier(HttpClient client, IPluginSettings settings, IPluginLocalizer localizer) : IJobObserver
{
    /// <inheritdoc />
    public async Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobEvent);
        if (TransferNotification.Of(jobEvent, settings.GetValue, localizer) is not { } notification || TransferNotification.UrlOf(settings.GetValue) is not { } url)
        {
            return;
        }
        var path = url.AbsolutePath.TrimEnd('/');
        var slash = path.LastIndexOf('/');
        var topic = Uri.UnescapeDataString(path[(slash + 1)..]);
        if (topic.Length == 0)
        {
            throw new ArgumentException($"{url} names no topic");
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(url, path[..(slash + 1)]))
        {
            Content = TransferNotification.JsonOf(new JsonObject
            {
                ["topic"] = topic,
                ["title"] = notification.Title,
                ["message"] = notification.Message,
                ["tags"] = new JsonArray(notification.Completed ? "white_check_mark" : "x"),
                ["priority"] = notification.Completed ? 3 : 4
            })
        };
        if (TransferNotification.ValueOf(settings.GetValue, NtfyPlugin.TokenSetting) is { } token)
        {
            request.Headers.Authorization = new("Bearer", token);
        }
        await TransferNotification.SendAsync(client, "ntfy", request, cancellationToken).ConfigureAwait(false);
    }
}
