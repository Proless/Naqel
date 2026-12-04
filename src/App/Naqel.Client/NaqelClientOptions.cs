namespace Naqel.Client;

/// <summary>
/// How a <see cref="NaqelClient"/> reaches its server.
/// </summary>
public sealed class NaqelClientOptions
{
    /// <summary>
    /// Makes the handler that sends the client's requests, such as one with its own certificate checks, or a test
    /// server's; <c>null</c> for the default. With a handler of its own, the events come over server-sent events or
    /// long polling, as WebSockets don't go through a handler.
    /// </summary>
    public Func<HttpMessageHandler>? CreateHandler { get; init; }

    /// <summary>
    /// One of the server's API keys, for a server with a password, sent with every request; <c>null</c> for a server
    /// without one. Without a valid key, such a server's operations fail with
    /// <see cref="Contracts.NaqelErrorCode.Unauthorized"/>.
    /// </summary>
    public string? ApiKey { get; init; }

    // Only for signing in with the password, to make an API key
    internal bool KeepCookies { get; init; }
}
