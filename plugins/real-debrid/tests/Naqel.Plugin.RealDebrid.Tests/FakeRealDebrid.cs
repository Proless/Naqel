using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Naqel.Plugin.RealDebrid.Tests;

/// <summary>
/// A torrent, as it is in the swarm and, once it's added, at Real-Debrid.
/// </summary>
public sealed record FakeTorrent(string Name, params (string Path, byte[] Content)[] Files)
{
    public string Hash { get; init; } = "c9e15763f722f23e98a29decdfae341b98d53056";

    /// <summary>Whether Real-Debrid has it already, so it's downloaded as soon as its files are selected.</summary>
    public bool Cached { get; init; }

    /// <summary>Whether its files come packed in one.</summary>
    public bool Packed { get; init; }

    /// <summary>How often it's asked for before its files are known, for a magnet link.</summary>
    public int Conversion { get; set; }

    public string State { get; set; } = "";

    /// <summary>Whose account it's in.</summary>
    public string User { get; set; } = "alice";

    /// <summary>When it was added there.</summary>
    public DateTimeOffset Added { get; set; }

    public int Progress { get; set; }

    public int[] Selected { get; set; } = [];

    public string[] Links { get; set; } = [];
}

/// <summary>A file in the list of an account's downloads: whose, which it is, what it was handed out for and when.</summary>
public sealed record FakeDownload(string User, string Id, string Link, string Name, long Length, DateTimeOffset Added);

/// <summary>
/// Real-Debrid as a handler: its API, its sign-in for open-source apps and the servers it hands files out from, answering
/// as the real one does (https://api.real-debrid.com, and what it answered when asked on 2026-12-23 and 2026-12-26), for the file hosts'
/// links a test gives it. Each file handed out is at another server, with an ETag of its own.
/// </summary>
public sealed class FakeRealDebrid : HttpMessageHandler
{
    private readonly ConcurrentQueue<(string Path, IReadOnlyDictionary<string, string> Form, string? Token)> _asked = [];
    private readonly ConcurrentQueue<(Uri Link, long From, string? Authorization)> _reads = [];
    private int _handedOut;
    private int _torrents;
    private int _links;
    private int _tokens;
    private int _open;
    private int _added;
    private int _entries;

    /// <summary>The files the hosts have, by their links.</summary>
    public ConcurrentDictionary<string, (string Name, byte[] Content)> Files { get; } = [];

    /// <summary>The hosts' folders, by their links, each with its files' links.</summary>
    public Dictionary<string, string[]> Folders { get; } = [];

    /// <summary>The link containers, by their links, each with the links in it.</summary>
    public Dictionary<string, string[]> Containers { get; } = [];

    /// <summary>The number of the error a link is refused with when it's to be fetched.</summary>
    public ConcurrentDictionary<string, int> Refusals { get; } = [];

    /// <summary>The number of the error every request with a token is refused with, by the token's account.</summary>
    public ConcurrentDictionary<string, int> AccountRefusals { get; } = [];

    /// <summary>The torrents there are, by their magnet links and by what's in their torrent files, and what's in each.</summary>
    public Dictionary<string, FakeTorrent> Swarm { get; } = [];

    /// <summary>Whether adding a torrent that's in the account already answers that one's id instead of another.</summary>
    public bool AnswersKnown { get; set; }

    /// <summary>The torrents in the account, by Real-Debrid's ids for them.</summary>
    public ConcurrentDictionary<string, FakeTorrent> Torrents { get; } = [];

    /// <summary>The accounts' lists of downloads: an entry for each file handed out, however often, which outlives its torrent.</summary>
    public ConcurrentDictionary<string, FakeDownload> Downloads { get; } = [];

    /// <summary>The number of the error a torrent or a download is refused to be deleted with, by its id.</summary>
    public ConcurrentDictionary<string, int> KeptBack { get; } = [];

    /// <summary>Whether Naqel runs on an address Real-Debrid refuses, but for remote traffic.</summary>
    public bool RefusesAddress { get; set; }

