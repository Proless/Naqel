using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Naqel.Plugins;

namespace Naqel.Plugin.Notifications;

/// <summary>
/// Sends a notification when a transfer completes or fails, to each service the settings name, reading them anew for
/// each: ntfy (published as JSON to the topic's server), Gotify (its message API) and a webhook (JSON of its own).
/// </summary>
/// <remarks>
/// A service that fails doesn't keep the others from being told; its failure is thrown afterwards, for Naqel to report.
/// The title and message are in Naqel's language, from the plugin's catalogs; the reason a transfer failed is Naqel's
/// own words, in English.
/// </remarks>
public sealed class Notifier(HttpClient client, IPluginSettings settings, IPluginLocalizer localizer) : IJobObserver
{
    private readonly HttpClient _client = client ?? throw new ArgumentNullException(nameof(client));
    private readonly IPluginSettings _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly IPluginLocalizer _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));

    /// <inheritdoc />
    public async Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobEvent);
        var completed = jobEvent.Kind == JobEventKind.Completed;
        if (!(completed && IsOn(NotificationsPlugin.CompletedSetting)) && !(jobEvent.Kind == JobEventKind.Failed && IsOn(NotificationsPlugin.FailedSetting)))
        {
            return;
        }
        var job = jobEvent.Job;
        var name = NameOf(job);
        var title = completed ? _localizer.Format("completed.title", "Transfer completed") : _localizer.Format("failed.title", "Transfer failed");
        var message = completed || job.Error == null
            ? name
            : _localizer.Format("failed.message", "{name}: {reason}", new Dictionary<string, object?> { ["name"] = name, ["reason"] = job.Error.Message });

        var failures = new List<Exception>();
        foreach (var (service, request) in Requests(jobEvent, name, title, message, failures))
        {
            using (request)
            {
                try
                {
                    using var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        failures.Add(new HttpRequestException($"{service} answered {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode));
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
                {
                    failures.Add(new HttpRequestException($"{service} couldn't be reached: {ex.Message}", ex));
                }
            }
        }
        if (failures.Count == 1)
        {
            throw failures[0];
        }
        if (failures.Count > 1)
        {
            throw new AggregateException("Some notifications couldn't be sent", failures);
        }
    }

    private bool IsOn(string key) => string.Equals(_settings.GetValue(key), "true", StringComparison.OrdinalIgnoreCase);

    private string? ValueOf(string key) => _settings.GetValue(key)?.Trim() is { Length: > 0 } value ? value : null;

    // The request for each service that's set, or the reason one that's set can't be asked
    private IEnumerable<(string Service, HttpRequestMessage Request)> Requests(JobEvent jobEvent, string name, string title, string message, List<Exception> failures)
    {
        var completed = jobEvent.Kind == JobEventKind.Completed;

        if (ValueOf(NotificationsPlugin.NtfyUrlSetting) is { } ntfy && UrlOf("ntfy", ntfy, failures) is { } topicUrl)
        {
            // The topic is the URL's last part; it's published as JSON to the server before it, so the title and
            // message may be in any language, which headers can't
            var path = topicUrl.AbsolutePath.TrimEnd('/');
            var slash = path.LastIndexOf('/');
            var topic = Uri.UnescapeDataString(path[(slash + 1)..]);
            if (topic.Length == 0)
            {
                failures.Add(new ArgumentException($"The ntfy topic's URL {ntfy} names no topic"));
            }
            else
            {
                var request = new HttpRequestMessage(HttpMethod.Post, new Uri(topicUrl, path[..(slash + 1)]))
                {
                    Content = JsonContent.Create(new JsonObject
                    {
                        ["topic"] = topic,
                        ["title"] = title,
                        ["message"] = message,
                        ["tags"] = new JsonArray(completed ? "white_check_mark" : "x"),
                        ["priority"] = completed ? 3 : 4
                    })
                };
                if (ValueOf(NotificationsPlugin.NtfyTokenSetting) is { } token)
                {
                    request.Headers.Authorization = new("Bearer", token);
                }
                yield return ("ntfy", request);
            }
        }

        if (ValueOf(NotificationsPlugin.GotifyUrlSetting) is { } gotify && UrlOf("Gotify", gotify, failures) is { } server)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, new Uri(server.AbsoluteUri.TrimEnd('/') + "/message"))
            {
                Content = JsonContent.Create(new JsonObject { ["title"] = title, ["message"] = message, ["priority"] = completed ? 5 : 8 })
            };
            request.Headers.Add("X-Gotify-Key", ValueOf(NotificationsPlugin.GotifyTokenSetting) ?? "");
            yield return ("Gotify", request);
        }

        if (ValueOf(NotificationsPlugin.WebhookUrlSetting) is { } webhook && UrlOf("The webhook", webhook, failures) is { } hook)
        {
            var job = jobEvent.Job;
            var error = job.Error == null ? null : new JsonObject { ["kind"] = job.Error.Kind.ToString(), ["message"] = job.Error.Message };
            yield return ("The webhook", new HttpRequestMessage(HttpMethod.Post, hook)
            {
                Content = JsonContent.Create(new JsonObject
                {
                    ["event"] = completed ? "completed" : "failed",
                    ["title"] = title,
                    ["message"] = message,
                    ["time"] = jobEvent.Time,
                    ["transfer"] = new JsonObject
                    {
                        ["id"] = job.Id,
                        ["name"] = name,
                        ["reference"] = job.Reference.OriginalString,
                        ["destination"] = job.Destination.OriginalString,
                        ["engine"] = job.Engine,
                        ["state"] = job.State.ToString(),
                        ["error"] = error
                    }
                })
            });
        }
    }

    private static Uri? UrlOf(string service, string value, List<Exception> failures)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
        {
            return url;
        }
        failures.Add(new ArgumentException($"{service}'s URL {value} isn't an http or https URL"));
        return null;
    }

    /// <summary>
    /// A transfer's name, as the web UI shows it: its one file's, or the last part of what it transfers.
    /// </summary>
    public static string NameOf(JobInfo job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.Progress.Files is [var file])
        {
            return file.Name;
        }
        var reference = job.Reference;
        if (!reference.IsAbsoluteUri)
        {
            return reference.OriginalString;
        }
        var path = Uri.UnescapeDataString(reference.AbsolutePath).TrimEnd('/');
        var name = path[(path.LastIndexOf('/') + 1)..];
        return name.Length > 0 ? name : reference.Host.Length > 0 ? reference.Host : reference.OriginalString;
    }
}
