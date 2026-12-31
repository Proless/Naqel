using Naqel.Http;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The plugins' sources over HTTP (<see cref="IHttpSources"/>), which <c>Naqel.Http</c> reads.
/// </summary>
/// <param name="transport">What sends the requests</param>
public sealed class HttpSources(HttpTransport transport) : IHttpSources
{
    // By these the source asks for its parts and knows what it got
    private static readonly HashSet<string> Reserved = new(["Range", "If-Range", "Accept-Encoding"], StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public ILinkedSource SourceOf(Uri link, HttpLinkOptions? options = null)
    {
        options ??= new HttpLinkOptions();
        var sender = transport;
        if (options.Headers.Count > 0)
        {
            Dictionary<string, string> headers = new(options.Headers, StringComparer.OrdinalIgnoreCase);
            Check(headers);
            sender = new HttpTransport(transport.Client)
            {
                UserAgent = headers.ContainsKey("User-Agent") ? null : transport.UserAgent,
                ConfigureRequest = async (request, cancellationToken) =>
                {
                    if (transport.ConfigureRequest != null)
                    {
                        await transport.ConfigureRequest(request, cancellationToken).ConfigureAwait(false);
                    }
                    foreach (var (name, value) in headers)
                    {
                        request.Headers.Remove(name);
                        request.Headers.TryAddWithoutValidation(name, value);
                    }
                }
            };
        }
        return sender.Get(link, new HttpSourceOptions { Identity = options.Identity, Name = options.Name, Refresh = options.Refresh });
    }

    // Said to the plugin when it asks, not once a transfer runs without them
    private static void Check(Dictionary<string, string> headers)
    {
        using var request = new HttpRequestMessage();
        foreach (var (name, value) in headers)
        {
            if (Reserved.Contains(name))
            {
                throw new ArgumentException($"Naqel sets the header {name} itself");
            }
            if (value.AsSpan().ContainsAny('\r', '\n') || !request.Headers.TryAddWithoutValidation(name, value))
            {
                throw new ArgumentException($"{name} isn't a header a request can have");
            }
        }
    }
}
