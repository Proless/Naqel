using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// The websites the user signed in to, an account for each, by its domain: with cookies, Firefox's or some the user pasted, or
/// with a user name and a password. Naqel's own HTTP signs in with them (<see cref="WebsiteHandler"/>), and a plugin that says it
/// uses them gets them (<see cref="IWebsites"/>).
/// </summary>
/// <remarks>
/// They're kept encrypted, as every account's secrets, and in memory while they're used. The cookies a site renews are kept, as a
/// browser would; Firefox's are renewed there, and read again after a while.
/// </remarks>
[SuppressMessage("Design", "CA1001", Justification = "The lock never creates a wait handle, so it holds nothing to release")]
internal sealed class WebsiteAccounts(Firefox firefox, TimeProvider time) : IAccountProvider, IWebsites
{
    /// <summary>The service's name.</summary>
    public const string ServiceName = "websites";

    /// <summary>The key of the prompt that signs in, in the web UI's words for what's Naqel's own.</summary>
    public const string PromptKey = "prompts.signIn";

    /// <summary>The prompt's button to respond with.</summary>
    public const string SignInAction = "signIn";

    /// <summary>The prompt's field for the site.</summary>
    public const string SiteField = "site";

    /// <summary>The prompt's field for how to sign in: <see cref="FirefoxMethod"/>, <see cref="CookiesMethod"/> or <see cref="PasswordMethod"/>.</summary>
    public const string MethodField = "method";

    /// <summary>The prompt's field for cookies.</summary>
    public const string CookiesField = "cookies";

    /// <summary>The prompt's field for a user name.</summary>
    public const string UserField = "user";

    /// <summary>The prompt's field for a password.</summary>
    public const string PasswordField = "password";

    /// <summary>Signing in with the cookies Firefox has, as they are at each time.</summary>
    public const string FirefoxMethod = "firefox";

    /// <summary>Signing in with cookies the user copied or exported.</summary>
    public const string CookiesMethod = "cookies";

    /// <summary>Signing in with a user name and a password.</summary>
    public const string PasswordMethod = "password";

    /// <summary>How long Firefox's cookies are used before they're read again.</summary>
    public static readonly TimeSpan FirefoxInterval = TimeSpan.FromMinutes(10);

    // How a site is signed in to, and whether its password may go there unencrypted, as the user gave its address with http://
    private const string MethodSecret = "method";
    private const string UnencryptedSecret = "unencrypted";
    private const string Http = "http://";

    // A cookie that lasts from its last use on would be written with every answer
    private static readonly TimeSpan Slightly = TimeSpan.FromHours(1);

    private static readonly Uri Help = new("https://github.com/Proless/Naqel/blob/main/docs/using.md#sign-in-to-websites");

    private readonly SessionCookies _session = new();
    private readonly SemaphoreSlim _changing = new(1, 1);
    private readonly ConcurrentDictionary<string, SignedIn> _known = new(StringComparer.Ordinal);
    private volatile IAccounts? _accounts;

    /// <inheritdoc />
    public string Service => ServiceName;

    /// <inheritdoc />
    public string Title => "Websites";

    /// <summary>Gives it the accounts there are, once Naqel has them; until then it's signed in nowhere.</summary>
    public void Bind(IAccounts accounts)
    {
        firefox.CleanUp();
        _accounts = accounts;
    }

