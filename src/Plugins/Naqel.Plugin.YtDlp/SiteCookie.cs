using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// One cookie of a site the user signed in to, as a browser has it.
/// </summary>
/// <param name="Domain">The host it's for, with a leading dot where it's for its subdomains too</param>
/// <param name="Path">The path it's for</param>
/// <param name="Secure">Whether it's only for https</param>
/// <param name="Expires">When it ends, in seconds since 1970, or 0 for one that lasts as long as the browser runs</param>
/// <param name="Name">Its name</param>
/// <param name="Value">Its value</param>
public sealed partial record SiteCookie(string Domain, string Path, bool Secure, long Expires, string Name, string Value)
{
    // The first line yt-dlp takes a file of cookies by
    private const string Header = "# Netscape HTTP Cookie File\n";
    private const string HttpOnlyPrefix = "#HttpOnly_";

    /// <summary>
    /// The cookies in what the user copied or exported from a browser: a <c>cookies.txt</c>, as yt-dlp and curl take it, a
    /// list as JSON, as browser extensions export it, or the value of a <c>Cookie</c> header, which then are all for
    /// <paramref name="site"/>. What isn't a cookie is passed over.
    /// </summary>
    public static IReadOnlyList<SiteCookie> Parse(string text, string site)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(site);
        var trimmed = text.Trim().TrimStart('﻿');
        if (trimmed.StartsWith('[') || trimmed.StartsWith('{'))
        {
            return FromJson(trimmed);
        }
        List<SiteCookie> cookies = [.. trimmed.Split('\n').Select(FromLine).OfType<SiteCookie>()];
        return cookies.Count > 0 || trimmed.Contains('\n') ? cookies : FromHeader(trimmed, site);
    }

    /// <summary>The cookies as a <c>cookies.txt</c>.</summary>
    public static string ToText(IEnumerable<SiteCookie> cookies)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        var text = new StringBuilder(Header);
        foreach (var cookie in cookies)
        {
            text.AppendJoin('\t', cookie.Domain, cookie.Domain.StartsWith('.') ? "TRUE" : "FALSE", cookie.Path, cookie.Secure ? "TRUE" : "FALSE",
                cookie.Expires.ToString(CultureInfo.InvariantCulture), cookie.Name, cookie.Value).Append('\n');
        }
        return text.ToString();
    }

    /// <summary>
    /// The cookies yt-dlp ended with, <paramref name="after"/>, that belong to those it was given,
    /// <paramref name="before"/>: the same ones, renewed, and others the same hosts set. It's also given other sites'.
    /// </summary>
    public static IReadOnlyList<SiteCookie> Renewed(IReadOnlyList<SiteCookie> before, IReadOnlyList<SiteCookie> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var hosts = before.Select(cookie => cookie.Domain).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. after.Where(cookie => hosts.Contains(cookie.Domain))];
    }

    /// <summary>
    /// Whether a browser at <paramref name="site"/>, or at one of its subdomains, sends it: one for the site itself, for
    /// its subdomains, or for a domain the site is in.
    /// </summary>
    public bool IsFor(string site)
    {
        ArgumentNullException.ThrowIfNull(site);
        var domain = Domain.TrimStart('.');
        return YtDlpSites.IsWithin(domain, site) || YtDlpSites.IsWithin(site, domain);
    }

    /// <summary>Whether it ended before <paramref name="now"/>.</summary>
    public bool HasEnded(DateTimeOffset now) => Expires > 0 && Expires <= now.ToUnixTimeSeconds();

    // domain, for its subdomains too, path, https only, expiry, name, value; copied text can have lost its tabs
    private static SiteCookie? FromLine(string line)
    {
        line = line.TrimEnd('\r');
        if (line.StartsWith(HttpOnlyPrefix, StringComparison.Ordinal))
        {
            line = line[HttpOnlyPrefix.Length..];
        }
        if (line.StartsWith('#'))
        {
            return null;
        }
        var parts = line.Split('\t');
        if (parts.Length < 6)
        {
            parts = Spaces().Split(line.Trim(), 7);
        }
        return parts.Length is 6 or 7 && FlagOf(parts[1]) is { } subdomains && FlagOf(parts[3]) is { } secure
            ? Of(parts[0], subdomains, parts[2], secure, SecondsOf(parts[4]), parts[5], parts.Length > 6 ? parts[6] : "")
            : null;
    }

    // As Cookie-Editor, EditThisCookie and others export them: a list, or an object with one, each with these names or close to them
    private static IReadOnlyList<SiteCookie> FromJson(string text)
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
            }).OfType<SiteCookie>()];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // Copied from a request in the browser's developer tools
    private static IReadOnlyList<SiteCookie> FromHeader(string text, string site)
    {
        const string name = "Cookie:";
        var pairs = text.StartsWith(name, StringComparison.OrdinalIgnoreCase) ? text[name.Length..] : text;
        return [.. pairs.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(pair => pair.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .Select(pair => Of(site, subdomains: true, "/", secure: true, 0, pair[0].Trim(), pair[1].Trim())).OfType<SiteCookie>()];
    }

    // Nothing for what no browser has, or what would break the file's lines
    private static SiteCookie? Of(string domain, bool subdomains, string path, bool secure, double expires, string name, string value)
    {
        var host = domain.Trim().TrimStart('.').ToLowerInvariant();
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown || name.Length == 0 || $"{path}{name}{value}".Any(char.IsControl))
        {
            return null;
        }
        // Some have milliseconds
        var seconds = expires > 100_000_000_000 ? expires / 1000 : expires;
        return new SiteCookie(subdomains ? "." + host : host, path.StartsWith('/') ? path : "/", secure, seconds > 0 ? (long)seconds : 0, name, value);
    }

    private static bool? FlagOf(string text) => bool.TryParse(text, out var flag) ? flag : null;

    private static double SecondsOf(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && double.IsFinite(seconds) ? seconds : 0;

    private static string? TextOf(JsonElement cookie, string name) =>
        cookie.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool? IsTrue(JsonElement cookie, string name) =>
        cookie.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;

    private static double? NumberOf(JsonElement cookie, string name) =>
        cookie.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
