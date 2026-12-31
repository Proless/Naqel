using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Naqel.Contracts;

namespace Naqel.Client;

/// <summary>
/// Sends the operations to the server's REST API, and turns its problem details back into the
/// <see cref="NaqelException"/> the server threw.
/// </summary>
internal sealed class ServerApi(HttpClient http, Func<Task> beforeSending)
{
    /// <summary>
    /// One segment of a path, such as a transfer's id, escaped. One that's empty, <c>.</c> or <c>..</c> would make another path of
    /// it, such as the location's own of its trash's, and nothing on the server has it as its name or id.
    /// </summary>
    /// <exception cref="NaqelException">It isn't a segment (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    public static string Segment(string value) =>
        value is "" or "." or ".." ? throw new NaqelException(NaqelErrorCode.NotFound, $"There's no '{value}'") : Uri.EscapeDataString(value);

    /// <summary>A value of a query, such as a folder's path, escaped.</summary>
    public static string Value(string value) => Uri.EscapeDataString(value);

    public async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(method, path, body, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task SendAsync(HttpMethod method, string path, CancellationToken cancellationToken, object? body = null)
    {
        using var response = await SendAsync(method, path, body, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets content without reading it yet, from <paramref name="from"/> on where that's given, unless it's no longer
    /// <paramref name="version"/>: then all of it is what's answered.
    /// </summary>
    /// <returns>The response, whose content is read from its stream, to be disposed of</returns>
    public Task<HttpResponseMessage> OpenAsync(string path, long? from, EntityTagHeaderValue? version, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, path, null, cancellationToken, HttpCompletionOption.ResponseHeadersRead, headers =>
        {
            if (from is { } start)
            {
                headers.Range = new RangeHeaderValue(start, null);
                headers.IfRange = version == null ? null : new RangeConditionHeaderValue(version);
            }
        });

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead, Action<HttpRequestHeaders>? setHeaders = null)
    {
        await beforeSending().ConfigureAwait(false);
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        setHeaders?.Invoke(request.Headers);
        if (body is Stream file)
        {
            request.Content = new StreamContent(file) { Headers = { ContentType = new("application/octet-stream") } };
        }
        else if (body != null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: NaqelJson.Options);
        }
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, completion, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new NaqelException(NaqelErrorCode.Failed, $"Can't reach the Naqel Server at {http.BaseAddress}: {ex.Message}", ex);
        }
        if (!response.IsSuccessStatusCode)
        {
            using (response)
            {
                throw await ErrorOfAsync(response, cancellationToken).ConfigureAwait(false);
            }
        }
        return response;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(NaqelJson.Options, cancellationToken).ConfigureAwait(false)
                ?? throw new NaqelException(NaqelErrorCode.Failed, $"The server returned an empty response to {response.RequestMessage?.RequestUri}");
        }
        catch (JsonException ex)
        {
            throw new NaqelException(NaqelErrorCode.Failed, $"The server returned an unexpected response to {response.RequestMessage?.RequestUri}: {ex.Message}", ex);
        }
    }

    // Only problem details with a code are the server's own errors; anything else, such as a proxy's 404, fails as itself
    private static async Task<NaqelException> ErrorOfAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var what = $"The server responded to {response.RequestMessage?.Method} {response.RequestMessage?.RequestUri} with {(int)response.StatusCode} {response.ReasonPhrase}";
        if (response.Content.Headers.ContentType?.MediaType is "application/problem+json" or "application/json")
        {
            try
            {
                var problem = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
                if (problem.ValueKind == JsonValueKind.Object
                    && problem.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String
                    && Enum.TryParse<NaqelErrorCode>(code.GetString(), out var parsed))
                {
                    var detail = problem.TryGetProperty("detail", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
                    var service = problem.TryGetProperty("service", out var named) && named.ValueKind == JsonValueKind.String ? named.GetString() : null;
                    // The message's key and arguments, where the server's error has them, so a UI can word it
                    if (problem.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String)
                    {
                        var arguments = problem.TryGetProperty("arguments", out var values) && values.ValueKind == JsonValueKind.Object
                            ? values.EnumerateObject().ToDictionary(value => value.Name, value => value.Value.GetString() ?? "", StringComparer.Ordinal)
                            : [];
                        return new NaqelException(parsed, detail ?? what) { Key = key.GetString(), Arguments = arguments, Service = service };
                    }
                    return new NaqelException(parsed, detail ?? what) { Service = service };
                }
            }
            catch (JsonException)
            {
                // Not problem details after all
            }
        }
        return new NaqelException(NaqelErrorCode.Failed, what);
    }
}