    /// <inheritdoc />
    /// <remarks>It asks again, saying why, until what's typed is a sign-in, or the user declines.</remarks>
    public async Task<AccountInfo> SignInAsync(Uri? reference, IUserPrompt prompt, Func<string, IAccountSecrets> secrets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(secrets);
        var typed = reference == null ? null : (reference.Scheme == Uri.UriSchemeHttp ? Http : "") + WebsiteSignIn.SiteOf(reference.IdnHost);
        string? method = null;
        Problem? problem = null;
        while (true)
        {
            var response = await prompt.PromptAsync(PromptOf(typed, method, problem), cancellationToken).ConfigureAwait(false);
            if (response.Action != SignInAction)
            {
                throw Errors.Invalid("accounts.signInCanceled");
            }
            (typed, method) = (response.Values.GetValueOrDefault(SiteField), response.Values.GetValueOrDefault(MethodField));
            (var signIn, problem) = await ReadAsync(typed ?? "", method, response.Values, cancellationToken).ConfigureAwait(false);
            if (signIn != null)
            {
                await KeepAsync(signIn, method, typed!.TrimStart().StartsWith(Http, StringComparison.OrdinalIgnoreCase), secrets(signIn.Site), cancellationToken).ConfigureAwait(false);
                return new AccountInfo(ServiceName, signIn.Site, signIn.User ?? signIn.Site);
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>There's no token: it has what signs in to the site read, for <see cref="GetSignInsAsync"/>, Firefox's again after a while.</remarks>
    public async Task<string> GetTokenAsync(AccountInfo account, IAccountSecrets secrets, bool refresh, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(secrets);
        await _changing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_known.TryGetValue(account.Id, out var known))
            {
                _known[account.Id] = known = await LoadAsync(account.Id, secrets, cancellationToken).ConfigureAwait(false);
            }
            if (known.FromFirefox && (refresh || time.GetUtcNow() - known.Read >= FirefoxInterval))
            {
                await ReadAgainAsync(known, cancellationToken).ConfigureAwait(false);
            }
            return account.Id;
        }
        finally
        {
            _changing.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>Only here: a browser the cookies are from stays signed in.</remarks>
    public async Task SignOutAsync(AccountInfo account, IAccountSecrets secrets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        // What's in use keeps no cookies any more once this is through
        await _changing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _known.TryRemove(account.Id, out _);
            _session.Forget(account.Id);
        }
        finally
        {
            _changing.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WebsiteSignIn>> GetSignInsAsync(CancellationToken cancellationToken) =>
        [.. (await AllAsync(cancellationToken).ConfigureAwait(false)).Select(known => known.SignIn)];

    /// <inheritdoc />
    public async Task RenewAsync(IReadOnlyList<WebsiteSignIn> given, IReadOnlyList<WebsiteCookie> cookies, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(given);
        ArgumentNullException.ThrowIfNull(cookies);
        List<WebsiteCookie> clean = [.. cookies.Select(cookie => WebsiteCookies.Of(cookie.Domain, cookie.Domain.StartsWith('.'), cookie.Path, cookie.Secure, cookie.Expires?.ToUnixTimeSeconds() ?? 0, cookie.Name, cookie.Value)).OfType<WebsiteCookie>()];
        var all = await AllAsync(cancellationToken).ConfigureAwait(false);
        foreach (var before in given.Where(signIn => signIn.Cookies.Count > 0))
        {
            if (all.FirstOrDefault(known => known.SignIn.Site == before.Site) is not { } known)
            {
                continue;
            }
            var after = clean.Where(cookie => IsOf(before, cookie)).ToList();
            await ChangeAsync(known, now =>
            {
                // Another sign-in, or a download that renewed them meanwhile, has the later ones: only what's as it was given changes
                var later = now.Where(cookie => !before.Cookies.Contains(cookie)).ToList();
                var untouched = before.Cookies.All(now.Contains);
                return [.. later, .. after.Where(cookie => !later.Exists(cookie.IsSameAs) && (untouched || before.Cookies.Any(each => each.IsSameAs(cookie) && now.Contains(each))))];
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// What a browser signed in everywhere the user is sends with a request to <paramref name="uri"/>: the value of its
    /// <c>Cookie</c> header, and a user name and a password for a server that asks for them; each <c>null</c> for none.
    /// </summary>
    public async Task<(string? Cookies, NetworkCredential? Password)> ForAsync(Uri uri, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        // The closest one first, such as a subdomain's own before its site's
        var signIns = (await AllAsync(cancellationToken).ConfigureAwait(false)).OrderByDescending(known => known.SignIn.Site.Length).ToList();
        List<WebsiteCookie> cookies = [];
        foreach (var cookie in signIns.SelectMany(known => known.SignIn.Cookies).Where(cookie => cookie.IsSentTo(uri) && !cookie.HasEnded(now)).Concat(_session.For(uri, now)))
        {
            if (!cookies.Exists(cookie.IsSameAs))
            {
                cookies.Add(cookie);
            }
        }
        var password = signIns.Find(known => known.SignIn is { User: not null, Password: not null } && WebsiteCookies.IsWithin(uri.IdnHost, known.SignIn.Site)
            && (uri.Scheme == Uri.UriSchemeHttps || known.Unencrypted || uri.IsLoopback))?.SignIn;
        return (cookies.Count == 0 ? null : string.Join("; ", cookies.OrderByDescending(cookie => cookie.Path.Length).Select(cookie => $"{cookie.Name}={cookie.Value}")),
            password == null ? null : new NetworkCredential(password.User, password.Password));
    }

    /// <summary>
    /// Keeps the cookies an answer from <paramref name="uri"/> set, by its <c>Set-Cookie</c> headers: with the account of the site
    /// where there's one with cookies, or else for as long as Naqel runs.
    /// </summary>
    public async Task TakeAsync(Uri uri, IEnumerable<string> headers, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var cookies = headers.Select(header => WebsiteCookies.FromSetCookie(uri, header, now)).OfType<WebsiteCookie>().ToList();
        var signIns = (await AllAsync(cancellationToken).ConfigureAwait(false)).Where(known => known.SignIn.Cookies.Count > 0).ToList();
        foreach (var known in signIns)
        {
            var own = cookies.Where(cookie => IsOf(known.SignIn, cookie)).ToList();
            if (own.Count > 0)
            {
                await ChangeAsync(known, before => [.. before.Where(cookie => !own.Exists(cookie.IsSameAs)), .. own], cancellationToken).ConfigureAwait(false);
            }
        }
        foreach (var cookie in cookies.Where(cookie => !signIns.Exists(known => IsOf(known.SignIn, cookie))))
        {
            _session.Set(cookie, now);
        }
    }

    // Whether a cookie belongs to a sign-in: one of its site, or of another domain it has cookies of, which the site signs in with
    private static bool IsOf(WebsiteSignIn signIn, WebsiteCookie cookie)
    {
        var domain = cookie.Domain.TrimStart('.');
        return WebsiteCookies.IsWithin(domain, signIn.Site) || signIn.Cookies.Any(known => known.Domain.TrimStart('.').Equals(domain, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<IReadOnlyList<SignedIn>> AllAsync(CancellationToken cancellationToken)
    {
        if (_accounts is not { } accounts || accounts.OfService(ServiceName) is not { Count: > 0 } sites)
        {
            return [];
        }
        var all = new List<SignedIn>(sites.Count);
        foreach (var site in sites)
        {
            try
            {
                await accounts.GetTokenAsync(ServiceName, site.Id, refresh: false, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is KeyNotFoundException or TransferException)
            {
                // Signed out meanwhile, or its secrets can't be read any more: the site says whether it needs one
                continue;
            }
            if (_known.TryGetValue(site.Id, out var known))
            {
                all.Add(known);
            }
        }
        return all;
    }

    // Changes a site's cookies, and keeps them where they're not Firefox's, which renews its own
    private async Task ChangeAsync(SignedIn known, Func<IReadOnlyList<WebsiteCookie>, IReadOnlyList<WebsiteCookie>> change, CancellationToken cancellationToken)
    {
        await _changing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var signIn = known.SignIn;
            var now = time.GetUtcNow();
            List<WebsiteCookie> after = [.. change(signIn.Cookies).Where(cookie => !cookie.HasEnded(now))];
            // One that has none left would be signed out for good; and the user may have signed out, or in again, meanwhile
            if (!after.Exists(cookie => cookie.IsFor(signIn.Site)) || !_known.TryGetValue(signIn.Site, out var current) || current != known)
            {
                return;
            }
            known.SignIn = signIn with { Cookies = after };
            if (!known.FromFirefox && !AreAlike(known.Kept, after))
            {
                await known.Secrets.SetAsync(CookiesField, CookiesFile.Write(after), cancellationToken).ConfigureAwait(false);
                known.Kept = after;
            }
        }
        finally
        {
            _changing.Release();
        }
    }

    private static bool AreAlike(IReadOnlyList<WebsiteCookie> before, List<WebsiteCookie> after) =>
        before.Count == after.Count && before.All(cookie => after.Exists(each => each with { Expires = null } == cookie with { Expires = null }
            && (each.Expires == cookie.Expires || each.Expires is { } ends && cookie.Expires is { } ended && (ends - ended).Duration() < Slightly)));

    private static async Task<SignedIn> LoadAsync(string site, IAccountSecrets secrets, CancellationToken cancellationToken)
    {
        var cookies = await secrets.GetAsync(CookiesField, cancellationToken).ConfigureAwait(false);
        var signIn = new WebsiteSignIn(site)
        {
            Cookies = cookies == null ? [] : CookiesFile.Read(cookies),
            User = await secrets.GetAsync(UserField, cancellationToken).ConfigureAwait(false),
            Password = await secrets.GetAsync(PasswordField, cancellationToken).ConfigureAwait(false)
        };
        return signIn.Cookies.Count == 0 && signIn.Password == null
            ? throw new TransferException($"The account {site} no longer exists", TransferErrorKind.Unauthorized, side: TransferSide.Engine)
            : new SignedIn(secrets, signIn, await secrets.GetAsync(MethodSecret, cancellationToken).ConfigureAwait(false) == FirefoxMethod,
                await secrets.GetAsync(UnencryptedSecret, cancellationToken).ConfigureAwait(false) != null);
    }

    private async Task KeepAsync(WebsiteSignIn signIn, string? method, bool unencrypted, IAccountSecrets secrets, CancellationToken cancellationToken)
    {
        await _changing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // What it was signed in with before goes, too
            await secrets.SetAsync(CookiesField, signIn.Cookies.Count > 0 ? CookiesFile.Write(signIn.Cookies) : null, cancellationToken).ConfigureAwait(false);
            await secrets.SetAsync(UserField, signIn.User, cancellationToken).ConfigureAwait(false);
            await secrets.SetAsync(PasswordField, signIn.Password, cancellationToken).ConfigureAwait(false);
            await secrets.SetAsync(MethodSecret, method, cancellationToken).ConfigureAwait(false);
            await secrets.SetAsync(UnencryptedSecret, unencrypted && signIn.Password != null ? "true" : null, cancellationToken).ConfigureAwait(false);
            _known[signIn.Site] = new SignedIn(secrets, signIn, method == FirefoxMethod, unencrypted) { Read = time.GetUtcNow() };
            _session.Forget(signIn.Site);
        }
        finally
        {
            _changing.Release();
        }
    }

    // It may have renewed them since, or the user signed in there again; one that can't be read leaves those there are
    private async Task ReadAgainAsync(SignedIn known, CancellationToken cancellationToken)
    {
        known.Read = time.GetUtcNow();
        try
        {
            if (await firefox.ReadAsync(known.SignIn.Site, time.GetUtcNow(), cancellationToken).ConfigureAwait(false) is { Count: > 0 } cookies)
            {
                known.SignIn = known.SignIn with { Cookies = cookies };
                if (!AreAlike(known.Kept, [.. cookies]))
                {
                    await known.Secrets.SetAsync(CookiesField, CookiesFile.Write(cookies), cancellationToken).ConfigureAwait(false);
                    known.Kept = cookies;
                }
            }
        }
        catch (IOException ex)
        {
            Trace.TraceWarning($"Firefox's cookies for {known.SignIn.Site} couldn't be read, so those read before are used: {ex.Message}");
        }
    }

    // What the user typed, as a sign-in, or why it isn't one
    private async Task<(WebsiteSignIn? SignIn, Problem? Problem)> ReadAsync(string typed, string? method, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken)
    {
        if (SiteOf(typed.Trim()) is not { } site)
        {
            return (null, new Problem("notASite", "Invalid domain: {site}", typed.Trim()));
        }
        switch (method)
        {
            case PasswordMethod:
                return values.GetValueOrDefault(UserField)?.Trim() is { Length: > 0 } user && values.GetValueOrDefault(PasswordField) is { Length: > 0 } password
                    ? (new WebsiteSignIn(site) { User = user, Password = password }, null)
                    : (null, new Problem("noPassword", "Enter the user name and the password", site));
            case FirefoxMethod:
                try
                {
                    var read = await firefox.ReadAsync(site, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
                    return read.Count > 0
                        ? (new WebsiteSignIn(site) { Cookies = read }, null)
                        : (null, new Problem("notInFirefox", "No cookies for {site} found in Firefox. Sign in to the site in Firefox first, with the option to stay signed in.", site));
                }
                catch (IOException ex)
                {
                    Trace.TraceWarning(ex.Message);
                    return (null, new Problem("firefoxFailed", "Couldn't read the cookies of Firefox. Use another method.", site));
                }
            default:
                var cookies = WebsiteCookies.Parse(values.GetValueOrDefault(CookiesField) ?? "", site);
                if (cookies.Count == 0)
                {
                    return (null, new Problem("noCookies", "Invalid cookies. Paste an export in cookies.txt or JSON format, or the Cookie header of a request.", site));
                }
                var own = cookies.Where(cookie => cookie.IsFor(site)).ToList();
                if (own.Count == 0)
                {
                    return (null, new Problem("otherCookies", "No cookies for {site} found", site));
                }
                var now = time.GetUtcNow();
                return own.Exists(cookie => !cookie.HasEnded(now))
                    ? (new WebsiteSignIn(site) { Cookies = [.. cookies.Where(cookie => !cookie.HasEnded(now))] }, null)
                    : (null, new Problem("oldCookies", "The cookies for {site} have expired. Sign in to the site again and export new cookies.", site));
        }
    }

    // The site by its domain, from that or an address of it. A name without a dot is a typing mistake, unless it's an address,
    // as of a server at home
    private static string? SiteOf(string typed)
    {
        var isAddress = typed.Contains("://", StringComparison.Ordinal);
        if (!Uri.TryCreate(isAddress ? typed : "https://" + typed, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0)
        {
            return null;
        }
        var site = WebsiteSignIn.SiteOf(uri.IdnHost);
        return Uri.CheckHostName(site) != UriHostNameType.Unknown && (isAddress || site.Trim('.').Contains('.')) ? site : null;
    }

    private PromptRequest PromptOf(string? site, string? method, Problem? problem)
    {
        var methods = new Dictionary<string, string> { [FirefoxMethod] = "Firefox on this computer", [CookiesMethod] = "Cookies", [PasswordMethod] = "User name and password" };
        if (!firefox.IsHere)
        {
            methods.Remove(FirefoxMethod);
        }
        List<ViewBlock> blocks =
        [
            new FieldsBlock(
            [
                new SettingDefinition(SiteField, "Site", SettingKind.Text)
                {
                    Description = "The site's domain, such as example.com. For a site without encryption, the address with http://.",
                    Default = site,
                    Required = true
                },
                new SettingDefinition(MethodField, "Sign in with", SettingKind.Choice)
                {
                    Description = "A user name and password only work for sites that ask for them in a browser dialog, and in some plugins.",
                    Choices = [.. methods.Keys],
                    ChoiceTitles = methods,
                    Default = method ?? methods.Keys.First(),
                    Required = true
                },
                new SettingDefinition(CookiesField, "Cookies", SettingKind.Secret)
                {
                    Description = "In cookies.txt or JSON format, or the Cookie header of a request.",
                    Multiline = true,
                    Required = true,
                    VisibleWhen = new SettingCondition(MethodField, [CookiesMethod])
                },
                new SettingDefinition(UserField, "User name", SettingKind.Text) { Required = true, VisibleWhen = new SettingCondition(MethodField, [PasswordMethod]) },
                new SettingDefinition(PasswordField, "Password", SettingKind.Secret) { Required = true, VisibleWhen = new SettingCondition(MethodField, [PasswordMethod]) }
            ]),
            new TextBlock("Sites may block accounts with heavy download activity. Using a secondary account is recommended.") { Key = PromptKey + ".text" },
            new ActionsBlock([new ViewAction("help", "How to get cookies") { Url = Help }, new ViewAction(SignInAction, "Sign in") { Kind = ActionKind.Primary }])
        ];
        if (problem != null)
        {
            blocks.Insert(0, new NoticeBlock(NoticeTone.Warning, problem.English.Replace("{site}", problem.Site, StringComparison.Ordinal))
            {
                Key = $"{PromptKey}.{problem.Key}",
                Arguments = new Dictionary<string, string> { ["site"] = problem.Site }
            });
        }
        return new PromptRequest(PromptKey, "Sign in to a website", new PluginView { Blocks = blocks });
    }

    // Why what was typed isn't a sign-in: the key of its words, in the prompt's, and its English
    private sealed record Problem(string Key, string English, string Site);

    // A site signed in to, as it is now
    private sealed class SignedIn(IAccountSecrets secrets, WebsiteSignIn signIn, bool fromFirefox, bool unencrypted)
    {
        private volatile WebsiteSignIn _signIn = signIn;

        public IAccountSecrets Secrets { get; } = secrets;

        public WebsiteSignIn SignIn
        {
            get => _signIn;
            set => _signIn = value;
        }

        public bool FromFirefox { get; } = fromFirefox;

        public bool Unencrypted { get; } = unencrypted;

        // When Firefox's were read
        public DateTimeOffset Read { get; set; }

        // The cookies as they're in the secrets
        public IReadOnlyList<WebsiteCookie> Kept { get; set; } = signIn.Cookies;
    }
}