    /// <summary>How many connections it lets a file be read over.</summary>
    public int Chunks { get; set; } = 8;

    /// <summary>How long each 1,000 bytes of a file take.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>Whether the user allowed the code on its page.</summary>
    public bool Allowed { get; set; }

    /// <summary>Whose account the user allows the code for: its id is the name's length.</summary>
    public string User { get; set; } = "alice";

    /// <summary>The access tokens that are good.</summary>
    public ConcurrentDictionary<string, string> Tokens { get; } = [];

    /// <summary>Whether the lists of hosts can be had.</summary>
    public bool Down { get; set; }

    /// <summary>What was asked of the API, in order: the path, the form and the token.</summary>
    public IReadOnlyList<(string Path, IReadOnlyDictionary<string, string> Form, string? Token)> Asked => [.. _asked];

    /// <summary>What was read of the files handed out: the link, from which byte, and whether the account's token was sent along.</summary>
    public IReadOnlyList<(Uri Link, long From, string? Authorization)> Reads => [.. _reads];

    /// <summary>The most connections a file was read over at once.</summary>
    public int MostAtOnce { get; private set; }

    public int CountOf(string path) => Asked.Count(asked => asked.Path == path);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.Host.EndsWith(".download.test", StringComparison.Ordinal))
        {
            return Read(request);
        }
        var form = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        if (request.Content?.Headers.ContentType?.MediaType == "application/x-bittorrent")
        {
            form = "file=" + WebUtility.UrlEncode(form);
        }
        var fields = (form.Length > 0 ? form : request.RequestUri.Query.TrimStart('?')).Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(field => field.Split('=', 2)).ToDictionary(field => WebUtility.UrlDecode(field[0]), field => WebUtility.UrlDecode(field[1]));
        var token = request.Headers.Authorization?.Parameter;
        var path = request.RequestUri.AbsolutePath.Replace("/rest/1.0/", "", StringComparison.Ordinal).Replace("/oauth/v2/", "oauth/", StringComparison.Ordinal);
        _asked.Enqueue((path, fields, token));
        var response = Answer(path, fields, token);
        response.RequestMessage = request;
        return response;
    }

    private HttpResponseMessage Answer(string path, Dictionary<string, string> form, string? token)
    {
        switch (path)
        {
            case "hosts/regex":
                return Down ? Error(503, 25) : Json(new[]
                {
                    @"/(http|https):\/\/(\w+\.)?hoster\.test\/([^( |""|'|>|<|\r\n\|\r|\n|:|$)]+)/", @"/\/\/(\w+\.)?noscheme\.test\/dl([^( |""|$)]+)/", "/(unreadable/", "no slashes",
                    @"/(http|https):\/\/(\w+\.)?real-debrid\.com\/d\/[0-9A-Z]{13}/"
                });
            case "hosts/regexFolder":
                return Down ? Error(503, 25) : Json(new[] { @"/(http|https):\/\/(\w+\.)?hoster\.test\/folder\/([^( |""|$)]+)/" });
            case "oauth/device/code":
                return Json(new { device_code = "DEVICE", user_code = "ABCD1234", interval = 5, expires_in = 900, verification_url = "https://real-debrid.com/device", direct_verification_url = "https://real-debrid.com/authorize?client_id=X245A4XAIBGVM&device_id=DEVICE" });
            case "oauth/device/credentials":
                return Json(new { client_id = Allowed ? "app-of-" + User : null, client_secret = Allowed ? "secret" : null });
            case "oauth/token":
                if (form["code"] == "revoked")
                {
                    return Error(403, 9);
                }
                var access = $"access-{Interlocked.Increment(ref _tokens)}";
                Tokens[access] = form["client_id"]["app-of-".Length..];
                return Json(new { access_token = access, expires_in = 3600, token_type = "Bearer", refresh_token = $"refresh-{access}" });
        }

        var link = form.GetValueOrDefault("link") ?? "";
        // It looks at the address before the token for this one
        if (path == "unrestrict/check" && RefusesAddress)
        {
            return Error(403, 22, "ip_not_allowed_192.0.2.1");
        }
        if (token == null || !Tokens.TryGetValue(token, out var user))
        {
            return Error(401, 8, "bad_token");
        }
        if (path != "user" && AccountRefusals.TryGetValue(user, out var refused))
        {
            return Error(403, refused);
        }
        if (path.StartsWith("torrents/", StringComparison.Ordinal))
        {
            return AnswerTorrent(path.Split('/')[1], path.Split('/').ElementAtOrDefault(2) ?? "", form, user);
        }
        if (path.StartsWith("downloads/delete/", StringComparison.Ordinal))
        {
            var id = path.Split('/')[2];
            return KeptBack.TryGetValue(id, out var why) ? Error(503, why)
                : Downloads.TryRemove(id, out _) ? new HttpResponseMessage(HttpStatusCode.NoContent) : Error(404, 7, "unknown_ressource");
        }
        switch (path)
        {
            case "torrents":
                // It leaves out the links where it's asked for many at once
                var saysLinks = int.Parse(form["limit"], CultureInfo.InvariantCulture) <= 100;
                return Json(PageOf(Torrents.Where(torrent => torrent.Value.User == user && torrent.Value.State != "").OrderByDescending(torrent => torrent.Value.Added).Select(torrent => new
                {
                    id = torrent.Key,
                    filename = torrent.Value.Name,
                    hash = torrent.Value.Hash,
                    bytes = torrent.Value.Files.Where((_, i) => torrent.Value.Selected.Contains(i + 1)).Sum(file => file.Content.Length),
                    host = "real-debrid.com",
                    split = 2000,
                    progress = torrent.Value.Progress,
                    status = torrent.Value.State,
                    added = TimeOf(torrent.Value.Added),
                    links = saysLinks ? torrent.Value.Links : []
                }), form));
            case "downloads":
                var downloads = PageOf(Downloads.Values.Where(download => download.User == user).OrderByDescending(download => download.Added).Select(download => new
                {
                    id = download.Id,
                    filename = download.Name,
                    mimeType = "application/octet-stream",
                    filesize = download.Length,
                    link = download.Link,
                    host = new Uri(download.Link).Host,
                    chunks = Chunks,
                    download = $"https://s0.download.test/d?of={Uri.EscapeDataString(download.Link)}",
                    streamable = 0,
                    generated = TimeOf(download.Added)
                }), form);
                // It says nothing at all past the last page of these
                return downloads.Length > 0 ? Json(downloads) : new HttpResponseMessage(HttpStatusCode.NoContent);
            case "user":
                return Json(new { id = user.Length, username = user, type = user == "free" ? "free" : "premium", expiration = "2027-03-04T10:20:30.000Z", points = 0 });
            case "disable_access_token":
                Tokens.TryRemove(token, out _);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            case "unrestrict/check":
                return Files.TryGetValue(link, out var known)
                    ? Json(new { host = "hoster.test", link, filename = known.Name, filesize = known.Content.Length, supported = 1 })
                    : Error(503, 24, "unavailable_file");
            case "unrestrict/folder":
                return Json(Folders.GetValueOrDefault(link) ?? []);
            case "unrestrict/containerLink":
                return Json(Containers.GetValueOrDefault(link) ?? []);
            case "unrestrict/link":
                if (RefusesAddress && form.GetValueOrDefault("remote") != "1")
                {
                    return Error(403, 22, "ip_not_allowed_192.0.2.1");
                }
                if (Refusals.TryGetValue(link, out var code))
                {
                    return Error(503, code);
                }
                if (!Files.TryGetValue(link, out var file))
                {
                    return Error(503, 24, "unavailable_file");
                }
                return Json(new
                {
                    id = HandOut(user, link),
                    filename = file.Name,
                    mimeType = "application/octet-stream",
                    filesize = file.Content.Length,
                    link,
                    host = "hoster.test",
                    chunks = Chunks,
                    crc = 1,
                    download = $"https://s{Interlocked.Increment(ref _handedOut)}.download.test/d?of={Uri.EscapeDataString(link)}",
                    streamable = 0
                });
            default:
                return Error(404, 3, "unknown_ressource");
        }
    }

    private static T[] PageOf<T>(IEnumerable<T> all, Dictionary<string, string> form)
    {
        var limit = int.Parse(form["limit"], CultureInfo.InvariantCulture);
        return [.. all.Skip((int.Parse(form["page"], CultureInfo.InvariantCulture) - 1) * limit).Take(limit)];
    }

    private static string TimeOf(DateTimeOffset time) => time.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    // Each thing added a minute after the one before
    private DateTimeOffset Next() => new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero).AddMinutes(Interlocked.Increment(ref _added));

    /// <summary>Puts a file into the list of an account's downloads, or finds it there: its entry's id.</summary>
    public string HandOut(string user, string link)
    {
        lock (Downloads)
        {
            var there = Downloads.Values.FirstOrDefault(download => download.User == user && download.Link == link);
            if (there == null)
            {
                var (name, content) = Files[link];
                there = new FakeDownload(user, $"D{++_entries}", link, name, content.Length, Next());
                Downloads[there.Id] = there;
            }
            return there.Id;
        }
    }

    /// <summary>
    /// Hands out a file as Real-Debrid's site does, as another entry of the downloads each time, with the same link: the
    /// entry's id.
    /// </summary>
    public string HandOutOnSite(string user, string link)
    {
        lock (Downloads)
        {
            var (name, content) = Files[link];
            var entry = new FakeDownload(user, $"D{++_entries}", link, name, content.Length, Next());
            Downloads[entry.Id] = entry;
            return entry.Id;
        }
    }

    /// <summary>Adds a torrent as the user does on Real-Debrid's site, with the files selected there, or none yet: its id.</summary>
    public string AddOnSite(string user, FakeTorrent torrent, params int[] selected)
    {
        var id = $"T{Interlocked.Increment(ref _torrents)}";
        Torrents[id] = torrent with { State = selected.Length > 0 ? "downloading" : "waiting_files_selection", Selected = selected, Links = [], User = user, Added = Next() };
        if (selected.Length > 0 && torrent.Cached)
        {
            Finish(id);
        }
        return id;
    }

    // As documented: adding answers an id, everything else is asked by it
    private HttpResponseMessage AnswerTorrent(string operation, string id, Dictionary<string, string> form, string user)
    {
        if (operation is "addMagnet" or "addTorrent")
        {
            if (!Swarm.TryGetValue(form.GetValueOrDefault("magnet") ?? form["file"], out var known))
            {
                return Error(400, 30, "torrent_file_invalid");
            }
            if (AnswersKnown && Torrents.FirstOrDefault(torrent => torrent.Value.Hash == known.Hash).Key is { } there)
            {
                return new HttpResponseMessage(HttpStatusCode.Created) { Content = Json(new { id = there, uri = "" }).Content };
            }
            var added = $"T{Interlocked.Increment(ref _torrents)}";
            Torrents[added] = known with { State = operation == "addMagnet" ? "magnet_conversion" : "waiting_files_selection", Selected = [], Links = [], User = user, Added = Next() };
            return new HttpResponseMessage(HttpStatusCode.Created) { Content = Json(new { id = added, uri = $"https://api.real-debrid.com/rest/1.0/torrents/info/{added}" }).Content };
        }
        if (!Torrents.TryGetValue(id, out var torrent) || torrent.User != user)
        {
            return Error(404, 7, "unknown_ressource");
        }
        switch (operation)
        {
            case "info":
                // Its files aren't known the first times it's asked for a magnet link
                if (torrent.State == "magnet_conversion" && torrent.Conversion-- <= 0)
                {
                    torrent.State = "waiting_files_selection";
                }
                var known = torrent.State is not ("magnet_conversion" or "magnet_error");
                return Json(new
                {
                    id,
                    filename = torrent.Name,
                    original_filename = torrent.Name,
                    hash = torrent.Hash,
                    bytes = 0,
                    original_bytes = 0,
                    host = "real-debrid.com",
                    split = 2000,
                    progress = torrent.Progress,
                    status = torrent.State,
                    added = TimeOf(torrent.Added),
                    files = known ? torrent.Files.Select((file, i) => new { id = i + 1, path = file.Path, bytes = file.Content.Length, selected = torrent.Selected.Contains(i + 1) ? 1 : 0 }).ToArray() : [],
                    links = torrent.Links
                });
            case "selectFiles":
                torrent.Selected = form["files"] == "all" ? [.. Enumerable.Range(1, torrent.Files.Length)] : [.. form["files"].Split(',').Select(int.Parse)];
                torrent.State = "downloading";
                if (torrent.Cached)
                {
                    Finish(id);
                }
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            case "delete" when KeptBack.TryGetValue(id, out var why):
                return Error(503, why);
            case "delete":
                Torrents.TryRemove(id, out _);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            default:
                return Error(404, 3, "unknown_ressource");
        }
    }

    /// <summary>Has a torrent downloaded: a link of Real-Debrid's own for each file, or for all packed together.</summary>
    public void Finish(string id)
    {
        var torrent = Torrents[id];
        var files = torrent.Files.Where((_, i) => torrent.Selected.Contains(i + 1)).Select(file => (Name: file.Path.Split('/')[^1], file.Content)).ToList();
        if (torrent.Packed)
        {
            files = [($"{torrent.Name}.rar", [.. files.SelectMany(file => file.Content)])];
        }
        torrent.Links = [.. files.Select(file =>
        {
            var link = $"https://real-debrid.com/d/{Interlocked.Increment(ref _links):0000000000000}";
            Files[link] = file;
            return link;
        })];
        (torrent.State, torrent.Progress) = ("downloaded", 100);
    }

    // A file at one of its servers: ranges, and an ETag that's the server's own
    private HttpResponseMessage Read(HttpRequestMessage request)
    {
        var content = Files[Uri.UnescapeDataString(request.RequestUri!.Query["?of=".Length..])].Content;
        var range = request.Headers.Range?.Ranges.Single();
        var from = range?.From ?? 0;
        var to = Math.Min(range?.To ?? content.Length - 1, content.Length - 1);
        _reads.Enqueue((request.RequestUri, from, request.Headers.Authorization?.ToString()));
        lock (_reads)
        {
            MostAtOnce = Math.Max(MostAtOnce, ++_open);
        }
        var response = new HttpResponseMessage(range == null ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
        {
            RequestMessage = request,
            Content = new StreamContent(new SlowStream(new MemoryStream(content, (int)from, (int)(to - from + 1), writable: false), Delay, Closed))
        };
        response.Content.Headers.ContentLength = to - from + 1;
        if (range != null)
        {
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, content.Length);
        }
        response.Headers.AcceptRanges.Add("bytes");
        response.Headers.ETag = new EntityTagHeaderValue($"\"{request.RequestUri.Host}\"");
        return response;
    }

    private void Closed()
    {
        lock (_reads)
        {
            _open--;
        }
    }

    private static HttpResponseMessage Json(object body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Error(int status, int code, string error = "refused_for_a_test") =>
        new((HttpStatusCode)status) { Content = new StringContent(JsonSerializer.Serialize(new { error, error_code = code }), Encoding.UTF8, "application/json") };

    private sealed class SlowStream(Stream inner, TimeSpan delay, Action closed) : Stream
    {
        private Action? _closed = closed;

        protected override void Dispose(bool disposing)
        {
            Interlocked.Exchange(ref _closed, null)?.Invoke();
            base.Dispose(disposing);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
            }
            return await inner.ReadAsync(buffer[..Math.Min(buffer.Length, 1_000)], cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();
        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
