using System.Text.Json.Nodes;
using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Ntfy;

/// <summary>
/// Publishes a notification to each topic that wants it, as JSON to the topic's server, so its title and message may
/// be in any language, which ntfy's headers can't carry: the topic is the URL's last part.
/// </summary>
public sealed class NtfyNotifier(HttpClient client, IPluginEntries topics, IPluginLocalizer localizer) : ITransferObserver
{
    /// <inheritdoc />
    /// <exception cref="HttpRequestException">One or more topics couldn't be reached or didn't take it; the others got
    /// it</exception>
    public Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken) =>
        TransferNotification.SendToEachAsync(transferEvent, topics.OfKind(NtfyPlugin.Kind), localizer, Service,
            (topic, notification, cancellation) => PublishAsync(topic.GetValue, Service(topic), notification.Title, notification.Message, notification.Completed, cancellation),
            cancellationToken);

    /// <summary>
    /// Publishes a test notification to a topic with <paramref name="values"/>, its settings as they're typed, saved or
    /// not, and says so, in Naqel's language.
    /// </summary>
    /// <exception cref="ArgumentException">Its URL isn't one, or names no topic</exception>
    /// <exception cref="HttpRequestException">ntfy couldn't be reached, or didn't take it</exception>
    public async Task<string> SendTestAsync(IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var (title, message) = TransferNotification.Test(localizer);
        await PublishAsync(key => values.GetValueOrDefault(key), "ntfy", title, message, completed: true, cancellationToken).ConfigureAwait(false);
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
            throw new ArgumentException(localizer.Format("noTopic", "{url} doesn't contain a topic", new Dictionary<string, object?> { ["url"] = url.OriginalString }));
        }
        return (topic, new Uri(url, path[..(slash + 1)]));
    }

    private static string Service(PluginEntry topic) => $"The ntfy topic {topic.Name}";

    private async Task PublishAsync(Func<string, string?> setting, string service, string title, string message, bool completed, CancellationToken cancellationToken)
    {
        var (topic, server) = TopicOf(TransferNotification.UrlOf(setting, localizer), localizer);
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
        await TransferNotification.SendAsync(client, service, request, cancellationToken).ConfigureAwait(false);
    }
}
