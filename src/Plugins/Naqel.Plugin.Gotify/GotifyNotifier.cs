using System.Text.Json.Nodes;
using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Gotify;

/// <summary>
/// Sends a notification to the Gotify server the settings name, through its message API, with the app's token.
/// </summary>
public sealed class GotifyNotifier(HttpClient client, IPluginSettings settings, IPluginLocalizer localizer) : IJobObserver
{
    /// <inheritdoc />
    public async Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobEvent);
        if (TransferNotification.Of(jobEvent, settings.GetValue, localizer) is not { } notification || TransferNotification.UrlOf(settings.GetValue) is not { } server)
        {
            return;
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(server.AbsoluteUri.TrimEnd('/') + "/message"))
        {
            Content = TransferNotification.JsonOf(new JsonObject
            {
                ["title"] = notification.Title,
                ["message"] = notification.Message,
                ["priority"] = notification.Completed ? 5 : 8
            })
        };
        request.Headers.Add("X-Gotify-Key", TransferNotification.ValueOf(settings.GetValue, GotifyPlugin.TokenSetting) ?? "");
        await TransferNotification.SendAsync(client, "Gotify", request, cancellationToken).ConfigureAwait(false);
    }
}
