using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Http;

/// <summary>
/// The HTTP client and request settings that HTTP sources share.
/// </summary>
/// <remarks>
/// Timeouts and retries belong to the transfer, so the client should have <see cref="HttpClient.Timeout"/> set to
/// <see cref="Timeout.InfiniteTimeSpan"/>; <see cref="Default"/> does. A URL with a user name and password in it, such as
/// <c>https://me:secret@example.com/file</c>, signs in with them by HTTP basic authentication, to that server alone and unless
/// <see cref="ConfigureRequest"/> signs in itself; they're left out of what a source or target says about itself, such as its identity.
/// </remarks>
public sealed class HttpTransport : IDisposable
{
    private const string DefaultFormField = "file";

    // A long-lived client that still notices DNS changes, because pooled connections are replaced every few minutes
    private static readonly Lazy<HttpTransport> SharedTransport = new(() => new HttpTransport(
        new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan }));

    private readonly bool _disposeClient;

    /// <summary>
    /// Uses <paramref name="client"/> for every request.
    /// </summary>
    /// <param name="client">The client to send requests with</param>
    /// <param name="disposeClient">Whether disposing the transport disposes the client</param>
    public HttpTransport(HttpClient client, bool disposeClient = false)
    {
        Client = client ?? throw new ArgumentNullException(nameof(client));
        _disposeClient = disposeClient;
    }

    /// <summary>
    /// A transport with a shared <see cref="HttpClient"/> and no extra settings.
    /// </summary>
    public static HttpTransport Default => SharedTransport.Value;

    /// <summary>
    /// The <c>User-Agent</c> of this library, the operating system and the runtime.
    /// </summary>
    public static string DefaultUserAgent
    {
        get
        {
            var assembly = typeof(HttpTransport).Assembly.GetName();
            var comment = $"{RuntimeInformation.OSDescription}; {RuntimeInformation.OSArchitecture}; {RuntimeInformation.FrameworkDescription}";
            return $"{assembly.Name}/{assembly.Version?.ToString(3)} ({comment})";
        }
    }

    /// <summary>
    /// The client requests are sent with.
    /// </summary>
    public HttpClient Client { get; }

    /// <summary>
    /// The <c>User-Agent</c> header sent with every request, or <c>null</c> to send none.
    /// </summary>
    public string? UserAgent { get; init; } = DefaultUserAgent;

    /// <summary>
    /// Changes every request before it is sent, for example to add authentication or other headers.
    /// </summary>
    public Func<HttpRequestMessage, CancellationToken, Task>? ConfigureRequest { get; init; }

    /// <summary>
    /// A <see cref="ConfigureRequest"/> that adds HTTP basic authentication.
    /// </summary>
    public static Func<HttpRequestMessage, CancellationToken, Task> BasicAuthentication(string userName, string password)
    {
        var credentials = Basic(userName, password);
        return (request, _) =>
        {
            request.Headers.Authorization = credentials;
            return Task.CompletedTask;
        };
    }

    /// <summary>
    /// A source that downloads <paramref name="uri"/> with this transport.
    /// </summary>
    public HttpSource Get(Uri uri) => new(this, uri);

    /// <summary>
    /// A source that downloads <paramref name="uri"/> with this transport.
    /// </summary>
    public HttpSource Get(string uri) => Get(ToUri(uri));

    /// <summary>
    /// A source that downloads <paramref name="uri"/> with this transport, and describes and finds the content as
    /// <paramref name="options"/> say, such as with a stable identity and a way to refresh an expired link.
    /// </summary>
    public HttpSource Get(Uri uri, HttpSourceOptions options) => new(this, uri, options ?? throw new ArgumentNullException(nameof(options)));

    /// <summary>
    /// A target that uploads the content as the body of a <c>PUT</c> request to <paramref name="uri"/>.
    /// </summary>
    public HttpTarget Put(Uri uri) => new(this, uri, HttpMethod.Put, formField: null);

    /// <summary>
    /// A target that uploads the content as the body of a <c>PUT</c> request to <paramref name="uri"/>.
    /// </summary>
    public HttpTarget Put(string uri) => Put(ToUri(uri));

    /// <summary>
    /// A target that uploads the content as the body of a <c>POST</c> request to <paramref name="uri"/>.
    /// </summary>
    public HttpTarget Post(Uri uri) => new(this, uri, HttpMethod.Post, formField: null);

    /// <summary>
    /// A target that uploads the content as the body of a <c>POST</c> request to <paramref name="uri"/>.
    /// </summary>
    public HttpTarget Post(string uri) => Post(ToUri(uri));

    /// <summary>
    /// A target that uploads the content as the <c>file</c> field of a <c>multipart/form-data</c> <c>POST</c>, like an HTML form.
    /// </summary>
    /// <param name="uri">Where to post the form</param>
    public HttpTarget PostForm(Uri uri) => PostForm(uri, DefaultFormField);

    /// <summary>
    /// A target that uploads the content as a file field of a <c>multipart/form-data</c> <c>POST</c>, like an HTML form.
    /// </summary>
    /// <param name="uri">Where to post the form</param>
    /// <param name="fieldName">The name of the form field that holds the file</param>
    public HttpTarget PostForm(Uri uri, string fieldName) => new(this, uri, HttpMethod.Post, fieldName ?? throw new ArgumentNullException(nameof(fieldName)));

    /// <summary>
    /// A target that uploads the content as the <c>file</c> field of a <c>multipart/form-data</c> <c>POST</c>, like an HTML form.
    /// </summary>
    /// <param name="uri">Where to post the form</param>
    public HttpTarget PostForm(string uri) => PostForm(ToUri(uri), DefaultFormField);

    /// <summary>
    /// A target that uploads the content as a file field of a <c>multipart/form-data</c> <c>POST</c>, like an HTML form.
    /// </summary>
    /// <param name="uri">Where to post the form</param>
    /// <param name="fieldName">The name of the form field that holds the file</param>
    public HttpTarget PostForm(string uri, string fieldName) => PostForm(ToUri(uri), fieldName);

    private static Uri ToUri(string uri) => new(uri ?? throw new ArgumentNullException(nameof(uri)));

    /// <summary>
    /// Disposes the client when the transport owns it.
    /// </summary>
    public void Dispose()
    {
        if (_disposeClient)
        {
            Client.Dispose();
        }
    }

    /// <summary>A URL without the user name and password in it.</summary>
    internal static Uri WithoutSignIn(Uri uri) => uri.UserInfo.Length == 0 ? uri
        : new Uri(uri.GetComponents(UriComponents.AbsoluteUri & ~UriComponents.UserInfo, UriFormat.UriEscaped));

    private static AuthenticationHeaderValue Basic(string userName, string password) =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{userName}:{password}")));

    internal static void EnsureHttpScheme(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || !(uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"'{uri}' isn't an absolute http or https URL", nameof(uri));
        }
    }

    /// <summary>
    /// Sends a request the way Naqel's own sources and targets do: with <see cref="UserAgent"/> and
    /// <see cref="ConfigureRequest"/> applied, returning once the response headers have arrived, and with a failure
    /// to get a response turned into a transient <see cref="HttpTransferException"/>. Packages for particular services
    /// use it for their own API calls, such as listing a folder or starting an upload session.
    /// </summary>
    /// <remarks>
    /// Any status comes back as a response; <see cref="HttpTransferException.FromResponse(HttpResponseMessage, TransferSide)"/>
    /// turns an unsuccessful one into an error. The caller disposes the response, which also ends reading its body.
    /// </remarks>
    /// <param name="request">The request to send</param>
    /// <param name="side">The side of the transfer the request is for, for errors</param>
    /// <param name="cancellationToken">Stops the request</param>
    /// <exception cref="HttpTransferException">No response arrived, such as after a DNS failure or a reset connection</exception>
    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, TransferSide side, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (UserAgent != null)
        {
            request.Headers.UserAgent.TryParseAdd(UserAgent);
        }
        if (ConfigureRequest != null)
        {
            await ConfigureRequest(request, cancellationToken).ConfigureAwait(false);
        }
        if (request.RequestUri is { IsAbsoluteUri: true, UserInfo.Length: > 0 } link)
        {
            var signIn = link.UserInfo.Split([':'], 2);
            request.Headers.Authorization ??= Basic(Uri.UnescapeDataString(signIn[0]), signIn.Length > 1 ? Uri.UnescapeDataString(signIn[1]) : "");
            request.RequestUri = WithoutSignIn(link);
        }

        try
        {
            return await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new HttpTransferException(ex.Message, TransferErrorKind.Network, isTransient: true, side, request.Method, request.RequestUri!, statusCode: ex.StatusCode, innerException: ex);
        }
    }
}
