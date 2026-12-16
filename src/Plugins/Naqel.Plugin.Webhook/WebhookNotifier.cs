using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Webhook;

/// <summary>
/// Posts each transfer that completes or fails to the URL the settings name, as JSON: <c>event</c> (<c>completed</c>
/// or <c>failed</c>), <c>title</c> and <c>message</c> in Naqel's language, <c>time</c>, and the <c>transfer</c>: its id,
/// name, link, destination, engine, state and error.
/// </summary>
public sealed class WebhookNotifier(HttpClient client, IPluginSettings settings, IPluginLocalizer localizer) : IJobObserver
{
    /// <inheritdoc />
    public async Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobEvent);
        if (TransferNotification.Of(jobEvent, settings, localizer) is not { } notification || TransferNotification.UrlOf(settings) is not { } url)
        {
            return;
        }
        var job = jobEvent.Job;
        var error = job.Error == null ? null : new JsonObject { ["kind"] = job.Error.Kind.ToString(), ["message"] = job.Error.Message };
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new JsonObject
            {
                ["event"] = notification.Completed ? "completed" : "failed",
                ["title"] = notification.Title,
                ["message"] = notification.Message,
                ["time"] = jobEvent.Time,
                ["transfer"] = new JsonObject
                {
                    ["id"] = job.Id,
                    ["name"] = notification.Name,
                    ["reference"] = job.Reference.OriginalString,
                    ["destination"] = job.Destination.OriginalString,
                    ["engine"] = job.Engine,
                    ["state"] = job.State.ToString(),
                    ["error"] = error
                }
            })
        };
        await TransferNotification.SendAsync(client, "The webhook", request, cancellationToken).ConfigureAwait(false);
    }
}
