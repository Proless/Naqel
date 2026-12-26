using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// The sites the user signed in to, an account for each, with its cookies from a browser, or a user name and a password
/// where yt-dlp can sign in with them. Every yt-dlp that asks a site something gets them all (<see cref="ForRunAsync"/>),
/// and sends each only to its own site, so a short link, or a page with another site's video in it, works too.
/// </summary>
/// <remarks>
/// Naqel keeps them encrypted; yt-dlp takes them only from files, which are there for as long as it runs, for Naqel's
/// user alone. The cookies a site renews are kept, as a browser would.
/// </remarks>
[SuppressMessage("Design", "CA1001", Justification = "The lock never creates a wait handle, so it holds nothing to release")]
public sealed class SiteSignIns : IAccountProvider
{
    /// <summary>The service's name.</summary>
    public const string ServiceName = "ytdlp";

    /// <summary>The key of the prompt that signs in, in the plugin's catalogs.</summary>
    public const string PromptKey = "prompts.signIn";

    /// <summary>The prompt's button to respond with.</summary>
    public const string SignInAction = "signIn";

    /// <summary>The prompt's field for the site.</summary>
    public const string SiteField = "site";

    /// <summary>The prompt's field for how to sign in: <see cref="CookiesMethod"/>, <see cref="PasswordMethod"/> or <see cref="BrowserMethod"/>.</summary>
    public const string MethodField = "method";

    /// <summary>The prompt's field for the browser whose cookies to read.</summary>
    public const string BrowserField = "browser";

    /// <summary>The prompt's field for cookies.</summary>
    public const string CookiesField = "cookies";

    /// <summary>The prompt's field for a user name.</summary>
    public const string UserField = "user";

    /// <summary>The prompt's field for a password.</summary>
    public const string PasswordField = "password";

    /// <summary>Signing in with cookies the user copied or exported.</summary>
    public const string CookiesMethod = "cookies";

    /// <summary>Signing in with a user name and a password.</summary>
    public const string PasswordMethod = "password";

    /// <summary>Signing in with the cookies of a browser on this computer, as they are at each time.</summary>
    public const string BrowserMethod = "browser";

    /// <summary>How long a browser's cookies are used before they're read again.</summary>
    public static readonly TimeSpan BrowserInterval = TimeSpan.FromMinutes(10);

    // yt-dlp's own words on it, and on YouTube's, which a browser that's open there changes all the time
    private static readonly Uri Help = new("https://github.com/yt-dlp/yt-dlp/wiki/FAQ#how-do-i-pass-cookies-to-yt-dlp");
    private static readonly Uri YouTubeHelp = new("https://github.com/yt-dlp/yt-dlp/wiki/Extractors#exporting-youtube-cookies");

