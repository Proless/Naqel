using System.Globalization;
using System.Net;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>What Real-Debrid says of a file host's link without fetching the file.</summary>
internal sealed record CheckedFile(string? Name, long? Length);

/// <summary>
/// A file host's file as Real-Debrid hands it out: a link of its own to download it from, and the id of the entry it has among
/// the account's downloads since, the same each time the file is asked for.
/// </summary>
internal sealed record ReadyFile(Uri Download, string? Name, long? Length, int? MaxConnections, string? Id);

/// <summary>A torrent in an account at Real-Debrid.</summary>
/// <param name="Account">The account's id: a torrent is only there</param>
/// <param name="Id">Real-Debrid's id for it</param>
internal sealed record TorrentId(string Account, string Id);

/// <summary>A file of a torrent.</summary>
/// <param name="Id">Real-Debrid's number for it</param>
/// <param name="Path">Where it is in the torrent, starting with a slash</param>
/// <param name="Length">Its size</param>
/// <param name="IsSelected">Whether Real-Debrid was told to download it</param>
internal sealed record TorrentFile(long Id, string Path, long? Length, bool IsSelected);

/// <summary>A torrent as it is at Real-Debrid now.</summary>
/// <param name="Name">The torrent's name</param>
/// <param name="Hash">What identifies what's in it, whoever adds it</param>
/// <param name="State">Real-Debrid's word for what it's doing with it, such as <c>downloading</c></param>
/// <param name="Progress">How much of it Real-Debrid has, in percent</param>
/// <param name="Files">Its files, once they're known</param>
/// <param name="Links">Real-Debrid's links to what it downloaded, once it has</param>
internal sealed record TorrentInfo(string Name, string Hash, string State, long Progress, IReadOnlyList<TorrentFile> Files, IReadOnlyList<Uri> Links);

/// <summary>An account as Real-Debrid has it.</summary>
/// <param name="Name">The user's name there</param>
/// <param name="PremiumUntil">Until when it's premium, or <c>null</c> for one that isn't</param>
internal sealed record AccountState(string Name, DateTimeOffset? PremiumUntil);

/// <summary>A torrent in an account's list, whoever added it.</summary>
/// <param name="Torrent">Which it is</param>
/// <param name="Name">Its name, or its one file's</param>
/// <param name="Hash">What identifies what's in it</param>
/// <param name="State">Real-Debrid's word for what it's doing with it</param>
/// <param name="Progress">How much of it Real-Debrid has, in percent</param>
/// <param name="Length">How big the files selected of it are together</param>
/// <param name="Added">When it was added</param>
/// <param name="Links">Real-Debrid's links to what it downloaded, once it has</param>
internal sealed record ListedTorrent(TorrentId Torrent, string Name, string Hash, string State, long Progress, long? Length, DateTimeOffset? Added, IReadOnlyList<Uri> Links);

/// <summary>A file in the list of an account's downloads: one Real-Debrid was asked to hand out, by Naqel or on its site.</summary>
/// <param name="Account">The account's id</param>
/// <param name="Id">Real-Debrid's id for it</param>
/// <param name="Name">The file's name</param>
/// <param name="Length">Its size</param>
/// <param name="Host">Where it's from</param>
/// <param name="Link">Its link there, or Real-Debrid's own for a torrent's</param>
/// <param name="Download">Where to download it from, or <c>null</c> where that isn't said</param>
/// <param name="Added">When it was handed out</param>
internal sealed record ListedDownload(string Account, string Id, string Name, long? Length, string Host, Uri Link, Uri? Download, DateTimeOffset? Added);

