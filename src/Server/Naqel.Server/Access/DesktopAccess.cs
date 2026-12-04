using System.Security.Cryptography;

namespace Naqel.Server.Access;

/// <summary>
/// Who may use the desktop app's own API: only its window. The app hands the window a link with a token that signs in
/// once, within a minute, for a cookie that lasts as long as the app runs; there's no password and there are no API
/// keys. The cookie's keys are kept in memory only, so a sign-in never outlives the app.
/// </summary>
internal sealed class DesktopAccess(TimeProvider time)
{
    /// <summary>How long a sign-in link works, unused.</summary>
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _tokens = new(StringComparer.Ordinal);

    /// <summary>This run's, so a cookie from another run, or another app's, isn't taken.</summary>
    public string Stamp { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>A token for one sign-in.</summary>
    public string NewToken()
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        lock (_lock)
        {
            var now = time.GetUtcNow();
            // Those never used go, so the links handed out don't pile up
            foreach (var expired in _tokens.Where(each => each.Value <= now).Select(each => each.Key).ToList())
            {
                _tokens.Remove(expired);
            }
            _tokens[token] = now + TokenLifetime;
        }
        return token;
    }

    /// <summary>
    /// Whether the token is one handed out and still unused; it can't be used again. Tokens are 256 random bits, so
    /// looking one up isn't something to time.
    /// </summary>
    public bool Redeem(string token)
    {
        lock (_lock)
        {
            return _tokens.Remove(token, out var until) && time.GetUtcNow() < until;
        }
    }
}
