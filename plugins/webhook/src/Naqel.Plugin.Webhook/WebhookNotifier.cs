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
public sealed class WebhookNotifier(HttpClient client, IPluginEntries webhooks, IPluginLocalizer localizer, IAppEnvironment environment) : ITransferObserver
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
        return localizer.Format("notAHeader", "“{header}” isn't a valid header name", new Dictionary<string, object?> { ["header"] = header });
    }

    /// <inheritdoc />
    /// <exception cref="HttpRequestException">One or more webhooks couldn't be reached or didn't take it; the others
    /// got it</exception>
    public Task OnEventAsync(TransferEvent transferEvent, CancellationToken cancellationToken) =>
        TransferNotification.SendToEachAsync(transferEvent, webhooks.OfKind(WebhookPlugin.Kind), localizer, Service,
            (webhook, notification, cancellation) => PostAsync(webhook.GetValue, Service(webhook), Payload(webhook, notification),
                notification.Completed ? "completed" : "failed", cancellation),
            cancellationToken);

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

    private static string Service(PluginEntry webhook) => $"The webhook {webhook.Name}";

    private async Task PostAsync(Func<string, string?> setting, string service, JsonObject payload, string kind, CancellationToken cancellationToken)
    {
        var url = TransferNotification.UrlOf(setting, localizer);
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
        var transfer = notification.Event.Transfer;
        return new JsonObject
        {
            ["event"] = notification.Completed ? "completed" : "failed",
            ["title"] = notification.Title,
            ["message"] = notification.Message,
            ["time"] = notification.Event.Time,
            ["webhook"] = webhook.Name,
            ["transfer"] = new JsonObject
            {
                ["id"] = transfer.Id,
                ["name"] = notification.Name,
                ["type"] = transfer.Type.ToString(),
                ["source"] = transfer.Source.OriginalString,
                ["destination"] = transfer.Destination.OriginalString,
                ["engine"] = transfer.Engine,
                ["state"] = transfer.State.ToString(),
                ["error"] = transfer.Error == null ? null : new JsonObject { ["kind"] = transfer.Error.Kind.ToString(), ["message"] = transfer.Error.Message }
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
