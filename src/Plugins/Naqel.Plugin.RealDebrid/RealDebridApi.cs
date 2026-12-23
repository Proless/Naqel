using System.Globalization;
using System.Net;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Plugin.RealDebrid;

/// <summary>What Real-Debrid says of a file host's link without fetching the file.</summary>
internal sealed record CheckedFile(string? Name, long? Length);

/// <summary>A file host's file as Real-Debrid hands it out: a link of its own to download it from.</summary>
internal sealed record ReadyFile(Uri Download, string? Name, long? Length, int? MaxConnections);

/// <summary>
/// Something Real-Debrid refused, by its error's number, in the terms of a failed transfer.
/// </summary>
internal sealed class RealDebridException(int code, string message, TransferErrorKind kind, bool isTransient, TimeSpan? retryDelay)
    : TransferException(message, kind, isTransient, TransferSide.Source, retryDelay)
{
    /// <summary>The address asked from isn't one Real-Debrid serves.</summary>
    public const int AddressRefused = 22;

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
        var file = await AskAsync(HttpMethod.Post, "unrestrict/check", new() { ["link"] = link.AbsoluteUri }, link.Host, remote: false, cancellationToken).ConfigureAwait(false);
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
        var file = await AskAsync(HttpMethod.Post, "unrestrict/link", form, link.Host, remote, cancellationToken).ConfigureAwait(false);
        return Uri.TryCreate(TextOf(file, "download"), UriKind.Absolute, out var download)
            ? new ReadyFile(download, TextOf(file, "filename"), LengthOf(file), NumberOf(file, "chunks") is > 0 and <= 64 and var chunks ? (int)chunks : null)
            : throw Refusal(-1, null, link.Host, remote);
    }

    /// <summary>The links in a file host's folder, or on a page of links; none when it has none.</summary>
    public Task<IReadOnlyList<Uri>> FolderAsync(Uri link, CancellationToken cancellationToken) => LinksAsync("unrestrict/folder", link, cancellationToken);

    /// <summary>The links in a link container, such as a DLC file, which Real-Debrid fetches and reads.</summary>
    public Task<IReadOnlyList<Uri>> ContainerAsync(Uri link, CancellationToken cancellationToken) => LinksAsync("unrestrict/containerLink", link, cancellationToken);

    /// <summary>Whose the first account is, and until when it's premium.</summary>
    public async Task<string> DescribeAccountAsync(CancellationToken cancellationToken)
    {
        var user = await AskAsync(HttpMethod.Get, "user", null, Address.Host, remote: false, cancellationToken).ConfigureAwait(false);
        var name = TextOf(user, "username") ?? "";
        return TextOf(user, "type") == "premium" && DateTimeOffset.TryParse(TextOf(user, "expiration"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var until)
            ? texts.Of("premium", ("name", name), ("date", texts.DayOf(until)))
            : texts.Of("free", ("name", name));
    }

    private async Task<IReadOnlyList<Uri>> LinksAsync(string path, Uri link, CancellationToken cancellationToken)
    {
        var found = await AskAsync(HttpMethod.Post, path, new() { ["link"] = link.AbsoluteUri }, link.Host, remote: false, cancellationToken).ConfigureAwait(false);
        return found.ValueKind != JsonValueKind.Array ? [] :
        [
            .. found.EnumerateArray()
                .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() : TextOf(item, "link"))
                .Select(text => Uri.TryCreate(text, UriKind.Absolute, out var found) ? found : null)
                .OfType<Uri>()
                .Distinct()
        ];
    }

    private async Task<JsonElement> AskAsync(HttpMethod method, string path, Dictionary<string, string>? form, string host, bool remote, CancellationToken cancellationToken)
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
                return await AskAsync(known[i], method, path, form, host, remote, cancellationToken).ConfigureAwait(false);
            }
            catch (RealDebridException ex) when (ex.IsAboutAccount && i < known.Count - 1)
            {
                // The next one may do better
            }
        }
    }

    private async Task<JsonElement> AskAsync(AccountInfo account, HttpMethod method, string path, Dictionary<string, string>? form, string host, bool remote, CancellationToken cancellationToken)
    {
        for (string? refused = null; ;)
        {
            var token = await accounts.GetTokenAsync(Service, account.Id, refresh: false, cancellationToken).ConfigureAwait(false);
            if (token == refused)
            {
                token = await accounts.GetTokenAsync(Service, account.Id, refresh: true, cancellationToken).ConfigureAwait(false);
            }
            using var request = new HttpRequestMessage(method, new Uri(Address, path)) { Content = form == null ? null : new FormUrlEncodedContent(form) };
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
