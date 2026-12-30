namespace Naqel.Plugins;

/// <summary>
/// The websites the user signed in to, for a plugin that asks sites something itself, such as with a program of its own.
/// What Naqel downloads for a plugin (<see cref="IDownloads"/>) is signed in without this.
/// </summary>
/// <remarks>
/// Only for a plugin that says it uses them: its project has <c>NaqelPluginUses</c> set to <c>website-accounts</c>
/// (<see cref="PluginUses.WebsiteAccounts"/>), and the user is told before they install it. Send each cookie and password only to its
/// own site, and keep none of them: ask again each time, as they change.
/// </remarks>
public interface IWebsites
{
    /// <summary>
    /// The sites the user is signed in to, each with its cookies, or a user name and a password.
    /// </summary>
    /// <param name="cancellationToken">Stops asking</param>
    /// <exception cref="InvalidOperationException">The plugin doesn't say it uses them</exception>
    Task<IReadOnlyList<WebsiteSignIn>> GetSignInsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Gives back the cookies as the sites left them, once the plugin is done, as many sites renew theirs and take the ones
    /// before no more. Naqel keeps what changed, each for its own site, unless the user signed out of it, or in again, meanwhile.
    /// </summary>
    /// <param name="given">The sign-ins the plugin was given</param>
    /// <param name="cookies">All cookies there are now, of every site</param>
    /// <param name="cancellationToken">Stops it</param>
    /// <exception cref="InvalidOperationException">The plugin doesn't say it uses them</exception>
    Task RenewAsync(IReadOnlyList<WebsiteSignIn> given, IReadOnlyList<WebsiteCookie> cookies, CancellationToken cancellationToken);
}

/// <summary>
/// A website the user is signed in to.
/// </summary>
/// <param name="Site">Its domain, such as <c>example.com</c>; the sign-in is for its subdomains too</param>
public sealed record WebsiteSignIn(string Site)
{
    // Short links, and the sites they're of, whose sign-in they need
    private static readonly Dictionary<string, string> ShortNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtu.be"] = "youtube.com",
        ["youtube-nocookie.com"] = "youtube.com",
        ["dai.ly"] = "dailymotion.com",
        ["fb.watch"] = "facebook.com",
        ["b23.tv"] = "bilibili.com"
    };

    /// <summary>Its cookies, or none where the user gave a password. Some can be for other domains the site signs in with.</summary>
    public IReadOnlyList<WebsiteCookie> Cookies { get; init; } = [];

    /// <summary>The user name, or <c>null</c> where there are cookies.</summary>
    public string? User { get; init; }

    /// <summary>The password, or <c>null</c> where there are cookies.</summary>
    public string? Password { get; init; }

    /// <summary>
    /// The site a host is of, as a sign-in names it: without <c>www.</c> or <c>m.</c>, and the site itself for the host of its
    /// short links, such as <c>youtube.com</c> for <c>youtu.be</c>.
    /// </summary>
    public static string SiteOf(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var domain = host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host.StartsWith("m.", StringComparison.OrdinalIgnoreCase) ? host[2..] : host;
        return ShortNames.GetValueOrDefault(domain, domain).ToLowerInvariant();
    }

    /// <summary>Whether <paramref name="link"/> leads to the site, one of its subdomains, or the domain it's a subdomain of.</summary>
    public bool IsFor(Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var site = SiteOf(link.IdnHost);
        return WebsiteCookie.IsWithin(site, Site) || WebsiteCookie.IsWithin(Site, site);
    }

    // Never what it signs in with, as in a log
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Site = ").Append(Site);
        return true;
    }
}

/// <summary>
/// A cookie of a website, as a browser has it.
/// </summary>
/// <param name="Domain">The host it's for, with a leading dot where it's for its subdomains too</param>
/// <param name="Name">Its name</param>
/// <param name="Value">Its value</param>
public sealed record WebsiteCookie(string Domain, string Name, string Value)
{
    /// <summary>The path it's for.</summary>
    public string Path { get; init; } = "/";

    /// <summary>Whether it's only for https.</summary>
    public bool Secure { get; init; }

    /// <summary>When it ends, or <c>null</c> for one that lasts as long as the browser runs.</summary>
    public DateTimeOffset? Expires { get; init; }

    /// <summary>
    /// Whether a browser at <paramref name="site"/>, or at one of its subdomains, sends it: one for the site itself, for its
    /// subdomains, or for a domain the site is in.
    /// </summary>
    public bool IsFor(string site)
    {
        ArgumentNullException.ThrowIfNull(site);
        var domain = Domain.TrimStart('.');
        return IsWithin(domain, site) || IsWithin(site, domain);
    }

    internal static bool IsWithin(string host, string site) =>
        host.Equals(site, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase);

    // Never its value, as in a log
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Domain = ").Append(Domain).Append(", Path = ").Append(Path).Append(", Name = ").Append(Name);
        return true;
    }
}
