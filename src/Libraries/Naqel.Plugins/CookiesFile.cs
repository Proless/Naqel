using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Naqel.Plugins;

/// <summary>
/// Cookies as a <c>cookies.txt</c>, the form in which programs such as curl, wget and yt-dlp take and leave them, and browser
/// extensions export them.
/// </summary>
public static partial class CookiesFile
{
    // The first line programs know such a file by
    private const string Header = "# Netscape HTTP Cookie File\n";
    private const string HttpOnlyPrefix = "#HttpOnly_";
    // The end of the year 9999, the last a date can be
    private const long MostSeconds = 253_402_300_799;

    /// <summary>The cookies as such a file's text.</summary>
    public static string Write(IEnumerable<WebsiteCookie> cookies)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        var text = new StringBuilder(Header);
        foreach (var cookie in cookies)
        {
            text.AppendJoin('\t', cookie.Domain, cookie.Domain.StartsWith('.') ? "TRUE" : "FALSE", cookie.Path, cookie.Secure ? "TRUE" : "FALSE",
                (cookie.Expires?.ToUnixTimeSeconds() ?? 0).ToString(CultureInfo.InvariantCulture), cookie.Name, cookie.Value).Append('\n');
        }
        return text.ToString();
    }

    /// <summary>The cookies in such a file's text; a line that isn't one is passed over.</summary>
    public static IReadOnlyList<WebsiteCookie> Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return [.. text.Trim().TrimStart('\uFEFF').Split('\n').Select(FromLine).OfType<WebsiteCookie>()];
    }

    // domain, for its subdomains too, path, https only, expiry, name, value; copied text can have lost its tabs
    private static WebsiteCookie? FromLine(string line)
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
        if (parts.Length is not (6 or 7) || !bool.TryParse(parts[1], out var subdomains) || !bool.TryParse(parts[3], out var secure) || parts[5].Length == 0)
        {
            return null;
        }
        var host = parts[0].Trim().TrimStart('.').ToLowerInvariant();
        return Uri.CheckHostName(host) == UriHostNameType.Unknown ? null : new WebsiteCookie(subdomains ? "." + host : host, parts[5], parts.Length > 6 ? parts[6] : "")
        {
            Path = parts[2].StartsWith('/') ? parts[2] : "/",
            Secure = secure,
            Expires = double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 1 and <= MostSeconds ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null
        };
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
