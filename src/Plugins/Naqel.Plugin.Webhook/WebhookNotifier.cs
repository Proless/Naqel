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

    /// <summary>That <paramref name="header"/> can't be sent, in Naqel's language.</summary>
    public static string NotAHeader(string header, IPluginLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer.Format("notAHeader", "{header} can't be a header of the request", new Dictionary<string, object?> { ["header"] = header });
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

    /// <summary>
    /// Sends a test notification to a webhook with <paramref name="values"/>, its settings as they're typed, saved or
    /// not, and says so, in Naqel's language. Its JSON's <c>event</c> is <c>test</c>, and <c>webhook</c> and
    /// <c>transfer</c> are <c>null</c>.
    /// </summary>
    /// <exception cref="ArgumentException">Its URL or header isn't one</exception>
    /// <exception cref="HttpRequestException">It couldn't be reached, or didn't take it</exception>
    public async Task<string> SendTestAsync(IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var (title, message) = TransferNotification.Test(localizer);
        var payload = new JsonObject
        {
            ["event"] = TransferNotification.TestAction,
            ["title"] = title,
            ["message"] = message,
            ["time"] = DateTimeOffset.UtcNow,
            ["webhook"] = null,
            ["transfer"] = null
        };
        await PostAsync(key => values.GetValueOrDefault(key), "The webhook", payload, TransferNotification.TestAction, cancellationToken).ConfigureAwait(false);
        return TransferNotification.Sent(localizer);
    }

    // Why it failed, or null when it was sent
    private async Task<string?> SendAsync(PluginEntry webhook, TransferNotification notification, CancellationToken cancellationToken)
    {
        var service = $"The webhook {webhook.Name}";
        try
        {
            await PostAsync(webhook.GetValue, service, Payload(webhook, notification), notification.Completed ? "completed" : "failed", cancellationToken).ConfigureAwait(false);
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

    private async Task PostAsync(Func<string, string?> setting, string service, JsonObject payload, string kind, CancellationToken cancellationToken)
    {
        var url = TransferNotification.UrlOf(setting, localizer) ?? throw new ArgumentException("It has no URL");
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = TransferNotification.JsonOf(payload) };
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Naqel", environment.Version));
        request.Headers.Add("X-Naqel-Event", kind);
        SignIn(request, setting, localizer);
        await TransferNotification.SendAsync(client, service, request, cancellationToken).ConfigureAwait(false);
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

    private static void SignIn(HttpRequestMessage request, Func<string, string?> webhook, IPluginLocalizer localizer)
    {
        switch (webhook(WebhookPlugin.AuthenticationSetting))
        {
            case "bearer":
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", webhook(WebhookPlugin.TokenSetting) ?? "");
                break;
            case "basic":
                var credentials = $"{webhook(WebhookPlugin.UserSetting)}:{webhook(WebhookPlugin.PasswordSetting)}";
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials)));
                break;
            case "header":
                var header = webhook(WebhookPlugin.HeaderSetting)?.Trim() ?? "";
                if (!CanSend(header))
                {
                    throw new ArgumentException(NotAHeader(header, localizer));
                }
                request.Headers.Add(header, webhook(WebhookPlugin.HeaderValueSetting) ?? "");
                break;
        }
    }
}
