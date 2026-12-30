using System.Net;
using System.Net.Http.Headers;
using Naqel.Http;
using Naqel.Plugins;

namespace Naqel.Manager.Tests;

/// <summary>
/// What plugins download over HTTP with (<see cref="IDownloads"/>), where it adds to <c>Naqel.Http</c>: the plugin's headers.
/// </summary>
public sealed class HttpDownloadsTests
{
    private static readonly Uri Link = new("https://files.test/a.bin");

    [Fact]
    public async Task A_plugins_headers_go_with_every_request_also_to_a_link_that_replaced_an_expired_one()
    {
        var server = new Server();
        using var client = new HttpClient(server);
        using var transport = new HttpTransport(client);
        var source = new HttpDownloads(transport).SourceOf(Link, new DownloadOptions
        {
            Identity = "files:a",
            Name = "Film.mkv",
            Headers = new Dictionary<string, string> { ["referer"] = "https://site.test/", ["User-Agent"] = "Site/1.0" },
            Refresh = _ => Task.FromResult(new Uri("https://files.test/again.bin"))
        });

        var info = await source.GetInfoAsync(TestContext.Current.CancellationToken);

        Assert.Equal(("files:a", "Film.mkv", 3), (info.Identity, info.Name, info.Length));
        Assert.Equal([("/a.bin", "https://site.test/", "Site/1.0"), ("/again.bin", "https://site.test/", "Site/1.0")], server.Asked);
    }

    [Theory]
    [InlineData("range", "bytes=0-1", "Naqel sets the header range itself")]
    [InlineData("Not a header", "1", "Not a header isn't a header a request can have")]
    [InlineData("Referer", "one\r\nCookie: two", "Referer isn't a header a request can have")]
    public void A_header_that_cant_be_sent_is_refused_at_once(string name, string value, string refused)
    {
        var error = Assert.Throws<ArgumentException>(() => new HttpDownloads(HttpTransport.Default).SourceOf(Link, new DownloadOptions { Headers = new Dictionary<string, string> { [name] = value } }));

        Assert.Equal(refused, error.Message);
    }

    // Its first link expired
    private sealed class Server : HttpMessageHandler
    {
        public List<(string Path, string? Referer, string UserAgent)> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add((request.RequestUri!.AbsolutePath, request.Headers.Referrer?.AbsoluteUri, request.Headers.UserAgent.ToString()));
            var expired = request.RequestUri == Link;
            var response = new HttpResponseMessage(expired ? HttpStatusCode.Forbidden : HttpStatusCode.PartialContent) { RequestMessage = request, Content = new ByteArrayContent([1]) };
            response.Content.Headers.ContentRange = expired ? null : new ContentRangeHeaderValue(0, 0, 3);
            return Task.FromResult(response);
        }
    }
}
