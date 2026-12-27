using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security;
using System.Text;

namespace Naqel.Core.Tests.Fakes;

/// <summary>
/// An in-memory WebDAV server, as Nextcloud and Apache's mod_dav answer: <c>PROPFIND</c> at depth 0 and 1 with hrefs as
/// escaped paths (folders ending in <c>/</c>), <c>GET</c> with byte ranges, <c>PUT</c>, <c>MKCOL</c>, <c>DELETE</c>,
/// <c>MOVE</c> and <c>COPY</c>, under <see cref="Root"/>, optionally behind basic authentication.
/// </summary>
public sealed class FakeWebDavServer : HttpMessageHandler
{
    private readonly object _lock = new();
    private readonly Dictionary<string, Entry> _items = new(StringComparer.Ordinal) { [""] = new Entry(null) };
    private readonly List<string> _requests = [];
    private int _version;

    public static Uri Root { get; } = new("http://dav.test/remote.php/dav/files/me/");

    /// <summary>The <c>user:password</c> every request must sign in with, or <c>null</c> for none.</summary>
    public string? Credentials { get; set; }

    /// <summary>
    /// Whether a folder asked for without its <c>/</c> is redirected to it, as Apache does; the client follows without
    /// its credentials, so the redirected request is answered 401 when there are any.
    /// </summary>
    public bool RedirectsFolders { get; set; }

    /// <summary>The folders' quota, as RFC 4331 says it, or <c>null</c> for a server that doesn't say one.</summary>
    public (long Available, long Used)? Quota { get; set; }

    /// <summary>A link listed with what's in every folder that isn't one in it, such as to elsewhere on the server.</summary>
    public string? StrayHref { get; set; }

    /// <summary>Whether hrefs are whole URLs rather than paths, as some servers write them.</summary>
    public bool AbsoluteHrefs { get; set; }

    /// <summary>How many of the next requests that change something find it locked by another, as rclone locks a folder.</summary>
    public int Locked { get; set; }

    /// <summary>Loses the answer to the next <c>MOVE</c>, which it does all the same.</summary>
    public bool LosesRenameAnswer { get; set; }

    /// <summary>What it answers a <c>COPY</c> with, where it doesn't make it; <c>null</c> for one that does.</summary>
    public HttpStatusCode? RefusesCopies { get; set; }

    /// <summary>Has each <c>COPY</c> wait, once it's made, before it's answered.</summary>
    public Func<CancellationToken, Task>? BeforeCopied { get; set; }

