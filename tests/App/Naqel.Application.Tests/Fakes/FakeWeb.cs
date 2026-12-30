using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Naqel.Application.Tests.Fakes;

/// <summary>
/// The web as Naqel's HTTP sees it: any site, each answering as the test says, and what each was asked.
/// </summary>
/// <param name="answer">What a site answers a request</param>
internal sealed class FakeWeb(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    private readonly Lock _lock = new();
    private readonly List<Asked> _asked = [];

    /// <summary>Each request so far, in order.</summary>
    public IReadOnlyList<Asked> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _asked];
            }
        }
    }

    /// <summary>A file, of which a request for a part gets that part.</summary>
    public static HttpResponseMessage File(HttpRequestMessage request, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        var part = request.Headers.Range?.Ranges.Single();
        var (from, to) = ((int)(part?.From ?? 0), (int)Math.Min(part?.To ?? long.MaxValue, bytes.Length - 1));
        var response = new HttpResponseMessage(part == null ? HttpStatusCode.OK : HttpStatusCode.PartialContent) { Content = new ByteArrayContent(bytes[from..(to + 1)]) };
        response.Headers.ETag = new EntityTagHeaderValue("\"1\"");
        response.Content.Headers.ContentRange = part == null ? null : new ContentRangeHeaderValue(from, to, bytes.Length);
        return response;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _asked.Add(new Asked(request.Method.Method, request.RequestUri!.AbsoluteUri, Header("User-Agent"), Header("Cookie"), Header("Authorization")));
        }
        var response = answer(request);
        response.RequestMessage = request;
        return Task.FromResult(response);

        string? Header(string name) => request.Headers.TryGetValues(name, out var values) ? string.Join(' ', values) : null;
    }

    /// <summary>A request, and what it carried.</summary>
    internal sealed record Asked(string Method, string Link, string? UserAgent, string? Cookie, string? Authorization);
}
