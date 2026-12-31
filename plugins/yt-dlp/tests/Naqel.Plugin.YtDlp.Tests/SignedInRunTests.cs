using Naqel.Files;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Plugins.Testing;
using Naqel.Storage;

namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// Signing in with the user's website accounts, under a real manager with a fake yt-dlp: what each run is given and for how
/// long, the cookies it gives back, and what's said where a sign-in is missing.
/// </summary>
public sealed class SignedInRunTests : IAsyncLifetime
{
    private static readonly Uri Clip = new("https://www.youtube.com/watch?v=abc123");
    private static readonly WebsiteSignIn YouTube = new("youtube.com")
    {
        Cookies = [new WebsiteCookie(".youtube.com", "SID", "youtube-1") { Secure = true }, new WebsiteCookie(".google.com", "NID", "google-1") { Secure = true }]
    };
    private static readonly WebsiteSignIn Vimeo = new("vimeo.com") { Cookies = [new WebsiteCookie(".vimeo.com", "vimeo", "vimeo-1") { Secure = true }] };

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelSignedInRunTests", Guid.NewGuid().ToString("N"));
    private readonly FakeYtDlp _ytDlp = new();
    private readonly FakeNaqel _naqel = new();
    private YtDlpEngine _engine = null!;
    private TransferManager _manager = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string SignInFolder => Path.Combine(_temp, "plugin", "sign-ins");

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(_temp, "downloads"));
        // Left by a Naqel that was killed
        Directory.CreateDirectory(Path.Combine(SignInFolder, "old"));
        await File.WriteAllTextAsync(Path.Combine(SignInFolder, "old", "cookies.txt"), "old", Token);
        var tools = new YtDlpTools(Path.Combine(_temp, "plugin", "tools"), new HttpClient(new FakeReleases(ToolPlatform.Current)), _ytDlp, sources: FakeReleases.Sources);
        _engine = new YtDlpEngine(key => key == YtDlpPlugin.AutoUpdateSetting ? "false" : null, tools, _ytDlp, Path.Combine(_temp, "plugin"), new HttpClient(new FakePictures()), _naqel.Websites, new FakeEntries(), _naqel.Localizer);
        var locations = new StorageLocations();
        locations.Add("downloads", new FileStorage(Path.Combine(_temp, "downloads")));
        _manager = new TransferManager(new TransferManagerOptions { Locations = locations, Engines = { _engine } });
        await _manager.StartAsync(Token);
    }

    public async ValueTask DisposeAsync()
    {
        await _manager.DisposeAsync();
        await _naqel.DisposeAsync();
        Directory.Delete(_temp, recursive: true);
    }

    [Fact]
    public async Task Every_run_gets_the_cookies_of_every_site_in_a_file_thats_gone_after_it_and_gives_back_the_renewed()
    {
        Assert.False(Directory.Exists(SignInFolder));
        await InspectAsync();
        _naqel.Websites.SignIn(YouTube);
        _naqel.Websites.SignIn(Vimeo);
        _ytDlp.Renew = cookies => cookies.Replace("youtube-1", "youtube-2", StringComparison.Ordinal);

        await InspectAsync();
        var transfer = await AddAsync();
        await Wait.UntilAsync(() => _manager.Find(transfer)!.State == TransferStatus.Completed, () => $"it's downloaded: {_manager.Find(transfer)!.Error}");

        // Nothing where nobody is signed in, then a look and a download, each with both sites', and nothing of them on the command line
        var all = CookiesFile.Write([.. YouTube.Cookies, .. Vimeo.Cookies]);
        Assert.Equal([(null, null), (all, null), (all, null)], _ytDlp.SignedIn);
        Assert.DoesNotContain(_ytDlp.Calls.SelectMany(call => call), argument => argument.Contains("youtube-1", StringComparison.Ordinal));
        Assert.Equal(["youtube-2", "google-1", "vimeo-1"], _naqel.Websites.Renewed.Select(cookie => cookie.Value));
        Assert.Equal(2, _ytDlp.SecretFiles.Distinct().Count());
        Assert.DoesNotContain(_ytDlp.SecretFiles, file => File.Exists(file));
        Assert.Empty(Directory.GetFileSystemEntries(SignInFolder));
    }

    [Fact]
    public async Task A_stopped_downloads_file_goes_too_also_where_something_else_reads_it_just_then()
    {
        _naqel.Websites.SignIn(YouTube);
        _ytDlp.Hold = new TaskCompletionSource();
        var transfer = await AddAsync();
        await _ytDlp.Halfway.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        // As a virus scanner does; only on Windows does it keep the file from being deleted
        using (File.Open(_ytDlp.SecretFiles[^1], FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            await _manager.PauseAsync(transfer, Token);
            await Wait.UntilAsync(() => _manager.Find(transfer)!.State == TransferStatus.Paused, () => "the transfer paused");
        }

        await Wait.UntilAsync(() => Directory.GetFileSystemEntries(SignInFolder).Length == 0, () => "the file is gone");
        // One that was stopped may have been writing them
        Assert.Empty(_naqel.Websites.Renewed);
    }

    [Fact]
    public async Task A_user_name_and_a_password_go_to_the_site_alone_as_yt_dlp_reads_them()
    {
        _naqel.Websites.SignIn(new WebsiteSignIn("vimeo.com") { User = "jane@example.test", Password = """p\a"ss #1""" });

        await InspectAsync();

        Assert.Equal([(null, "machine vimeo login \"jane@example.test\" password \"p\\\\a\\\"ss #1\"\n")], _ytDlp.SignedIn);
        Assert.DoesNotContain(_ytDlp.SecretFiles, file => File.Exists(file));
    }

    [Theory]
    [InlineData("[youtube] abc123: Sign in to confirm you’re not a bot. This helps protect our community. Use --cookies-from-browser or --cookies for the authentication. See  https://github.com/yt-dlp/yt-dlp/wiki/FAQ  for how to manually pass cookies",
        "[youtube] abc123: Sign in to confirm you’re not a bot. This helps protect our community.")]
    [InlineData("[vimeo] 1: The web client only works when logged-in. Use --cookies, --cookies-from-browser, --username and --password, --netrc-cmd, or --netrc (vimeo) to provide account credentials",
        "[vimeo] 1: The web client only works when logged-in.")]
    public async Task Where_a_sign_in_is_missing_its_said_so_and_where_theres_one_that_it_ended_or_cant_be_used(string error, string reason)
    {
        _ytDlp.Error = error;
        _naqel.Environment.Language = "de";

        var looked = await Assert.ThrowsAsync<TransferException>(InspectAsync);
        Assert.Equal((TransferErrorKind.Unauthorized, $"{reason} Melden Sie sich unter „Konten“ bei der Website an und versuchen Sie es dann erneut."), (looked.Kind, looked.Message));
        var failed = await FailedAsync();
        Assert.Equal((TransferErrorKind.Unauthorized, "errors.signIn", reason, $"{reason} Sign in to the site under Accounts, then retry.", false),
            (failed.Kind, failed.Key, failed.Arguments["reason"], failed.Message, failed.IsTransient));

        _naqel.Websites.SignIn(YouTube);
        Assert.Equal(("errors.signInAgain", $"{reason} The sign-in to the site may have expired. Sign in again under Accounts, then retry."), ((failed = await FailedAsync()).Key, failed.Message));
        // yt-dlp has no sign-in with a password for it
        _naqel.Websites.SignIn(new WebsiteSignIn("youtube.com") { User = "jane", Password = "secret" });
        Assert.Equal(("errors.signInWithCookies", $"{reason} yt-dlp can't sign in to this site with a user name and password. Sign in with cookies under Accounts, then retry."), ((failed = await FailedAsync()).Key, failed.Message));
    }

    private Task InspectAsync() => _engine.InspectAsync(Clip, new Dictionary<string, string>(), Token);

    private async Task<string> AddAsync() => (await _manager.AddAsync(Clip, new Uri("location://downloads/"), cancellationToken: Token)).Id;

    private async Task<TransferError> FailedAsync()
    {
        var transfer = await AddAsync();
        await Wait.UntilAsync(() => _manager.Find(transfer)!.State == TransferStatus.Failed, () => "it failed");
        return _manager.Find(transfer)!.Error!;
    }
}