    /// <summary>Each request as its method and path, such as <c>PROPFIND /remote.php/dav/files/me/a/</c>.</summary>
    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests];
            }
        }
    }

    public HttpClient CreateClient() => new(this, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };

    public void AddFolder(string path)
    {
        lock (_lock)
        {
            var parts = path.Split('/');
            for (var i = 1; i <= parts.Length; i++)
            {
                var folder = string.Join("/", parts.Take(i));
                if (!_items.ContainsKey(folder))
                {
                    _items[folder] = new Entry(null);
                }
            }
        }
    }

    public void AddFile(string path, byte[] content)
    {
        var slash = path.LastIndexOf('/');
        if (slash > 0)
        {
            AddFolder(path.Substring(0, slash));
        }
        lock (_lock)
        {
            _items[path] = new Entry(content) { ETag = $"\"e{++_version}\"" };
        }
    }

    /// <summary>Every path under <see cref="Root"/>, in order.</summary>
    public List<string> Paths()
    {
        lock (_lock)
        {
            return [.. _items.Keys.Where(path => path.Length > 0).OrderBy(path => path, StringComparer.Ordinal)];
        }
    }

    public byte[]? ContentOf(string path)
    {
        lock (_lock)
        {
            return _items.TryGetValue(path, out var entry) ? entry.Content : null;
        }
    }

    public bool Has(string path)
    {
        lock (_lock)
        {
            return _items.ContainsKey(path);
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        var uri = request.RequestUri!;
        lock (_lock)
        {
            _requests.Add($"{request.Method} {uri.AbsolutePath}");
        }
        // As Apache does: it looks whether a name is free and then takes it, and another request can come between
        var free = true;
        if (request.Method.Method is "MKCOL" or "MOVE" or "COPY")
        {
            var taken = request.Method.Method == "MKCOL" ? PathOf(uri) : DestinationOf(request);
            lock (_lock)
            {
                free = taken == null || !_items.ContainsKey(taken);
            }
            await Task.Yield();
        }
        if (request.Method.Method == "COPY" && RefusesCopies is { } refused)
        {
            return Answer(request, refused);
        }
        var answer = Handle(request, uri, body, free);
        if (request.Method.Method == "COPY" && BeforeCopied is { } wait)
        {
            await wait(cancellationToken).ConfigureAwait(false);
        }
        return answer;
    }

    private HttpResponseMessage Handle(HttpRequestMessage request, Uri uri, byte[] body, bool free)
    {
        lock (_lock)
        {
            if (Credentials != null && request.Headers.Authorization is not { Scheme: "Basic" } authorization
                || Credentials != null && Encoding.UTF8.GetString(Convert.FromBase64String(request.Headers.Authorization!.Parameter!)) != Credentials)
            {
                return Answer(request, HttpStatusCode.Unauthorized);
            }
            if (PathOf(uri) is not { } path)
            {
                return Answer(request, HttpStatusCode.NotFound);
            }
            var asFolder = uri.AbsolutePath[uri.AbsolutePath.Length - 1] == '/';
            if (RedirectsFolders && !asFolder && _items.TryGetValue(path, out var redirected) && redirected.IsFolder)
            {
                // Followed by the client to the folder's /, without the credentials
                var followed = new HttpRequestMessage(request.Method, new Uri(uri.AbsoluteUri + "/"));
                return new HttpResponseMessage(Credentials != null ? HttpStatusCode.Unauthorized : HttpStatusCode.MovedPermanently) { RequestMessage = followed, Content = new ByteArrayContent([]) };
            }
            if (Locked > 0 && request.Method.Method is "MKCOL" or "MOVE" or "COPY" or "DELETE")
            {
                Locked--;
                return Answer(request, (HttpStatusCode)423);
            }
            return request.Method.Method switch
            {
                "PROPFIND" => PropFind(request, path, Encoding.UTF8.GetString(body)),
                "GET" or "HEAD" => Get(request, path),
                "PUT" => Put(request, path, body),
                "MKCOL" => MakeFolder(request, path, free),
                "DELETE" => Delete(request, path),
                "MOVE" or "COPY" => MoveOrCopy(request, path, free),
                _ => Answer(request, HttpStatusCode.MethodNotAllowed)
            };
        }
    }

    private static string? PathOf(Uri uri)
    {
        var root = Root.AbsolutePath;
        var full = uri.AbsolutePath;
        if (!(full + "/").StartsWith(root, StringComparison.Ordinal))
        {
            return null;
        }
        return Uri.UnescapeDataString(full.Length <= root.Length ? "" : full.Substring(root.Length)).TrimEnd('/');
    }

    private string Href(string path, bool folder)
    {
        var escaped = string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
        var href = Root.AbsolutePath + (path.Length == 0 ? "" : escaped + (folder ? "/" : ""));
        return AbsoluteHrefs ? new Uri(Root, href).AbsoluteUri : href;
    }

    private HttpResponseMessage PropFind(HttpRequestMessage request, string path, string asked)
    {
        if (!_items.TryGetValue(path, out var entry))
        {
            return Answer(request, HttpStatusCode.NotFound);
        }
        var depth = request.Headers.TryGetValues("Depth", out var values) ? values.Single() : "infinity";
        var paths = new List<string> { path };
        if (depth == "1" && entry.IsFolder)
        {
            paths.AddRange(_items.Keys.Where(other => other.Length > 0 && Parent(other) == path));
        }
        var xml = new StringBuilder("<?xml version=\"1.0\"?><d:multistatus xmlns:d=\"DAV:\" xmlns:oc=\"http://owncloud.org/ns\">");
        if (depth == "1" && StrayHref != null)
        {
            xml.Append("<d:response><d:href>").Append(StrayHref).Append("</d:href></d:response>");
        }
        foreach (var each in paths)
        {
            var item = _items[each];
            xml.Append("<d:response><d:href>").Append(SecurityElement.Escape(Href(each, item.IsFolder))).Append("</d:href>");
            // Only the quota, when it's asked for; a server without one says it isn't there
            if (asked.Contains("quota-available-bytes"))
            {
                xml.Append(Quota is var (available, used) && item.IsFolder
                    ? FormattableString.Invariant($"<d:propstat><d:prop><d:quota-available-bytes>{available}</d:quota-available-bytes><d:quota-used-bytes>{used}</d:quota-used-bytes></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat>")
                    : "<d:propstat><d:prop><d:quota-available-bytes/><d:quota-used-bytes/></d:prop><d:status>HTTP/1.1 404 Not Found</d:status></d:propstat>");
                xml.Append("</d:response>");
                continue;
            }
            xml.Append("<d:propstat><d:prop>");
            xml.Append("<d:getlastmodified>").Append(item.Modified.ToString("R", CultureInfo.InvariantCulture)).Append("</d:getlastmodified>");
            if (item.IsFolder)
            {
                xml.Append("<d:resourcetype><d:collection/></d:resourcetype>");
            }
            else
            {
                xml.Append("<d:resourcetype/><d:getcontentlength>").Append(item.Content!.Length.ToString(CultureInfo.InvariantCulture)).Append("</d:getcontentlength>");
                xml.Append("<d:getetag>").Append(SecurityElement.Escape(item.ETag)).Append("</d:getetag>");
            }
            xml.Append("</d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat>");
            // What a folder lacks is said not to be there, as servers do
            if (item.IsFolder)
            {
                xml.Append("<d:propstat><d:prop><d:getcontentlength/><d:getetag/></d:prop><d:status>HTTP/1.1 404 Not Found</d:status></d:propstat>");
            }
            xml.Append("</d:response>");
        }
        xml.Append("</d:multistatus>");
        return new HttpResponseMessage((HttpStatusCode)207) { RequestMessage = request, Content = new StringContent(xml.ToString(), Encoding.UTF8, "application/xml") };
    }

    private HttpResponseMessage Get(HttpRequestMessage request, string path)
    {
        if (!_items.TryGetValue(path, out var entry) || entry.IsFolder)
        {
            return Answer(request, HttpStatusCode.NotFound);
        }
        var content = entry.Content!;
        var (from, to, status) = (0L, (long)content.Length - 1, HttpStatusCode.OK);
        if (content.Length > 0 && request.Headers.Range?.Ranges.SingleOrDefault() is { } range)
        {
            from = range.From ?? content.Length - range.To!.Value;
            to = range.From.HasValue && range.To.HasValue ? Math.Min(range.To.Value, content.Length - 1) : content.Length - 1;
            status = HttpStatusCode.PartialContent;
        }
        var bytes = request.Method == HttpMethod.Head ? [] : content.Skip((int)from).Take((int)(to - from + 1)).ToArray();
        var response = new HttpResponseMessage(status) { RequestMessage = request, Content = new ByteArrayContent(bytes) };
        response.Headers.AcceptRanges.Add("bytes");
        response.Headers.ETag = EntityTagHeaderValue.Parse(entry.ETag);
        response.Content.Headers.ContentLength = request.Method == HttpMethod.Head ? content.Length : bytes.Length;
        if (status == HttpStatusCode.PartialContent)
        {
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, content.Length);
        }
        return response;
    }

    private HttpResponseMessage Put(HttpRequestMessage request, string path, byte[] body)
    {
        if (!(_items.TryGetValue(Parent(path), out var parent) && parent.IsFolder))
        {
            return Answer(request, HttpStatusCode.Conflict);
        }
        var existed = _items.ContainsKey(path);
        _items[path] = new Entry(body) { ETag = $"\"e{++_version}\"" };
        return Answer(request, existed ? HttpStatusCode.NoContent : HttpStatusCode.Created);
    }

    private HttpResponseMessage MakeFolder(HttpRequestMessage request, string path, bool free)
    {
        if (_items.ContainsKey(path))
        {
            return Answer(request, free ? HttpStatusCode.Forbidden : HttpStatusCode.MethodNotAllowed);
        }
        if (!_items.ContainsKey(Parent(path)))
        {
            return Answer(request, HttpStatusCode.Conflict);
        }
        _items[path] = new Entry(null);
        return Answer(request, HttpStatusCode.Created);
    }

    private HttpResponseMessage Delete(HttpRequestMessage request, string path)
    {
        if (!_items.ContainsKey(path))
        {
            return Answer(request, HttpStatusCode.NotFound);
        }
        foreach (var each in Subtree(path))
        {
            _items.Remove(each);
        }
        return Answer(request, HttpStatusCode.NoContent);
    }

    private static string? DestinationOf(HttpRequestMessage request) =>
        request.Headers.TryGetValues("Destination", out var values) ? PathOf(new Uri(values.Single())) : null;

    private HttpResponseMessage MoveOrCopy(HttpRequestMessage request, string path, bool free)
    {
        var destination = DestinationOf(request);
        if (!_items.ContainsKey(path) || destination == null)
        {
            return Answer(request, HttpStatusCode.NotFound);
        }
        var overwrite = !request.Headers.TryGetValues("Overwrite", out var flags) || flags.Single() != "F";
        // As Apache does with a file that's to go where a folder is, named without its /: it redirects to the folder, which
        // can't go to itself
        if (!_items[path].IsFolder && _items.TryGetValue(destination, out var there) && there.IsFolder)
        {
            return Answer(request, HttpStatusCode.Forbidden);
        }
        if (!free && !overwrite)
        {
            return Answer(request, HttpStatusCode.PreconditionFailed);
        }
        if (!_items.ContainsKey(Parent(destination)))
        {
            return Answer(request, HttpStatusCode.Conflict);
        }
        foreach (var each in Subtree(path))
        {
            var moved = destination + each.Substring(path.Length);
            _items[moved] = _items[each] with { };
            if (request.Method.Method == "MOVE")
            {
                _items.Remove(each);
            }
        }
        if (LosesRenameAnswer && request.Method.Method == "MOVE")
        {
            LosesRenameAnswer = false;
            throw new HttpRequestException("The connection was reset");
        }
        return Answer(request, HttpStatusCode.Created);
    }

    private List<string> Subtree(string path) =>
        [.. _items.Keys.Where(each => each == path || each.StartsWith(path + "/", StringComparison.Ordinal)).OrderBy(each => each.Length)];

    private static string Parent(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? "" : path.Substring(0, slash);
    }

    private static HttpResponseMessage Answer(HttpRequestMessage request, HttpStatusCode status) =>
        new(status) { RequestMessage = request, Content = new ByteArrayContent([]) };

    private sealed record Entry(byte[]? Content)
    {
        public bool IsFolder => Content == null;

        public string ETag { get; init; } = "";

        public DateTimeOffset Modified { get; init; } = new(2026, 12, 1, 10, 30, 0, TimeSpan.Zero);
    }
}
