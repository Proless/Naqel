using System.Text.Json.Nodes;
using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Gotify;

/// <summary>
/// Sends a notification to each Gotify server that wants it, through its message API, with its app's token.
/// </summary>
public sealed class GotifyNotifier(HttpClient client, IPluginEntries servers, IPluginLocalizer localizer) : ITransferObserver
{
    /// <inheritdoc />
    /// <exception cref="HttpRequestException">One or more servers couldn't be reached or didn't take it; the others got
    /// it</exception>
    public Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken) =>
        TransferNotification.SendToEachAsync(transferEvent, servers.OfKind(GotifyPlugin.Kind), localizer, Service,
            (server, notification, cancellation) =>
                PostAsync(server.GetValue, Service(server), notification.Title, notification.Message, notification.Completed ? 5 : 8, cancellation),
            cancellationToken);

    /// <summary>
    /// Sends a test notification to a server with <paramref name="values"/>, its settings as they're typed, saved or
    /// not, and says so, in Naqel's language.
    /// </summary>
    /// <exception cref="ArgumentException">Its URL isn't one</exception>
    /// <exception cref="HttpRequestException">Gotify couldn't be reached, or didn't take it</exception>
    public async Task<string> SendTestAsync(IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var (title, message) = TransferNotification.Test(localizer);
        await PostAsync(key => values.GetValueOrDefault(key), "Gotify", title, message, 5, cancellationToken).ConfigureAwait(false);
        return TransferNotification.Sent(localizer);
    }

    private static string Service(PluginEntry server) => $"The Gotify server {server.Name}";

    private async Task PostAsync(Func<string, string?> setting, string service, string title, string message, int priority, CancellationToken cancellationToken)
    {
        var server = TransferNotification.UrlOf(setting, localizer);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(server.AbsoluteUri.TrimEnd('/') + "/message"))
        {
            Content = TransferNotification.JsonOf(new JsonObject
            {
                ["title"] = title,
                ["message"] = message,
                ["priority"] = priority
            })
        };
        request.Headers.Add("X-Gotify-Key", TransferNotification.ValueOf(setting, GotifyPlugin.TokenSetting) ?? "");
        await TransferNotification.SendAsync(client, service, request, cancellationToken).ConfigureAwait(false);
    }
}