    // What links of these stand for, which the cookies are for
    private static readonly Dictionary<string, string> OtherNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtu.be"] = "youtube.com",
        ["youtube-nocookie.com"] = "youtube.com",
        ["dai.ly"] = "dailymotion.com",
        ["fb.watch"] = "facebook.com",
        ["b23.tv"] = "bilibili.com"
    };

    private readonly YtDlpEngine _engine;
    private readonly IAccounts _accounts;
    private readonly Browsers _browsers;
    private readonly IPluginLocalizer _localizer;
    private readonly string _directory;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _keeping = new(1, 1);
    private readonly ConcurrentDictionary<string, IAccountSecrets> _secrets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _read = new(StringComparer.Ordinal);

    internal SiteSignIns(YtDlpEngine engine, IAccounts accounts, Browsers browsers, IPluginLocalizer localizer, string directory, TimeProvider time)
    {
        _engine = engine;
        _accounts = accounts;
        _browsers = browsers;
        _localizer = localizer;
        _directory = directory;
        _time = time;
    }

    /// <inheritdoc />
    public string Service => ServiceName;

    /// <inheritdoc />
    public string Title => "Video sites (yt-dlp)";

    /// <inheritdoc />
    /// <remarks>It asks again, saying why, until what's typed is a sign-in, or the user declines.</remarks>
    public async Task<AccountInfo> SignInAsync(Uri? reference, IUserPrompt prompt, Func<string, IAccountSecrets> secrets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(secrets);
        var site = reference == null ? null : SiteOf(reference.IdnHost);
        string? method = null;
        string? problem = null;
        while (true)
        {
            var response = await prompt.PromptAsync(PromptOf(site, method, problem), cancellationToken).ConfigureAwait(false);
            if (response.Action != SignInAction)
            {
                throw new TransferException(_localizer.Format("signInCanceled", "Sign-in was canceled"), TransferErrorKind.Unauthorized);
            }
            (site, method) = (response.Values.GetValueOrDefault(SiteField), response.Values.GetValueOrDefault(MethodField));
            try
            {
                var signIn = await ReadAsync(site, method, response.Values, cancellationToken).ConfigureAwait(false);
                await KeepAsync(signIn, secrets(signIn.Site), cancellationToken).ConfigureAwait(false);
                return new AccountInfo(ServiceName, signIn.Site, signIn.User ?? signIn.Site);
            }
            catch (Exception ex) when (ex is ArgumentException or TransferException)
            {
                problem = ex.Message;
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>What yt-dlp signs in with, as JSON (<see cref="SiteSignIn"/>), a browser's cookies read again after a while.</remarks>
    public async Task<string> GetTokenAsync(AccountInfo account, IAccountSecrets secrets, bool refresh, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(secrets);
        await _keeping.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _secrets[account.Id] = secrets;
            if (await secrets.GetAsync(BrowserField, cancellationToken).ConfigureAwait(false) is { } browser
                && (refresh || !_read.TryGetValue(account.Id, out var read) || _time.GetUtcNow() - read >= BrowserInterval))
            {
                await ReadAgainAsync(account.Id, browser, secrets, cancellationToken).ConfigureAwait(false);
            }
            var signIn = new SiteSignIn(account.Id)
            {
                Cookies = await secrets.GetAsync(CookiesField, cancellationToken).ConfigureAwait(false),
                User = await secrets.GetAsync(UserField, cancellationToken).ConfigureAwait(false),
                Password = await secrets.GetAsync(PasswordField, cancellationToken).ConfigureAwait(false),
                Browser = await secrets.GetAsync(BrowserField, cancellationToken).ConfigureAwait(false)
            };
            return signIn.Cookies != null || signIn.Password != null
                ? JsonSerializer.Serialize(signIn)
                : throw new TransferException($"The account {account.Id} no longer exists", TransferErrorKind.Unauthorized, side: TransferSide.Engine);
        }
        finally
        {
            _keeping.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>Only here: the browser the cookies are from stays signed in.</remarks>
    public async Task SignOutAsync(AccountInfo account, IAccountSecrets secrets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        // A run that's going on keeps no cookies any more once this is through
        await _keeping.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _secrets.TryRemove(account.Id, out _);
            _read.TryRemove(account.Id, out _);
        }
        finally
        {
            _keeping.Release();
        }
    }

    /// <summary>Whether the user signed in to the site of <paramref name="reference"/>.</summary>
    internal bool IsSignedInTo(Uri reference) => SiteOf(reference.IdnHost) is var site
        && _accounts.OfService(ServiceName).Any(account => YtDlpSites.IsWithin(site, account.Id) || YtDlpSites.IsWithin(account.Id, site));

    /// <summary>
    /// What a run of yt-dlp signs in with, everywhere the user signed in: files it reads, there until it's disposed of.
    /// </summary>
    internal async Task<SignedInRun> ForRunAsync(CancellationToken cancellationToken)
    {
        var signIns = new List<SiteSignIn>();
        foreach (var account in _accounts.OfService(ServiceName))
        {
            try
            {
                var token = await _accounts.GetTokenAsync(ServiceName, account.Id, refresh: false, cancellationToken).ConfigureAwait(false);
                signIns.Add(JsonSerializer.Deserialize<SiteSignIn>(token)!);
            }
            catch (Exception ex) when (ex is KeyNotFoundException or TransferException)
            {
                // Signed out meanwhile, or its secrets can't be read any more: the site says whether it needs one
            }
        }
        return signIns.Count == 0 ? SignedInRun.SignedOut : await SignedInRun.StartAsync(this, signIns, _engine.Sites, _directory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Keeps the cookies a site renewed, unless the user signed out of it, or in again, since it was given
    /// <paramref name="before"/>.
    /// </summary>
    internal async Task RenewAsync(string site, string before, string after, CancellationToken cancellationToken)
    {
        await _keeping.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_secrets.TryGetValue(site, out var secrets) && await secrets.GetAsync(CookiesField, cancellationToken).ConfigureAwait(false) == before)
            {
                await secrets.SetAsync(CookiesField, after, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _keeping.Release();
        }
    }

    /// <summary>Deletes what runs that were killed with Naqel left behind.</summary>
    internal void CleanUp()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"What yt-dlp signed in with couldn't be deleted from {_directory}: {ex.Message}");
        }
    }

    // The site by its domain, as its cookies are for it: without what stands for its pages alone, and by its own name
    private static string SiteOf(string host)
    {
        var domain = host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host.StartsWith("m.", StringComparison.OrdinalIgnoreCase) ? host[2..] : host;
        return OtherNames.GetValueOrDefault(domain, domain).ToLowerInvariant();
    }

    // What the user typed, as a sign-in, or why it isn't one
    private async Task<SiteSignIn> ReadAsync(string? typed, string? method, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken)
    {
        var domain = YtDlpPlugin.SitesOf(typed) is [var first, ..] ? first : typed ?? "";
        var site = SiteOf(domain);
        if (!site.Contains('.') || Uri.CheckHostName(site) != UriHostNameType.Dns)
        {
            throw new ArgumentException(YtDlpPlugin.NotADomain(_localizer, domain));
        }
        switch (method)
        {
            case PasswordMethod:
                if (_engine.Sites.LoginsFor(site).Count == 0)
                {
                    throw Refused("noPasswordSignIn", "yt-dlp doesn't support signing in to {site} with a password. Use cookies instead.", (SiteField, site));
                }
                return values.GetValueOrDefault(UserField)?.Trim() is { Length: > 0 } user && values.GetValueOrDefault(PasswordField) is { Length: > 0 } password
                    ? new SiteSignIn(site) { User = user, Password = password }
                    : throw Refused("noPassword", "Enter the user name and the password");
            case BrowserMethod:
                var browser = values.GetValueOrDefault(BrowserField) ?? "";
                if (!_browsers.Here.Contains(browser))
                {
                    throw Refused("noBrowser", "Choose a browser");
                }
                await _engine.ReadyAsync(cancellationToken).ConfigureAwait(false);
                var read = await CookiesOfAsync(browser, site, cancellationToken).ConfigureAwait(false);
                return read.Count > 0
                    ? new SiteSignIn(site) { Browser = browser, Cookies = SiteCookie.ToText(read) }
                    : throw Refused("notInBrowser", "No cookies for {site} found in {browser}. Sign in to the site in that browser first.", (BrowserField, Browsers.Titles[browser]), (SiteField, site));
            default:
                var cookies = SiteCookie.Parse(values.GetValueOrDefault(CookiesField) ?? "", site);
                if (cookies.Count == 0)
                {
                    throw Refused("noCookies", "Invalid cookies. Paste an export in cookies.txt or JSON format, or the Cookie header of a request.");
                }
                var own = cookies.Where(cookie => cookie.IsFor(site)).ToList();
                if (own.Count == 0)
                {
                    throw Refused("otherCookies", "No cookies for {site} found", (SiteField, site));
                }
                return own.Any(cookie => !cookie.HasEnded(_time.GetUtcNow()))
                    ? new SiteSignIn(site) { Cookies = SiteCookie.ToText(cookies) }
                    : throw Refused("oldCookies", "The cookies for {site} have expired. Sign in to the site again and export new cookies.", (SiteField, site));
        }
    }

    private async Task KeepAsync(SiteSignIn signIn, IAccountSecrets secrets, CancellationToken cancellationToken)
    {
        await _keeping.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // What it was signed in with before goes, too
            await secrets.SetAsync(CookiesField, signIn.Cookies, cancellationToken).ConfigureAwait(false);
            await secrets.SetAsync(UserField, signIn.User, cancellationToken).ConfigureAwait(false);
            await secrets.SetAsync(PasswordField, signIn.Password, cancellationToken).ConfigureAwait(false);
            await secrets.SetAsync(BrowserField, signIn.Browser, cancellationToken).ConfigureAwait(false);
            _read[signIn.Site] = _time.GetUtcNow();
        }
        finally
        {
            _keeping.Release();
        }
    }

    // The browser may have renewed them since, or the user signed in there again; one that can't be read leaves those kept
    private async Task ReadAgainAsync(string site, string browser, IAccountSecrets secrets, CancellationToken cancellationToken)
    {
        _read[site] = _time.GetUtcNow();
        try
        {
            if (await CookiesOfAsync(browser, site, cancellationToken).ConfigureAwait(false) is { Count: > 0 } cookies)
            {
                await secrets.SetAsync(CookiesField, SiteCookie.ToText(cookies), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (TransferException ex)
        {
            Trace.TraceWarning($"The cookies of {browser} for {site} couldn't be read, so those read before are used: {ex.Message}");
        }
    }

    // The site's alone: yt-dlp reads every one of the browser's, into a file that goes at once
    private async Task<IReadOnlyList<SiteCookie>> CookiesOfAsync(string browser, string site, CancellationToken cancellationToken)
    {
        var plugins = await _engine.Sites.PluginsAsync(cancellationToken).ConfigureAwait(false);
        using var folder = PrivateFolder.In(_directory);
        var file = folder.PathOf("cookies.txt");
        var output = new YtDlpOutput();
        var exit = await _engine.Runner.RunAsync(_engine.Tools.YtDlp,
            ["--ignore-config", "--plugin-dirs", plugins, "--cookies-from-browser", browser, "--cookies", file, "--dump-single-json", "--", YtDlpSites.NothingLink],
            _ => { }, output.TakeError, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
        {
            throw output.Failure(exit);
        }
        return File.Exists(file)
            ? [.. SiteCookie.Parse(await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false), site).Where(cookie => cookie.IsFor(site) && !cookie.HasEnded(_time.GetUtcNow()))]
            : [];
    }

    private ArgumentException Refused(string key, string english, params (string Name, string Value)[] arguments) =>
        new(_localizer.Format(key, english, arguments.ToDictionary(argument => argument.Name, argument => (object?)argument.Value)));

    private PromptRequest PromptOf(string? site, string? method, string? problem)
    {
        var browsers = _browsers.Here;
        var methods = new Dictionary<string, string> { [BrowserMethod] = "Browser on this computer", [CookiesMethod] = "Cookies", [PasswordMethod] = "User name and password" };
        List<ViewBlock> blocks =
        [
            new TextBlock("Sites may block accounts with heavy download activity. Using a secondary account is recommended. To get cookies, sign in to the site in a private window, export them with a browser extension, then close the window without signing out.") { Key = PromptKey + ".text" },
            new FieldsBlock(
            [
                new SettingDefinition(SiteField, "Site", SettingKind.Text) { Description = "The site's domain, such as youtube.com.", Default = site, Required = true },
                new SettingDefinition(MethodField, "Sign in with", SettingKind.Choice)
                {
                    // Nothing to export where the browser is here
                    Choices = [.. methods.Keys.Where(each => each != BrowserMethod || browsers.Count > 0)],
                    ChoiceTitles = methods,
                    Default = method ?? (browsers.Count > 0 ? BrowserMethod : CookiesMethod),
                    Required = true
                },
                new SettingDefinition(BrowserField, "Browser", SettingKind.Choice)
                {
                    Description = "The browser that is signed in to the site.",
                    Choices = browsers,
                    ChoiceTitles = Browsers.Titles.Where(title => browsers.Contains(title.Key)).ToDictionary(),
                    Default = browsers is [var first, ..] ? first : null,
                    Required = true,
                    VisibleWhen = new SettingCondition(MethodField, [BrowserMethod])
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
            new ActionsBlock([new ViewAction("help", "How to get cookies") { Url = site == "youtube.com" ? YouTubeHelp : Help }, new ViewAction(SignInAction, "Sign in") { Kind = ActionKind.Primary }])
        ];
        if (problem != null)
        {
            blocks.Insert(0, new NoticeBlock(NoticeTone.Warning, "Sign-in failed")
            {
                Text = problem,
                Key = PromptKey + ".problem",
                Arguments = new Dictionary<string, string> { ["problem"] = problem }
            });
        }
        return new PromptRequest(PromptKey, "Sign in to a video site", new PluginView { Blocks = blocks });
    }
}

/// <summary>
/// What yt-dlp signs in to a site with.
/// </summary>
/// <param name="Site">The site's domain</param>
internal sealed record SiteSignIn(string Site)
{
    /// <summary>Its cookies, as a <c>cookies.txt</c>.</summary>
    public string? Cookies { get; init; }

    /// <summary>The user name.</summary>
    public string? User { get; init; }

    /// <summary>The password.</summary>
    public string? Password { get; init; }

    /// <summary>The browser the cookies are read from, or <c>null</c> for those the user gave, which are renewed as the site renews them.</summary>
    public string? Browser { get; init; }
}
