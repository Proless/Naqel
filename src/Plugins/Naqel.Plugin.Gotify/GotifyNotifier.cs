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
        if (TransferNotification.Of(jobEvent, settings.GetValue, localizer) is not { } notification || TransferNotification.UrlOf(settings.GetValue, localizer) is not { } server)
        {
            return;
        }
        await PostAsync(server, settings.GetValue, notification.Title, notification.Message, notification.Completed ? 5 : 8, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a test notification with <paramref name="values"/>, the settings as they're typed, saved or not, and says so, in
    /// Naqel's language.
    /// </summary>
    /// <exception cref="ArgumentException">There's no server, or its URL isn't one</exception>
    /// <exception cref="HttpRequestException">Gotify couldn't be reached, or didn't take it</exception>
    public async Task<string> SendTestAsync(IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var server = TransferNotification.TestUrlOf(values, localizer);
        var (title, message) = TransferNotification.Test(localizer);
        await PostAsync(server, key => values.GetValueOrDefault(key), title, message, 5, cancellationToken).ConfigureAwait(false);
        return TransferNotification.Sent(localizer);
    }

    private async Task PostAsync(Uri server, Func<string, string?> setting, string title, string message, int priority, CancellationToken cancellationToken)
    {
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
        await TransferNotification.SendAsync(client, "Gotify", request, cancellationToken).ConfigureAwait(false);
    }
}
