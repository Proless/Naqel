using System.Net;

namespace Naqel.Client;

/// <summary>
/// A server's access, as a client sees it.
/// </summary>
/// <param name="PasswordSet">Whether the server has a password; without one, anyone who reaches it can use it</param>
/// <param name="Allowed">Whether this client may use it: it has no password, or the client's API key is one of its</param>
public sealed record ServerAccessInfo(bool PasswordSet, bool Allowed);

/// <summary>
/// A new API key, with the key itself, which the server shows only once.
/// </summary>
/// <param name="Id">The key's id, to remove it by</param>
/// <param name="Name">What it's for</param>
/// <param name="Key">The key, to send as <c>Authorization: Bearer</c>, or as <see cref="NaqelClientOptions.ApiKey"/></param>
public sealed record NewApiKeyInfo(string Id, string Name, string Key);

/// <summary>A sign-in link's path on the server.</summary>
internal sealed record SignInLinkInfo(string Url);

/// <summary>
/// Keeps the cookies a server sets and sends them back, for the few requests that sign in with the password.
/// </summary>
internal sealed class CookieHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private readonly CookieContainer _cookies = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        if (_cookies.GetCookieHeader(uri) is { Length: > 0 } header)
        {
            request.Headers.Add("Cookie", header);
        }
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var cookie in cookies)
            {
                _cookies.SetCookies(uri, cookie);
            }
        }
        return response;
    }
}
