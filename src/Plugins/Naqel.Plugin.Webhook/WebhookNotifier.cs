using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Naqel.Plugin.Notifications;
using Naqel.Plugins;

namespace Naqel.Plugin.Webhook;

/// <summary>
/// Posts each transfer that completes or fails to each webhook that wants it, as JSON: <c>event</c> (<c>completed</c>
/// or <c>failed</c>), <c>title</c> and <c>message</c> in Naqel's language, <c>time</c>, the <c>webhook</c>'s name, and
/// the <c>transfer</c>: its id, name, link, destination, engine, state and error. The request's User-Agent is Naqel
/// and its version, and <c>X-Naqel-Event</c> is the event, too.
/// </summary>
public sealed class WebhookNotifier(HttpClient client, IPluginEntries webhooks, IPluginLocalizer localizer, IAppEnvironment environment) : IJobObserver
{
    /// <summary>
    /// Whether <paramref name="header"/> can be sent with the JSON: a header's name, and not one of the content's
    /// own, such as Content-Type.
    /// </summary>
    public static bool CanSend(string header)
    {
        using var request = new HttpRequestMessage();
        return header.Length > 0 && request.Headers.TryAddWithoutValidation(header, "");
    }

    /// <inheritdoc />
    /// <exception cref="HttpRequestException">One or more webhooks couldn't be reached or didn't take it; the others
    /// got it</exception>
    public async Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobEvent);
        var sent = webhooks.OfKind(WebhookPlugin.Kind)
            .Select(webhook => (webhook, notification: TransferNotification.Of(jobEvent, webhook.GetValue, localizer)))
            .Where(wanted => wanted.notification != null)
            .Select(wanted => SendAsync(wanted.webhook, wanted.notification!, cancellationToken))
            .ToList();
        var failures = (await Task.WhenAll(sent).ConfigureAwait(false)).OfType<string>().ToList();
        if (failures.Count > 0)
        {
            throw new HttpRequestException(string.Join("; ", failures));
        }
    }

    // Why it failed, or null when it was sent
    private async Task<string?> SendAsync(PluginEntry webhook, TransferNotification notification, CancellationToken cancellationToken)
    {
        var service = $"The webhook {webhook.Name}";
        try
        {
            var url = TransferNotification.UrlOf(webhook.GetValue) ?? throw new ArgumentException("It has no URL");
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = TransferNotification.JsonOf(Payload(webhook, notification)) };
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Naqel", environment.Version));
            request.Headers.Add("X-Naqel-Event", notification.Completed ? "completed" : "failed");
            SignIn(request, webhook);
            await TransferNotification.SendAsync(client, service, request, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
        {
            return $"{service} can't be sent: {ex.Message}";
        }
        catch (HttpRequestException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// The JSON a webhook gets for a transfer.
    /// </summary>
    private static JsonObject Payload(PluginEntry webhook, TransferNotification notification)
    {
        var job = notification.Event.Job;
        return new JsonObject
        {
            ["event"] = notification.Completed ? "completed" : "failed",
            ["title"] = notification.Title,
            ["message"] = notification.Message,
            ["time"] = notification.Event.Time,
            ["webhook"] = webhook.Name,
            ["transfer"] = new JsonObject
            {
                ["id"] = job.Id,
                ["name"] = notification.Name,
                ["reference"] = job.Reference.OriginalString,
                ["destination"] = job.Destination.OriginalString,
                ["engine"] = job.Engine,
                ["state"] = job.State.ToString(),
                ["error"] = job.Error == null ? null : new JsonObject { ["kind"] = job.Error.Kind.ToString(), ["message"] = job.Error.Message }
            }
        };
    }

    private static void SignIn(HttpRequestMessage request, PluginEntry webhook)
    {
        switch (webhook.GetValue(WebhookPlugin.AuthenticationSetting))
        {
            case "bearer":
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", webhook.GetValue(WebhookPlugin.TokenSetting) ?? "");
                break;
            case "basic":
                var credentials = $"{webhook.GetValue(WebhookPlugin.UserSetting)}:{webhook.GetValue(WebhookPlugin.PasswordSetting)}";
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials)));
                break;
            case "header":
                var header = webhook.GetValue(WebhookPlugin.HeaderSetting) ?? "";
                if (!CanSend(header))
                {
                    throw new ArgumentException($"{header} can't be a header of the request");
                }
                request.Headers.Add(header, webhook.GetValue(WebhookPlugin.HeaderValueSetting) ?? "");
                break;
        }
    }
}