/// <summary>
/// Something Real-Debrid refused, by its error's number, in the terms of a failed transfer.
/// </summary>
internal sealed class RealDebridException(int code, string message, TransferErrorKind kind, bool isTransient, TimeSpan? retryDelay)
    : TransferException(message, kind, isTransient, TransferSide.Source, retryDelay)
{
    /// <summary>The address asked from isn't one Real-Debrid serves.</summary>
    public const int AddressRefused = 22;

    /// <summary>There's nothing of that id, such as a torrent that was removed.</summary>
    public const int NoSuchThing = 7;

    /// <summary>What was asked for is done already.</summary>
    public const int DoneAlready = 31;

    public int Code { get; } = code;

    /// <summary>Whether it's only about the one file: it's gone, isn't offered, or its host isn't supported or is down.</summary>
    public bool IsAboutFile => Code is 6 or 7 or 16 or 17 or 19 or 24 or 28 or 35;

    /// <summary>Whether another account could still get it: this one is locked, not premium, or has used up a limit.</summary>
    public bool IsAboutAccount => Code is 8 or 9 or 14 or 15 or 18 or 20 or 23 or 36;
}

/// <summary>
/// Real-Debrid's REST API, as the user's accounts there: https://api.real-debrid.com. Each request goes out with the first
/// account, or the next one where that account can't.
/// </summary>
internal sealed class RealDebridApi(HttpClient client, IAccounts accounts, Texts texts, TimeProvider time)
{
    /// <summary>Where the API is.</summary>
    public static readonly Uri Address = new("https://api.real-debrid.com/rest/1.0/");

    /// <summary>The service's name among the accounts.</summary>
    public const string Service = "real-debrid";

    // It takes 250 requests a minute, counts those it refuses too, and blocks who goes on; a folder can have more files
    private readonly Pace _pace = new(200, TimeSpan.FromMinutes(1), time);

    /// <summary>What a file's link leads to, without using up any traffic.</summary>
    /// <exception cref="TransferException">The file is gone, its host isn't supported or can't be reached</exception>
    public async Task<CheckedFile> CheckAsync(Uri link, CancellationToken cancellationToken)
    {
        var file = await AskAsync(HttpMethod.Post, "unrestrict/check", Form(new() { ["link"] = link.AbsoluteUri }), link.Host, remote: false, cancellationToken).ConfigureAwait(false);
        return NumberOf(file, "supported") == 0
            ? throw Refusal(16, null, link.Host, remote: false)
            : new CheckedFile(TextOf(file, "filename"), LengthOf(file));
    }

    /// <summary>Has Real-Debrid fetch a file, and says where to download it from.</summary>
    /// <param name="link">The file host's link</param>
    /// <param name="remote">Whether to use the account's remote traffic, for a server or behind a VPN</param>
    /// <param name="cancellationToken">Stops asking</param>
    public async Task<ReadyFile> UnrestrictAsync(Uri link, bool remote, CancellationToken cancellationToken)
    {
        var form = new Dictionary<string, string> { ["link"] = link.AbsoluteUri };
        if (remote)
        {
            form["remote"] = "1";
        }
        var file = await AskAsync(HttpMethod.Post, "unrestrict/link", Form(form), link.Host, remote, cancellationToken).ConfigureAwait(false);
        return Uri.TryCreate(TextOf(file, "download"), UriKind.Absolute, out var download)
            ? new ReadyFile(download, TextOf(file, "filename"), LengthOf(file), NumberOf(file, "chunks") is > 0 and <= 64 and var chunks ? (int)chunks : null, TextOf(file, "id"))
            : throw Refusal(-1, null, link.Host, remote);
    }

    /// <summary>The links in a file host's folder, or on a page of links; none when it has none.</summary>
    public Task<IReadOnlyList<Uri>> FolderAsync(Uri link, CancellationToken cancellationToken) => LinksAsync("unrestrict/folder", link, cancellationToken);

    /// <summary>The links in a link container, such as a DLC file, which Real-Debrid fetches and reads.</summary>
    public Task<IReadOnlyList<Uri>> ContainerAsync(Uri link, CancellationToken cancellationToken) => LinksAsync("unrestrict/containerLink", link, cancellationToken);

    /// <summary>Whose the first account is, and until when it's premium.</summary>
    public async Task<string> DescribeAccountAsync(CancellationToken cancellationToken)
    {
        var state = StateOf(await AskAsync(HttpMethod.Get, "user", null, Address.Host, remote: false, cancellationToken).ConfigureAwait(false));
        return state.PremiumUntil is { } until
            ? texts.Of("premium", ("name", state.Name), ("date", texts.DayOf(until)))
            : texts.Of("free", ("name", state.Name));
    }

