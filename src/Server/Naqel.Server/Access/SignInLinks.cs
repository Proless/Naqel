using System.Security.Cryptography;

namespace Naqel.Server.Access;

/// <summary>
/// Links that sign a browser in once, within a minute: for the desktop app's own window, and for the desktop app's
/// window on a server, which asks for one with its API key (ADR-0020). Each is a token of 256 random bits, kept in
/// memory until it's used or old.
/// </summary>
internal sealed class SignInLinks(TimeProvider time)
{
    /// <summary>How long a link works, unused.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    /// <summary>Where a link's token is redeemed, under the API's path.</summary>
    public const string Path = "auth/link";

    private readonly Lock _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _tokens = new(StringComparer.Ordinal);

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
            _tokens[token] = now + Lifetime;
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

    /// <summary>A link's path for a new token, under <paramref name="pathBase"/>, such as a proxy's.</summary>
    public string NewLink(PathString pathBase) => $"{pathBase}/api/{NaqelServer.ApiVersion}/{Path}?token={NewToken()}";
}
