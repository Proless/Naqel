using System.Globalization;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// Cookies as browsers, exports and servers have them.
/// </summary>
internal static class WebsiteCookies
{
    /// <summary>
    /// The cookies in what the user copied or exported from a browser: a <c>cookies.txt</c>, a list as JSON, as browser
    /// extensions export it, or the value of a <c>Cookie</c> header, which then are all for <paramref name="site"/>. What isn't
    /// a cookie is passed over.
    /// </summary>
    public static IReadOnlyList<WebsiteCookie> Parse(string text, string site)
    {
        var trimmed = text.Trim().TrimStart('\uFEFF');
        if (trimmed.StartsWith('[') || trimmed.StartsWith('{'))
        {
            return FromJson(trimmed);
        }
        var cookies = CookiesFile.Read(trimmed);
        return cookies.Count > 0 || trimmed.Contains('\n') ? cookies : FromHeader(trimmed, site);
    }

    /// <summary>
    /// The cookie a server's <c>Set-Cookie</c> header sets, or <c>null</c> for one a browser would refuse, such as for another
    /// site. One it deletes has ended (<see cref="HasEnded"/>).
    /// </summary>
    public static WebsiteCookie? FromSetCookie(Uri from, string header, DateTimeOffset now)
    {
        var parts = header.Split(';', StringSplitOptions.TrimEntries);
        var pair = parts[0].Split('=', 2, StringSplitOptions.TrimEntries);
        if (pair.Length < 2)
        {
            return null;
        }
        var host = from.IdnHost;
        string? domain = null;
        string? path = null;
        var secure = false;
        DateTimeOffset? expires = null;
        DateTimeOffset? lasts = null;
        foreach (var attribute in parts.Skip(1).Select(part => part.Split('=', 2, StringSplitOptions.TrimEntries)))
        {
            var value = attribute.Length > 1 ? attribute[1] : "";
            switch (attribute[0].ToLowerInvariant())
            {
                case "domain" when value.Length > 0:
                    domain = value.TrimStart('.');
                    break;
                case "path":
                    path = value;
                    break;
                case "secure":
                    secure = true;
                    break;
                case "max-age" when long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seconds):
                    lasts = seconds <= 0 ? DateTimeOffset.UnixEpoch : now.AddSeconds(Math.Min(seconds, TimeSpan.SecondsPerDay * 400));
                    break;
                case "expires" when DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date):
                    expires = date;
                    break;
            }
        }
        // For itself or a domain it's in, but not for all there is under .com
        var itself = domain == null || domain.Equals(host, StringComparison.OrdinalIgnoreCase) && !domain.Contains('.');
        if (!itself && !(domain!.Contains('.') && IsWithin(host, domain)))
        {
            return null;
        }
        var folder = from.AbsolutePath[..from.AbsolutePath.LastIndexOf('/')];
        var ends = lasts ?? expires;
        var cookie = Of(domain ?? host, !itself && from.HostNameType == UriHostNameType.Dns, path is ['/', ..] ? path : folder, secure, ends?.ToUnixTimeSeconds() ?? 0, pair[0], pair[1]);
        return cookie == null || ends == null || cookie.Expires != null ? cookie : cookie with { Expires = DateTimeOffset.UnixEpoch };
    }

    /// <summary>
    /// A cookie, or <c>null</c> for what no browser has, or what would break the lines of a <c>cookies.txt</c>.
    /// </summary>
    /// <param name="domain">Its host or domain, with or without a leading dot</param>
    /// <param name="subdomains">Whether it's for the subdomains too</param>
    /// <param name="path">Its path</param>
    /// <param name="secure">Whether it's only for https</param>
    /// <param name="expires">When it ends, in seconds since 1970, or in milliseconds, as some have it; 0 or less for never</param>
    /// <param name="name">Its name</param>
    /// <param name="value">Its value</param>
    public static WebsiteCookie? Of(string domain, bool subdomains, string path, bool secure, double expires, string name, string value)
    {
        var host = domain.Trim().TrimStart('.').ToLowerInvariant();
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown || name.Length == 0 || $"{path}{name}{value}".Any(char.IsControl) || name.Contains(';') || value.Contains(';'))
        {
            return null;
        }
        var seconds = Math.Min(expires > 100_000_000_000 ? expires / 1000 : expires, DateTimeOffset.MaxValue.ToUnixTimeSeconds());
        return new WebsiteCookie(subdomains ? "." + host : host, name, value)
        {
            Path = path.StartsWith('/') ? path : "/",
            Secure = secure,
            Expires = seconds >= 1 ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null
        };
    }

    /// <summary>Whether it ended before <paramref name="now"/>.</summary>
    public static bool HasEnded(this WebsiteCookie cookie, DateTimeOffset now) => cookie.Expires <= now;

    /// <summary>Whether a browser sends it with a request to <paramref name="uri"/>.</summary>
    public static bool IsSentTo(this WebsiteCookie cookie, Uri uri)
    {
        var domain = cookie.Domain.TrimStart('.');
        var path = uri.AbsolutePath;
        return (domain.Equals(uri.IdnHost, StringComparison.OrdinalIgnoreCase) || cookie.Domain.StartsWith('.') && IsWithin(uri.IdnHost, domain))
            && path.StartsWith(cookie.Path, StringComparison.Ordinal) && (path.Length == cookie.Path.Length || cookie.Path.EndsWith('/') || path[cookie.Path.Length] == '/')
            && (!cookie.Secure || uri.Scheme == Uri.UriSchemeHttps);
    }

    /// <summary>Whether two are the same cookie, of which there's only the later one.</summary>
    public static bool IsSameAs(this WebsiteCookie cookie, WebsiteCookie other) =>
        cookie.Name == other.Name && cookie.Path == other.Path && cookie.Domain.TrimStart('.').Equals(other.Domain.TrimStart('.'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a host is a site, or one of its subdomains.</summary>
    public static bool IsWithin(string host, string site) =>
        host.Equals(site, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase);

    // As Cookie-Editor, EditThisCookie and others export them: a list, or an object with one, each with these names or close to them
    private static IReadOnlyList<WebsiteCookie> FromJson(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var list = document.RootElement;
            if (list.ValueKind == JsonValueKind.Object && list.TryGetProperty("cookies", out var inside))
            {
                list = inside;
            }
            return list.ValueKind != JsonValueKind.Array ? [] : [.. list.EnumerateArray().Where(cookie => cookie.ValueKind == JsonValueKind.Object).Select(cookie =>
            {
                var domain = TextOf(cookie, "domain") ?? TextOf(cookie, "host") ?? "";
                return Of(domain, IsTrue(cookie, "hostOnly") is { } hostOnly ? !hostOnly : domain.StartsWith('.'), TextOf(cookie, "path") ?? "/", IsTrue(cookie, "secure") ?? false,
                    NumberOf(cookie, "expirationDate") ?? NumberOf(cookie, "expires") ?? 0, TextOf(cookie, "name") ?? "", TextOf(cookie, "value") ?? "");
            }).OfType<WebsiteCookie>()];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // Copied from a request in the browser's developer tools
    private static IReadOnlyList<WebsiteCookie> FromHeader(string text, string site)
    {
        const string name = "Cookie:";
        var pairs = text.StartsWith(name, StringComparison.OrdinalIgnoreCase) ? text[name.Length..] : text;
        return [.. pairs.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(pair => pair.Split('=', 2, StringSplitOptions.TrimEntries))
            .Where(pair => pair.Length == 2)
            .Select(pair => Of(site, subdomains: site.Contains('.'), "/", secure: site.Contains('.'), 0, pair[0], pair[1])).OfType<WebsiteCookie>()];
    }

    private static string? TextOf(JsonElement cookie, string name) =>
        cookie.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool? IsTrue(JsonElement cookie, string name) =>
        cookie.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;

    private static double? NumberOf(JsonElement cookie, string name) =>
        cookie.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}