    /// <summary>Whose an account is, and until when it's premium.</summary>
    public async Task<AccountState> AccountAsync(AccountInfo account, CancellationToken cancellationToken) =>
        StateOf(await AskAsync(account, HttpMethod.Get, "user", null, Address.Host, remote: false, cancellationToken).ConfigureAwait(false));

    private static AccountState StateOf(JsonElement user) => new(TextOf(user, "username") ?? "", TextOf(user, "type") == "premium" ? TimeOf(user, "expiration") : null);

    /// <summary>Every torrent in an account.</summary>
    public async Task<IReadOnlyList<ListedTorrent>> TorrentsAsync(AccountInfo account, CancellationToken cancellationToken) =>
    [
        .. (await ListAsync(account, "torrents", TorrentsAtOnce, cancellationToken).ConfigureAwait(false))
            .Where(torrent => TextOf(torrent, "id") != null)
            .Select(torrent => new ListedTorrent(new TorrentId(account.Id, TextOf(torrent, "id")!), TextOf(torrent, "filename") ?? "", TextOf(torrent, "hash") ?? "", TextOf(torrent, "status") ?? "",
                NumberOf(torrent, "progress") ?? 0, NumberOf(torrent, "bytes") is > 0 and var length ? length : null, TimeOf(torrent, "added"), LinksOf(torrent)))
    ];

    /// <summary>Every file in the list of an account's downloads.</summary>
    public async Task<IReadOnlyList<ListedDownload>> DownloadsAsync(AccountInfo account, CancellationToken cancellationToken) =>
    [
        .. (await ListAsync(account, "downloads", DownloadsAtOnce, cancellationToken).ConfigureAwait(false))
            .Where(file => TextOf(file, "id") != null && Uri.TryCreate(TextOf(file, "link"), UriKind.Absolute, out _))
            .Select(file => new ListedDownload(account.Id, TextOf(file, "id")!, TextOf(file, "filename") ?? "", LengthOf(file), TextOf(file, "host") ?? "",
                new Uri(TextOf(file, "link")!), Uri.TryCreate(TextOf(file, "download"), UriKind.Absolute, out var download) ? download : null, TimeOf(file, "generated")))
    ];

    /// <summary>Takes a file out of the list of an account's downloads; one that isn't there any more is as good. Its links go on working.</summary>
    public async Task DeleteDownloadAsync(string account, string id, CancellationToken cancellationToken)
    {
        try
        {
            await AskAsync(HttpMethod.Delete, $"downloads/delete/{Uri.EscapeDataString(id)}", null, new TorrentId(account, id), cancellationToken).ConfigureAwait(false);
        }
        catch (RealDebridException ex) when (ex.Code == RealDebridException.NoSuchThing)
        {
            // The user removed it
        }
    }

    // The most it answers at once is 5,000, but then every torrent's links are empty, which they aren't at its default of 100
    private const int TorrentsAtOnce = 100;
    private const int DownloadsAtOnce = 5_000;

    // A list of everything, by so many at once; a page after the last has nothing in it. What's added between two pages moves
    // the last of one to the next
    private async Task<IReadOnlyList<JsonElement>> ListAsync(AccountInfo account, string path, int atOnce, CancellationToken cancellationToken)
    {
        var all = new List<JsonElement>();
        for (var page = 1; ; page++)
        {
            var answer = await AskAsync(account, HttpMethod.Get, $"{path}?limit={atOnce}&page={page}", null, Address.Host, remote: false, cancellationToken).ConfigureAwait(false);
            JsonElement[] listed = answer.ValueKind == JsonValueKind.Array ? [.. answer.EnumerateArray()] : [];
            all.AddRange(listed);
            if (listed.Length < atOnce)
            {
                return [.. all.DistinctBy(item => TextOf(item, "id"))];
            }
        }
    }

    /// <summary>Adds a torrent by its magnet link; Real-Debrid then finds out what's in it.</summary>
    public Task<TorrentId> AddMagnetAsync(Uri magnet, CancellationToken cancellationToken) =>
        AddTorrentAsync(HttpMethod.Post, "torrents/addMagnet", Form(new() { ["magnet"] = magnet.OriginalString }), cancellationToken);

