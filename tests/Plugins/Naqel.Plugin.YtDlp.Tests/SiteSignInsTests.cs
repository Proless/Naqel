using System.Text.Json;
using Naqel.Files;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Plugins.Testing;
using Naqel.Storage;

namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// Signing in to the sites yt-dlp knows, under a real manager with a fake yt-dlp: what's asked, what's refused, what each
/// run is given and for how long, the cookies sites renew, and what's said where a sign-in is missing.
/// </summary>
public sealed class SiteSignInsTests : IAsyncLifetime
{
    private static readonly Uri Clip = new("https://www.youtube.com/watch?v=abc123");
    private static readonly Uri Downloads = new("location://downloads/");
    private const string YouTubeCookies = "# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t1900000000\tSID\tyoutube-1\n.google.com\tTRUE\t/\tTRUE\t0\tNID\tgoogle-1\n";
    private const string VimeoCookies = "# Netscape HTTP Cookie File\n.vimeo.com\tTRUE\t/\tTRUE\t1900000000\tvimeo\tvimeo-1\n";

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelSiteSignInsTests", Guid.NewGuid().ToString("N"));
    private readonly FakeYtDlp _ytDlp = new();
    private readonly ManualTime _time = new(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
    private readonly FakeNaqel _naqel = new();
    private readonly MemorySecretStore _secrets = new();
    private YtDlpEngine _engine = null!;
    private JobManager _manager = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string SignInFolder => Path.Combine(_temp, "plugin", "sign-ins");

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(_temp, "downloads"));
        Directory.CreateDirectory(Path.Combine(_temp, "firefox"));
        // Left by a Naqel that was killed
        Directory.CreateDirectory(Path.Combine(SignInFolder, "old"));
        await File.WriteAllTextAsync(Path.Combine(SignInFolder, "old", "cookies.txt"), "old", Token);
        var tools = new YtDlpTools(Path.Combine(_temp, "plugin", "tools"), new HttpClient(new FakeReleases(ToolPlatform.Current)), _ytDlp, sources: FakeReleases.Sources);
        var accounts = new LateAccounts();
        _engine = new YtDlpEngine(key => key == YtDlpPlugin.AutoUpdateSetting ? "false" : null, tools, _ytDlp, Path.Combine(_temp, "plugin"), new HttpClient(new FakePictures()), accounts, new FakeEntries(), _naqel.Localizer,
            new Browsers(new Dictionary<string, IReadOnlyList<string>> { ["chrome"] = [Path.Combine(_temp, "chrome")], ["firefox"] = [Path.Combine(_temp, "none"), Path.Combine(_temp, "firefox")] }), _time);
        var locations = new StorageLocations();
        locations.Add("downloads", new FileStorage(Path.Combine(_temp, "downloads")));
        _manager = new JobManager(new JobManagerOptions { Locations = locations, Engines = { _engine }, AccountProviders = { _engine.SignIns }, Secrets = _secrets });
        accounts.Accounts = _manager.Accounts;
        await _manager.StartAsync(Token);
    }

    public async ValueTask DisposeAsync()
    {
        await _manager.DisposeAsync();
        Directory.Delete(_temp, recursive: true);
    }

    [Fact]
    public async Task Every_run_gets_the_cookies_of_every_site_in_a_file_thats_gone_after_it()
    {
        Assert.False(Directory.Exists(SignInFolder));
        var youTube = await SignInAsync(Cookies("youtube.com", YouTubeCookies));
        var vimeo = await SignInAsync(Cookies("https://www.vimeo.com/log_in", VimeoCookies));

        Assert.Equal([new AccountInfo("ytdlp", "youtube.com", "youtube.com"), new AccountInfo("ytdlp", "vimeo.com", "vimeo.com")], [youTube, vimeo]);
        await _engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);
        await DownloadAsync();

        // A look and a download, each with both sites', and nothing of them on the command line
        var all = YouTubeCookies + VimeoCookies["# Netscape HTTP Cookie File\n".Length..];
        Assert.Equal([(all, null), (all, null)], _ytDlp.SignedIn);
        Assert.DoesNotContain(_ytDlp.Calls.SelectMany(call => call), argument => argument.Contains("youtube-1", StringComparison.Ordinal));
        Assert.Equal(2, _ytDlp.SecretFiles.Distinct().Count());
        Assert.DoesNotContain(_ytDlp.SecretFiles, file => File.Exists(file));
        Assert.Empty(Directory.GetFileSystemEntries(SignInFolder));
    }

    [Fact]
    public async Task Nothing_is_given_where_nobody_is_signed_in_and_after_signing_out()
    {
        await _engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);
        await SignInAsync(Cookies("youtube.com", YouTubeCookies));
        await _manager.Accounts.SignOutAsync("ytdlp", "youtube.com", Token);
        await _engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);

        Assert.Equal([(null, null), (null, null)], _ytDlp.SignedIn);
        Assert.Null(await _secrets.GetAsync("naqel.account:ytdlp:youtube.com", SiteSignIns.CookiesField, Token));
    }

    [Fact]
    public async Task A_stopped_downloads_file_goes_too()
    {
        await SignInAsync(Cookies("youtube.com", YouTubeCookies));
        _ytDlp.Hold = new TaskCompletionSource();
        var job = await _manager.AddAsync(Clip, Downloads, cancellationToken: Token);
        await _ytDlp.Halfway.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        Assert.True(File.Exists(_ytDlp.SecretFiles[^1]));

        await _manager.PauseAsync(job.Id, Token);

        await Wait.UntilAsync(() => !File.Exists(_ytDlp.SecretFiles[^1]), () => "the file is gone");
    }

    [Fact]
    public async Task A_file_something_else_reads_as_its_run_ends_goes_once_thats_done()
    {
        await SignInAsync(Cookies("youtube.com", YouTubeCookies));
        _ytDlp.Hold = new TaskCompletionSource();
        var job = await _manager.AddAsync(Clip, Downloads, cancellationToken: Token);
        await _ytDlp.Halfway.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        // As a virus scanner does; only on Windows does it keep the file from being deleted
        using (File.Open(_ytDlp.SecretFiles[^1], FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            await _manager.PauseAsync(job.Id, Token);
            await Wait.UntilAsync(() => _manager.Find(job.Id)!.State == JobState.Paused, () => "the job paused");
            await _engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);
        }

        await Wait.UntilAsync(() => Directory.GetFileSystemEntries(SignInFolder).Length == 0, () => "the files are gone");
    }

    [Fact]
    public async Task A_user_name_and_a_password_go_to_the_site_alone_as_yt_dlp_reads_them()
    {
        var account = await SignInAsync(Password("vimeo.com", " jane@example.test ", """p\a"ss #1"""));

        Assert.Equal(new AccountInfo("ytdlp", "vimeo.com", "jane@example.test"), account);
        await _engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);
        Assert.Equal([(null, "machine vimeo login \"jane@example.test\" password \"p\\\\a\\\"ss #1\"\n")], _ytDlp.SignedIn);
        Assert.DoesNotContain(_ytDlp.SecretFiles, file => File.Exists(file));
    }

    [Fact]
    public async Task Signing_in_again_another_way_forgets_the_first()
    {
        await SignInAsync(Cookies("vimeo.com", VimeoCookies));
        await SignInAsync(Password("vimeo.com", "jane", "secret"));

        await _engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);

        Assert.Equal([(null, "machine vimeo login \"jane\" password \"secret\"\n")], _ytDlp.SignedIn);
        Assert.Equal(new AccountInfo("ytdlp", "vimeo.com", "jane"), Assert.Single(_manager.Accounts.All));
    }

    [Theory]
    [InlineData("nowhere", "cookies", "a=b", "“nowhere” isn't a valid domain. Example: youtube.com")]
    [InlineData("not*a*domain.com", "cookies", "a=b", "“not*a*domain.com” isn't a valid domain. Example: youtube.com")]
    [InlineData("vimeo.com", "cookies", "my password", "Invalid cookies. Paste an export in cookies.txt or JSON format, or the Cookie header of a request.")]
    [InlineData("vimeo.com", "cookies", YouTubeCookies, "No cookies for vimeo.com found")]
    [InlineData("vimeo.com", "cookies", ".vimeo.com\tTRUE\t/\tTRUE\t1700000000\tvimeo\told", "The cookies for vimeo.com have expired. Sign in to the site again and export new cookies.")]
    [InlineData("youtube.com", "password", "secret", "yt-dlp doesn't support signing in to youtube.com with a password. Use cookies instead.")]
    [InlineData("vimeo.com", "password", "", "Enter the user name and the password")]
    [InlineData("vimeo.com", "browser", "chrome", "Choose a browser")]
    [InlineData("vimeo.com", "browser", "firefox", "No cookies for vimeo.com found in Firefox. Sign in to the site in that browser first.")]
    public async Task What_isnt_a_sign_in_is_asked_again_saying_why_without_repeating_a_secret(string site, string method, string typed, string why)
    {
        _ytDlp.Browsers["firefox"] = YouTubeCookies;
        var signingIn = _manager.Accounts.SignInAsync("ytdlp", cancellationToken: Token);
        var first = await AskedAsync();
        Assert.IsType<TextBlock>(first.Request.View.Blocks[0]);

        _manager.Prompts.Respond(first.Id, new PromptResponse("signIn")
        {
            Values = new Dictionary<string, string> { ["site"] = site, ["method"] = method, ["cookies"] = typed, ["user"] = "jane", ["password"] = typed, ["browser"] = typed }
        });

        var second = await AskedAsync(first.Id);
        var notice = Assert.IsType<NoticeBlock>(second.Request.View.Blocks[0]);
        Assert.Equal((why, "prompts.signIn.problem", why), (notice.Text, notice.Key, notice.Arguments["problem"]));
        Assert.Equal((site, method), (Field(second, "site").Default, Field(second, "method").Default));
        Assert.All(["cookies", "password", "user"], key => Assert.Null(Field(second, key).Default));

        // Declined, there's no account
        _manager.Prompts.Respond(second.Id, PromptResponse.Declined);
        var canceled = await Assert.ThrowsAsync<TransferException>(() => signingIn);
        Assert.Equal((TransferErrorKind.Unauthorized, "Sign-in was canceled"), (canceled.Kind, canceled.Message));
        Assert.Empty(_manager.Accounts.All);
    }

    [Theory]
    [InlineData("https://youtu.be/abc123", "youtube.com")]
    [InlineData("https://m.youtube.com/watch?v=abc123", "youtube.com")]
    [InlineData("https://www.arte.tv/en/videos/088501-000-A/", "arte.tv")]
    [InlineData(null, null)]
    public async Task It_asks_about_the_site_of_the_link_its_for(string? link, string? site)
    {
        var signingIn = _manager.Accounts.SignInAsync("ytdlp", link == null ? null : new Uri(link), Token);

        var asked = await AskedAsync();

        Assert.Equal(site, Field(asked, "site").Default);
        Assert.Equal(site == "youtube.com" ? "#exporting-youtube-cookies" : "#how-do-i-pass-cookies-to-yt-dlp",
            asked.Request.View.Blocks.OfType<ActionsBlock>().Single().Actions.Single(action => action.Key == "help").Url!.Fragment);
        _manager.Prompts.Respond(asked.Id, PromptResponse.Declined);
        await Assert.ThrowsAsync<TransferException>(() => signingIn);
    }

    [Fact]
    public async Task Only_a_browser_that_is_here_is_offered_and_none_where_there_is_none()
    {
        var signingIn = _manager.Accounts.SignInAsync("ytdlp", cancellationToken: Token);
        var asked = await AskedAsync();
        Assert.Equal(["browser", "cookies", "password"], Field(asked, "method").Choices);
        Assert.Equal(["firefox"], Field(asked, "browser").Choices);
        Assert.Equal(("browser", "firefox"), (Field(asked, "method").Default, Field(asked, "browser").Default));
        // Each field only for its way of signing in
        Assert.Equal(["browser:browser", "cookies:cookies", "user:password", "password:password"],
            asked.Request.View.Blocks.OfType<FieldsBlock>().Single().Fields.Where(field => field.VisibleWhen != null).Select(field => $"{field.Key}:{Assert.Single(field.VisibleWhen!.Values)}"));
        Directory.Delete(Path.Combine(_temp, "firefox"));

        _manager.Prompts.Respond(asked.Id, new PromptResponse("signIn") { Values = new Dictionary<string, string> { ["site"] = "", ["method"] = "cookies" } });

        var again = await AskedAsync(asked.Id);
        Assert.Equal(["cookies", "password"], Field(again, "method").Choices);
        _manager.Prompts.Respond(again.Id, PromptResponse.Declined);
        await Assert.ThrowsAsync<TransferException>(() => signingIn);
    }

    [Fact]
    public async Task A_browsers_cookies_of_the_site_alone_are_used_and_read_again_after_a_while()
    {
        _ytDlp.Browsers["firefox"] = YouTubeCookies + VimeoCookies;
        await SignInAsync(new() { ["site"] = "youtube.com", ["method"] = "browser", ["browser"] = "firefox" });
        await InspectedWithAsync("youtube-1");
        Assert.DoesNotContain("google-1", _ytDlp.SignedIn[^1].Cookies, StringComparison.Ordinal);
        Assert.DoesNotContain("vimeo-1", _ytDlp.SignedIn[^1].Cookies, StringComparison.Ordinal);

        _ytDlp.Browsers["firefox"] = YouTubeCookies.Replace("youtube-1", "youtube-2", StringComparison.Ordinal);
        // What yt-dlp ends with isn't kept, as the browser has its own
        _ytDlp.Renew = cookies => cookies.Replace("youtube-", "renewed-", StringComparison.Ordinal);
        await InspectedWithAsync("youtube-1");
        Assert.Equal(1, _ytDlp.BrowsersRead);

        _time.Now += SiteSignIns.BrowserInterval;
        await InspectedWithAsync("youtube-2");
        await InspectedWithAsync("youtube-2");
        Assert.Equal(2, _ytDlp.BrowsersRead);

        // One that can't be read, such as while it's updated, leaves those read before
        _ytDlp.Browsers.Clear();
        _time.Now += SiteSignIns.BrowserInterval;
        await InspectedWithAsync("youtube-2");
        Assert.Equal(3, _ytDlp.BrowsersRead);
        Assert.DoesNotContain(_ytDlp.SecretFiles, file => File.Exists(file));
    }

    [Fact]
    public async Task A_browser_that_cant_be_read_says_why()
    {
        var signingIn = _manager.Accounts.SignInAsync("ytdlp", cancellationToken: Token);
        var asked = await AskedAsync();

        _manager.Prompts.Respond(asked.Id, new PromptResponse("signIn") { Values = new Dictionary<string, string> { ["site"] = "youtube.com", ["method"] = "browser", ["browser"] = "firefox" } });

        var again = await AskedAsync(asked.Id);
        Assert.Equal("could not find firefox cookies database", Assert.IsType<NoticeBlock>(again.Request.View.Blocks[0]).Text);
        _manager.Prompts.Respond(again.Id, PromptResponse.Declined);
        await Assert.ThrowsAsync<TransferException>(() => signingIn);
    }

    [Fact]
    public async Task The_cookies_a_site_renews_are_kept_each_for_its_own_account()
    {
        await SignInAsync(Cookies("youtube.com", YouTubeCookies));
        await SignInAsync(Cookies("vimeo.com", VimeoCookies));
        _ytDlp.Renew = cookies => cookies.Replace("youtube-1", "youtube-2", StringComparison.Ordinal)
            + ".youtube.com\tTRUE\t/\tTRUE\t0\tnew\tnew-1\n.elsewhere.test\tTRUE\t/\tTRUE\t0\ttracker\tother-1\n";
        await _engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);

        var youTube = await KeptAsync("youtube.com");
        Assert.Contains("youtube-2", youTube, StringComparison.Ordinal);
        Assert.Contains("new-1", youTube, StringComparison.Ordinal);
        Assert.Contains("google-1", youTube, StringComparison.Ordinal);
        Assert.DoesNotContain("vimeo-1", youTube, StringComparison.Ordinal);
        Assert.DoesNotContain("other-1", youTube, StringComparison.Ordinal);
        Assert.Equal(VimeoCookies, await KeptAsync("vimeo.com"));
        _ytDlp.Renew = null;
        await InspectedWithAsync("youtube-2");
    }

    [Fact]
    public async Task A_site_that_clears_its_cookies_or_a_run_that_fails_to_write_them_leaves_those_kept()
    {
        await SignInAsync(Cookies("vimeo.com", VimeoCookies));

        _ytDlp.Renew = _ => "# Netscape HTTP Cookie File\n";
        await _engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);

        Assert.Equal(VimeoCookies, await KeptAsync("vimeo.com"));
    }

    [Fact]
    public async Task What_a_run_ends_with_isnt_kept_where_the_user_signed_out_or_in_again_meanwhile()
    {
        await SignInAsync(Cookies("youtube.com", YouTubeCookies));
        await SignInAsync(Cookies("vimeo.com", VimeoCookies));
        _ytDlp.Hold = new TaskCompletionSource();
        _ytDlp.Renew = cookies => cookies.Replace("-1", "-renewed", StringComparison.Ordinal);
        var job = await _manager.AddAsync(Clip, Downloads, cancellationToken: Token);
        await _ytDlp.Halfway.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);

        await _manager.Accounts.SignOutAsync("ytdlp", "youtube.com", Token);
        await SignInAsync(Cookies("vimeo.com", VimeoCookies.Replace("vimeo-1", "vimeo-new", StringComparison.Ordinal)));
        _ytDlp.Hold.SetResult();
        await Wait.UntilAsync(() => _manager.Find(job.Id)!.State == JobState.Completed, () => "it's downloaded");

        Assert.Null(await _secrets.GetAsync("naqel.account:ytdlp:youtube.com", SiteSignIns.CookiesField, Token));
        Assert.Contains("vimeo-new", await KeptAsync("vimeo.com"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_is_kept_between_signing_out_and_its_secrets_being_deleted()
    {
        var account = new AccountInfo("ytdlp", "vimeo.com", "vimeo.com");
        var secrets = new KeptSecrets { Kept = { [SiteSignIns.CookiesField] = VimeoCookies } };
        await _engine.SignIns.GetTokenAsync(account, secrets, refresh: false, Token);
        await _engine.SignIns.RenewAsync("vimeo.com", VimeoCookies, "renewed", Token);
        Assert.Equal("renewed", secrets.Kept[SiteSignIns.CookiesField]);

        await _engine.SignIns.SignOutAsync(account, secrets, Token);
        await _engine.SignIns.RenewAsync("vimeo.com", "renewed", "renewed again", Token);

        Assert.Equal("renewed", secrets.Kept[SiteSignIns.CookiesField]);
    }

    [Theory]
    [InlineData("[youtube] abc123: Sign in to confirm you’re not a bot. This helps protect our community. Use --cookies-from-browser or --cookies for the authentication. See  https://github.com/yt-dlp/yt-dlp/wiki/FAQ  for how to manually pass cookies",
        "[youtube] abc123: Sign in to confirm you’re not a bot. This helps protect our community.")]
    [InlineData("[vimeo] 1: The web client only works when logged-in. Use --cookies, --cookies-from-browser, --username and --password, --netrc-cmd, or --netrc (vimeo) to provide account credentials",
        "[vimeo] 1: The web client only works when logged-in.")]
    public async Task Where_a_sign_in_is_missing_its_said_so_and_where_theres_one_that_it_ended(string error, string reason)
    {
        _ytDlp.Error = error;
        _naqel.Environment.Language = "de";

        var looked = await Assert.ThrowsAsync<TransferException>(() => _engine.InspectAsync(Clip, new Dictionary<string, string>(), Token));
        Assert.Equal((TransferErrorKind.Unauthorized, $"{reason} Melden Sie sich unter „Konten“ bei der Website an und versuchen Sie es dann erneut."), (looked.Kind, looked.Message));
        var failed = await FailedAsync();
        Assert.Equal((TransferErrorKind.Unauthorized, "errors.signIn", reason, $"{reason} Sign in to the site under Accounts, then retry.", false),
            (failed.Kind, failed.Key, failed.Arguments["reason"], failed.Message, failed.IsTransient));

        _ytDlp.Error = null;
        await SignInAsync(Cookies("youtube.com", YouTubeCookies));
        _ytDlp.Error = error;
        Assert.Equal(("errors.signInAgain", $"{reason} The sign-in to the site may have expired. Sign in again under Accounts, then retry."), ((failed = await FailedAsync()).Key, failed.Message));
    }

    private static Dictionary<string, string> Cookies(string site, string cookies) => new() { ["site"] = site, ["method"] = "cookies", ["cookies"] = cookies };

    private static Dictionary<string, string> Password(string site, string user, string password) =>
        new() { ["site"] = site, ["method"] = "password", ["user"] = user, ["password"] = password };

    private static SettingDefinition Field(PendingPrompt asked, string key) =>
        asked.Request.View.Blocks.OfType<FieldsBlock>().Single().Fields.Single(field => field.Key == key);

    private async Task<PendingPrompt> AskedAsync(string? after = null)
    {
        await Wait.UntilAsync(() => _manager.Prompts.Pending is [var asked] && asked.Id != after, () => "it asks");
        return _manager.Prompts.Pending[0];
    }

    private async Task<AccountInfo> SignInAsync(Dictionary<string, string> values)
    {
        var signingIn = _manager.Accounts.SignInAsync("ytdlp", cancellationToken: Token);
        var asked = await AskedAsync();
        _manager.Prompts.Respond(asked.Id, new PromptResponse("signIn") { Values = values });
        await Wait.UntilAsync(() => signingIn.IsCompleted, () => $"it's signed in: {(_manager.Prompts.Pending is [var again] ? ((NoticeBlock)again.Request.View.Blocks[0]).Text : null)}");
        return await signingIn;
    }

    private async Task InspectedWithAsync(string cookie)
    {
        await _engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);
        Assert.Contains(cookie, _ytDlp.SignedIn[^1].Cookies, StringComparison.Ordinal);
    }

    private async Task<string> KeptAsync(string site) =>
        JsonDocument.Parse(await _manager.Accounts.GetTokenAsync("ytdlp", site, refresh: false, Token)).RootElement.GetProperty("Cookies").GetString()!;

    private async Task DownloadAsync()
    {
        var job = await _manager.AddAsync(Clip, Downloads, cancellationToken: Token);
        await Wait.UntilAsync(() => _manager.Find(job.Id)!.State == JobState.Completed, () => $"it's downloaded: {_manager.Find(job.Id)!.Error}");
    }

    private async Task<JobError> FailedAsync()
    {
        var job = await _manager.AddAsync(Clip, Downloads, cancellationToken: Token);
        await Wait.UntilAsync(() => _manager.Find(job.Id)!.State == JobState.Failed, () => "it failed");
        return _manager.Find(job.Id)!.Error!;
    }

    private sealed class KeptSecrets : IAccountSecrets
    {
        public Dictionary<string, string?> Kept { get; } = [];

        public Task<string?> GetAsync(string key, CancellationToken cancellationToken) => Task.FromResult(Kept.GetValueOrDefault(key));

        public Task SetAsync(string key, string? value, CancellationToken cancellationToken)
        {
            Kept[key] = value;
            return Task.CompletedTask;
        }
    }
}
