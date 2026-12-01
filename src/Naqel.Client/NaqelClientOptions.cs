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
}
