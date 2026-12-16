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
        if (TransferNotification.Of(jobEvent, settings.GetValue, localizer) is not { } notification || TransferNotification.UrlOf(settings.GetValue, localizer) is not { } url)
        {
            return;
        }
        await PublishAsync(url, settings.GetValue, notification.Title, notification.Message, notification.Completed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Publishes a test notification with <paramref name="values"/>, the settings as they're typed, saved or not, and
    /// says so, in Naqel's language.
    /// </summary>
    /// <exception cref="ArgumentException">There's no topic, or it isn't one</exception>
    /// <exception cref="HttpRequestException">ntfy couldn't be reached, or didn't take it</exception>
    public async Task<string> SendTestAsync(IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var url = TransferNotification.TestUrlOf(values, localizer);
        var (title, message) = TransferNotification.Test(localizer);
        await PublishAsync(url, key => values.GetValueOrDefault(key), title, message, completed: true, cancellationToken).ConfigureAwait(false);
        return TransferNotification.Sent(localizer);
    }

    /// <summary>
    /// The topic <paramref name="url"/> names, its last part, and its server's URL.
    /// </summary>
    /// <exception cref="ArgumentException">It names no topic, which it says in Naqel's language</exception>
    public static (string Topic, Uri Server) TopicOf(Uri url, IPluginLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(localizer);
        var path = url.AbsolutePath.TrimEnd('/');
        var slash = path.LastIndexOf('/');
        var topic = Uri.UnescapeDataString(path[(slash + 1)..]);
        if (topic.Length == 0)
        {
            throw new ArgumentException(localizer.Format("noTopic", "{url} names no topic", new Dictionary<string, object?> { ["url"] = url.OriginalString }));
        }
        return (topic, new Uri(url, path[..(slash + 1)]));
    }

    private async Task PublishAsync(Uri url, Func<string, string?> setting, string title, string message, bool completed, CancellationToken cancellationToken)
    {
        var (topic, server) = TopicOf(url, localizer);
        using var request = new HttpRequestMessage(HttpMethod.Post, server)
        {
            Content = TransferNotification.JsonOf(new JsonObject
            {
                ["topic"] = topic,
                ["title"] = title,
                ["message"] = message,
                ["tags"] = new JsonArray(completed ? "white_check_mark" : "x"),
                ["priority"] = completed ? 3 : 4
            })
        };
        if (TransferNotification.ValueOf(setting, NtfyPlugin.TokenSetting) is { } token)
        {
            request.Headers.Authorization = new("Bearer", token);
        }
        await TransferNotification.SendAsync(client, "ntfy", request, cancellationToken).ConfigureAwait(false);
    }
}
