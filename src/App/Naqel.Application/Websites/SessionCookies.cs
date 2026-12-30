using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// The cookies of the sites the user isn't signed in to with cookies, for as long as Naqel runs, as in a browser's private
/// window: some links lead to their file only with a cookie their site set just before.
/// </summary>
internal sealed class SessionCookies
{
    // As browsers have it; more would be a site filling them
    private const int MostPerDomain = 50;
    private const int Most = 2_000;

    private readonly Lock _lock = new();
    // The oldest first
    private readonly List<WebsiteCookie> _cookies = [];

    /// <summary>Keeps a cookie instead of the one before, or forgets it once it ended.</summary>
    public void Set(WebsiteCookie cookie, DateTimeOffset now)
    {
        lock (_lock)
        {
            _cookies.RemoveAll(known => known.IsSameAs(cookie));
            if (cookie.HasEnded(now))
            {
                return;
            }
            if (_cookies.Count(known => known.Domain == cookie.Domain) >= MostPerDomain)
            {
                _cookies.RemoveAt(_cookies.FindIndex(known => known.Domain == cookie.Domain));
            }
            if (_cookies.Count >= Most)
            {
                _cookies.RemoveAt(0);
            }
            _cookies.Add(cookie);
        }
    }

    /// <summary>Those a browser sends to <paramref name="uri"/>.</summary>
    public IReadOnlyList<WebsiteCookie> For(Uri uri, DateTimeOffset now)
    {
        lock (_lock)
        {
            return [.. _cookies.Where(cookie => cookie.IsSentTo(uri) && !cookie.HasEnded(now))];
        }
    }

    /// <summary>Forgets those of a site, which know it as whoever the user was there.</summary>
    public void Forget(string site)
    {
        lock (_lock)
        {
            _cookies.RemoveAll(cookie => cookie.IsFor(site));
        }
    }
}
