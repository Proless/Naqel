using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// Sends requests as a browser signed in to the user's websites does (<see cref="WebsiteAccounts"/>): with the cookies of each
/// site a request goes to, again at each redirect, and with a user name and a password where a server asks for them.
/// </summary>
/// <remarks>
/// It follows redirects as .NET does, which would take the cookies of the first site along to the next. A request with a
/// <c>Cookie</c> or an <c>Authorization</c> of its own is sent with that instead, to its own site alone.
/// </remarks>
internal sealed class WebsiteHandler : DelegatingHandler
{
    private const string CookieHeader = "Cookie";
    private const int MostRedirects = 50;
    private const int MostRemembered = 1_000;

    private readonly WebsiteAccounts _websites;
    // The servers that asked for a user name and a password as they are, which then get them at once, as from a browser
    private readonly ConcurrentDictionary<string, bool> _basic = new(StringComparer.OrdinalIgnoreCase);
    private readonly AsyncLocal<Answer?> _answer = new();

    /// <param name="websites">The websites signed in to</param>
    /// <param name="inner">What sends the requests, following no redirects and keeping no cookies; the network's unless given</param>
    public WebsiteHandler(WebsiteAccounts websites, HttpMessageHandler? inner = null)
    {
        _websites = websites;
        InnerHandler = inner ?? new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AllowAutoRedirect = false,
            UseCookies = false,
            Credentials = new Answers(this)
        };
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var ownSite = WebsiteSignIn.SiteOf(request.RequestUri!.IdnHost);
        var ownCookies = request.Headers.Contains(CookieHeader);
        for (var redirects = 0; ; redirects++)
        {
            var uri = request.RequestUri!;
            // Set here, as what an async method sets is gone once it returns
            _answer.Value = await SignInAsync(request, uri, ownCookies, cancellationToken).ConfigureAwait(false);
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
            {
                await _websites.TakeAsync(uri, cookies, cancellationToken).ConfigureAwait(false);
            }
            if (redirects == MostRedirects || NextOf(uri, response) is not { } next)
            {
                return response;
            }
            response.Dispose();
            request.RequestUri = next;
            request.Headers.Authorization = null;
            if (ownCookies && !WebsiteCookies.IsWithin(next.IdnHost, ownSite))
            {
                request.Headers.Remove(CookieHeader);
                ownCookies = false;
            }
            if (request.Method == HttpMethod.Post && response.StatusCode is HttpStatusCode.MultipleChoices or HttpStatusCode.Moved or HttpStatusCode.Found
                || response.StatusCode == HttpStatusCode.SeeOther && request.Method != HttpMethod.Get && request.Method != HttpMethod.Head)
            {
                request.Method = HttpMethod.Get;
                request.Content = null;
                request.Headers.TransferEncodingChunked = null;
            }
        }
    }

    /// <returns>What to answer a server that asks for a user name and a password, or <c>null</c> for nothing</returns>
    private async Task<Answer?> SignInAsync(HttpRequestMessage request, Uri uri, bool ownCookies, CancellationToken cancellationToken)
    {
        var (cookies, password) = await _websites.ForAsync(uri, cancellationToken).ConfigureAwait(false);
        if (!ownCookies)
        {
            request.Headers.Remove(CookieHeader);
            if (cookies != null)
            {
                request.Headers.TryAddWithoutValidation(CookieHeader, cookies);
            }
        }
        if (password == null || request.Headers.Authorization != null)
        {
            return null;
        }
        // An upload would have to be sent twice, which it can't always
        var atOnce = _basic.ContainsKey(uri.Authority) || request.Content != null;
        if (atOnce)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{password.UserName}:{password.Password}")));
        }
        return new Answer(uri, password, atOnce);
    }

    // Where a response redirects to, if it does, but never from https to http
    private static Uri? NextOf(Uri uri, HttpResponseMessage response)
    {
        if (response.StatusCode is not (HttpStatusCode.MultipleChoices or HttpStatusCode.Moved or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect) || response.Headers.Location is not { } location)
        {
            return null;
        }
        var next = location.IsAbsoluteUri ? location : new Uri(uri, location);
        if (next.Scheme != Uri.UriSchemeHttps && (next.Scheme != Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return null;
        }
        return uri.Fragment.Length > 0 && next.Fragment.Length == 0 ? new UriBuilder(next) { Fragment = uri.Fragment }.Uri : next;
    }

    // The user name and password for the request being sent, and whether it has them already
    private sealed record Answer(Uri Uri, NetworkCredential Password, bool Sent);

    // .NET asks for them once a server does, in the flow of the request
    private sealed class Answers(WebsiteHandler handler) : ICredentials
    {
        public NetworkCredential? GetCredential(Uri uri, string authType)
        {
            if (handler._answer.Value is not { } answer || !uri.Authority.Equals(answer.Uri.Authority, StringComparison.OrdinalIgnoreCase) || uri.Scheme != answer.Uri.Scheme)
            {
                return null;
            }
            if (authType.Equals("Digest", StringComparison.OrdinalIgnoreCase))
            {
                return answer.Password;
            }
            if (!authType.Equals("Basic", StringComparison.OrdinalIgnoreCase) || answer.Sent)
            {
                return null;
            }
            if (handler._basic.Count >= MostRemembered)
            {
                handler._basic.Clear();
            }
            handler._basic[uri.Authority] = true;
            return answer.Password;
        }
    }
}
