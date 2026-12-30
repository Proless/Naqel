using System.Buffers;
using Naqel.Http;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// HTTP, which Naqel does itself: the transfers of <c>http:</c> and <c>https:</c> links, and the downloads plugins ask it for.
/// </summary>
internal sealed class AppHttp : IDisposable
{
    private static readonly SearchValues<char> Printable = SearchValues.Create([.. Enumerable.Range(' ', '~' - ' ' + 1).Select(code => (char)code)]);

    private readonly HttpTransport _transport;

    /// <param name="userAgent">The User-Agent the user set, asked before each request, or <c>null</c> for Naqel's own</param>
    /// <param name="websites">The websites the user signed in to, which it's signed in to too</param>
    /// <param name="handler">What sends the requests; the network's unless given</param>
    public AppHttp(Func<string?> userAgent, WebsiteAccounts websites, HttpMessageHandler? handler = null)
    {
        _transport = new HttpTransport(new HttpClient(new WebsiteHandler(websites, handler)) { Timeout = Timeout.InfiniteTimeSpan }, disposeClient: true)
        {
            UserAgent = null,
            ConfigureRequest = (request, _) =>
            {
                request.Headers.TryAddWithoutValidation("User-Agent", userAgent() ?? HttpTransport.DefaultUserAgent);
                return Task.CompletedTask;
            }
        };
        Downloads = new HttpDownloads(_transport);
        // Describing every link costs a request each; the engine describes a single file itself when it needs its name
        Resolver = new TransferResolver { Sources = new HttpSourceResolver(_transport, describe: false), Targets = new HttpTargetResolver(_transport), Role = ResolverRole.Protocol };
    }

    /// <summary>Takes the links and upload addresses that no plugin's site does.</summary>
    public TransferResolver Resolver { get; }

    /// <summary>What downloads for the plugins.</summary>
    public IDownloads Downloads { get; }

    /// <summary>Whether a request can carry <paramref name="userAgent"/>.</summary>
    public static bool IsUserAgent(string userAgent) => userAgent.Length <= 1_000 && !string.IsNullOrWhiteSpace(userAgent) && !userAgent.AsSpan().ContainsAnyExcept(Printable);

    public void Dispose() => _transport.Dispose();
}