    /// <summary>Adds a torrent by its torrent file.</summary>
    public Task<TorrentId> AddTorrentAsync(byte[] file, CancellationToken cancellationToken) =>
        AddTorrentAsync(HttpMethod.Put, "torrents/addTorrent", () => new ByteArrayContent(file) { Headers = { ContentType = new("application/x-bittorrent") } }, cancellationToken);

    private async Task<TorrentId> AddTorrentAsync(HttpMethod method, string path, Func<HttpContent> content, CancellationToken cancellationToken)
    {
        var account = "";
        var added = await AskAsync(method, path, content, Address.Host, remote: false, cancellationToken, answered: by => account = by.Id).ConfigureAwait(false);
        return TextOf(added, "id") is { } id ? new TorrentId(account, id) : throw Refusal(-1, null, Address.Host, remote: false);
    }

    /// <summary>What Real-Debrid is doing with a torrent, and what's in it.</summary>
    public async Task<TorrentInfo> TorrentAsync(TorrentId torrent, CancellationToken cancellationToken)
    {
        var info = await AskAsync(HttpMethod.Get, $"torrents/info/{Uri.EscapeDataString(torrent.Id)}", null, torrent, cancellationToken).ConfigureAwait(false);
        return new TorrentInfo(TextOf(info, "original_filename") ?? TextOf(info, "filename") ?? "", TextOf(info, "hash") ?? torrent.Id, TextOf(info, "status") ?? "", NumberOf(info, "progress") ?? 0,
            [.. ItemsOf(info, "files").Select(file => new TorrentFile(NumberOf(file, "id") ?? 0, TextOf(file, "path") ?? "", NumberOf(file, "bytes"), NumberOf(file, "selected") == 1))],
            LinksOf(info));
    }

    /// <summary>A torrent in any of the accounts, by Real-Debrid's id for it, and in which.</summary>
    /// <exception cref="RealDebridException">It's in none of them (<see cref="RealDebridException.NoSuchThing"/>)</exception>
    public async Task<(TorrentId Torrent, TorrentInfo Info)> FindTorrentAsync(string id, CancellationToken cancellationToken)
    {
        var known = accounts.OfService(Service);
        for (var i = 0; i < known.Count; i++)
        {
            try
            {
                var torrent = new TorrentId(known[i].Id, id);
                return (torrent, await TorrentAsync(torrent, cancellationToken).ConfigureAwait(false));
            }
            catch (RealDebridException ex) when ((ex.IsAboutAccount || ex.Code == RealDebridException.NoSuchThing) && i < known.Count - 1)
            {
                // Maybe in the next one
            }
        }
        throw new TransferException(texts.Of("notSignedIn"), TransferErrorKind.Unauthorized, side: TransferSide.Source);
    }

    /// <summary>Has Real-Debrid download these files of a torrent, or all of them.</summary>
    public async Task SelectAsync(TorrentId torrent, IReadOnlyCollection<long>? files, CancellationToken cancellationToken)
    {
        try
        {
            await AskAsync(HttpMethod.Post, $"torrents/selectFiles/{Uri.EscapeDataString(torrent.Id)}", Form(new() { ["files"] = files == null ? "all" : string.Join(',', files) }), torrent, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (RealDebridException ex) when (ex.Code == RealDebridException.DoneAlready)
        {
            // By a run of the transfer that stopped before it knew
        }
    }

    /// <summary>Takes a torrent out of the account's list; one that isn't there any more is as good.</summary>
    public async Task DeleteAsync(TorrentId torrent, CancellationToken cancellationToken)
    {
        try
        {
            await AskAsync(HttpMethod.Delete, $"torrents/delete/{Uri.EscapeDataString(torrent.Id)}", null, torrent, cancellationToken).ConfigureAwait(false);
        }
        catch (RealDebridException ex) when (ex.Code == RealDebridException.NoSuchThing)
        {
            // The user removed it
        }
    }

    // Of the account a torrent or a download is in, which has to be signed in still
    private async Task<JsonElement> AskAsync(HttpMethod method, string path, Func<HttpContent>? content, TorrentId torrent, CancellationToken cancellationToken) =>
        accounts.OfService(Service).FirstOrDefault(account => account.Id == torrent.Account) is { } account
            ? await AskAsync(account, method, path, content, Address.Host, remote: false, cancellationToken).ConfigureAwait(false)
            : throw new TransferException(texts.Of("notSignedIn"), TransferErrorKind.Unauthorized, side: TransferSide.Source);

    private static Func<HttpContent> Form(Dictionary<string, string> fields) => () => new FormUrlEncodedContent(fields);

    private static IReadOnlyList<Uri> LinksOf(JsonElement torrent) =>
        [.. ItemsOf(torrent, "links").Select(link => link.ValueKind == JsonValueKind.String && Uri.TryCreate(link.GetString(), UriKind.Absolute, out var found) ? found : null).OfType<Uri>()];

    private static DateTimeOffset? TimeOf(JsonElement element, string name) =>
        DateTimeOffset.TryParse(TextOf(element, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    private static JsonElement[] ItemsOf(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Array ? [.. items.EnumerateArray()] : [];

    private async Task<IReadOnlyList<Uri>> LinksAsync(string path, Uri link, CancellationToken cancellationToken)
    {
        var found = await AskAsync(HttpMethod.Post, path, Form(new() { ["link"] = link.AbsoluteUri }), link.Host, remote: false, cancellationToken).ConfigureAwait(false);
        return found.ValueKind != JsonValueKind.Array ? [] :
        [
            .. found.EnumerateArray()
                .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() : TextOf(item, "link"))
                .Select(text => Uri.TryCreate(text, UriKind.Absolute, out var found) ? found : null)
                .OfType<Uri>()
                .Distinct()
        ];
    }

    private async Task<JsonElement> AskAsync(HttpMethod method, string path, Func<HttpContent>? content, string host, bool remote, CancellationToken cancellationToken,
        Action<AccountInfo>? answered = null)
    {
        var known = accounts.OfService(Service);
        if (known.Count == 0)
        {
            throw new TransferException(texts.Of("notSignedIn"), TransferErrorKind.Unauthorized, side: TransferSide.Source);
        }
        for (var i = 0; ; i++)
        {
            try
            {
                var answer = await AskAsync(known[i], method, path, content, host, remote, cancellationToken).ConfigureAwait(false);
                answered?.Invoke(known[i]);
                return answer;
            }
            catch (RealDebridException ex) when (ex.IsAboutAccount && i < known.Count - 1)
            {
                // The next one may do better
            }
        }
    }

    private async Task<JsonElement> AskAsync(AccountInfo account, HttpMethod method, string path, Func<HttpContent>? content, string host, bool remote, CancellationToken cancellationToken)
    {
        for (string? refused = null; ;)
        {
            var token = await accounts.GetTokenAsync(Service, account.Id, refresh: false, cancellationToken).ConfigureAwait(false);
            if (token == refused)
            {
                token = await accounts.GetTokenAsync(Service, account.Id, refresh: true, cancellationToken).ConfigureAwait(false);
            }
            using var request = new HttpRequestMessage(method, new Uri(Address, path)) { Content = content?.Invoke() };
            request.Headers.Authorization = new("Bearer", token);
            await _pace.WaitAsync(cancellationToken).ConfigureAwait(false);
            using var response = await SendAsync(client, request, texts, cancellationToken).ConfigureAwait(false);
            // A token that's no good any more is replaced once, unless another request had that done already
            if (response.StatusCode == HttpStatusCode.Unauthorized && refused == null)
            {
                refused = token;
                continue;
            }
            var body = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
            // Nothing to say, as after selecting a torrent's files, isn't an answer that can't be read
            if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.Accepted)
            {
                return body ?? default;
            }
            return response.IsSuccessStatusCode && body is { } answer
                ? answer
                : throw Refusal((int)((body is { } problem ? NumberOf(problem, "error_code") : null) ?? CodeOf(response.StatusCode)), body is { } said ? TextOf(said, "error") : null, host, remote);
        }
    }

    /// <summary>Sends a request, with a failure to get an answer in the terms of a failed transfer.</summary>
    internal static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request, Texts texts, CancellationToken cancellationToken)
    {
        try
        {
            return await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new TransferException(texts.Of("unreachable", ("reason", ex.Message)), TransferErrorKind.Network, isTransient: true, TransferSide.Source, innerException: ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TransferException(texts.Of("unreachable", ("reason", ex.InnerException?.Message ?? ex.Message)), TransferErrorKind.Timeout, isTransient: true, TransferSide.Source, innerException: ex);
        }
    }

    /// <summary>An answer's JSON, or <c>null</c> when it has none, such as an error page of something in between.</summary>
    internal static async Task<JsonElement?> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string? TextOf(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    internal static long? NumberOf(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    // 0 is how it says that it doesn't know
    private static long? LengthOf(JsonElement file) => NumberOf(file, "filesize") is > 0 and var length ? length : null;

    // For an answer without a number of its own
    private static int CodeOf(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => 8,
        HttpStatusCode.Forbidden => 9,
        HttpStatusCode.NotFound => 7,
        HttpStatusCode.TooManyRequests => 34,
        >= HttpStatusCode.InternalServerError => -1,
        _ => 0
    };

    // What Real-Debrid's numbers mean for a transfer: whether trying again helps, and after how long. It says no times
    // itself, so a limit is looked at again every hour, and what may pass sooner more often
    private RealDebridException Refusal(int code, string? reason, string host, bool remote)
    {
        var (key, kind, transient, minutes) = code switch
        {
            8 => ("signInAgain", TransferErrorKind.Unauthorized, false, 0),
            9 or 20 => ("needsPremium", TransferErrorKind.AccessDenied, false, 0),
            14 or 15 => ("locked", TransferErrorKind.AccessDenied, false, 0),
            RealDebridException.AddressRefused => (remote ? "addressRemote" : "address", TransferErrorKind.AccessDenied, false, 0),
            6 or 7 or 24 => ("gone", TransferErrorKind.NotFound, false, 0),
            28 or 35 => ("blocked", TransferErrorKind.NotFound, false, 0),
            26 or 29 => ("tooBig", TransferErrorKind.Unsupported, false, 0),
            30 => ("notATorrent", TransferErrorKind.Unsupported, false, 0),
            33 => ("torrentActive", TransferErrorKind.RateLimited, true, 5),
            16 => ("unsupported", TransferErrorKind.Unsupported, false, 0),
            17 or 19 or 25 => ("down", TransferErrorKind.Network, true, 15),
            18 or 23 => ("limit", TransferErrorKind.QuotaExceeded, false, 60),
            36 => ("fairUse", TransferErrorKind.QuotaExceeded, false, 60),
            5 or 34 => ("busy", TransferErrorKind.RateLimited, true, 1),
            21 => ("busy", TransferErrorKind.RateLimited, true, 5),
            -1 => ("refused", TransferErrorKind.Network, true, 0),
            _ => ("refused", TransferErrorKind.Protocol, false, 0)
        };
        return new RealDebridException(code, texts.Of(key, ("host", host), ("reason", reason ?? $"{code}")), kind, transient, minutes > 0 ? TimeSpan.FromMinutes(minutes) : null);
    }
}

/// <summary>
/// Lets only so many requests out in a time, in order; the next one waits until the oldest is that long ago.
/// </summary>
internal sealed class Pace(int most, TimeSpan span, TimeProvider time)
{
    private readonly Lock _lock = new();
    private readonly Queue<DateTimeOffset> _sent = [];

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            TimeSpan wait;
            lock (_lock)
            {
                var now = time.GetUtcNow();
                while (_sent.TryPeek(out var oldest) && now - oldest >= span)
                {
                    _sent.Dequeue();
                }
                if (_sent.Count < most)
                {
                    _sent.Enqueue(now);
                    return;
                }
                wait = _sent.Peek() + span - now;
            }
            await Task.Delay(wait + TimeSpan.FromMilliseconds(1), time, cancellationToken).ConfigureAwait(false);
        }
    }
}
