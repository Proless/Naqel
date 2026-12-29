namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// Getting the programs: each from its release for the platform, checked against its checksum, put in place whole, and
/// yt-dlp kept up to date.
/// </summary>
public sealed class YtDlpToolsTests : IDisposable
{
    private static readonly ToolPlatform Linux = new(Windows: false, Arm64: false);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "NaqelYtDlpToolsTests", Guid.NewGuid().ToString("N"));
    private readonly FakeYtDlp _ytDlp = new();
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task The_first_time_it_gets_each_program_for_linux_from_its_release_and_asks_yt_dlp_its_version()
    {
        var releases = new FakeReleases(Linux);
        using var tools = Tools(releases);
        Assert.False(tools.Installed);
        Assert.Null(tools.Version);

        await tools.EnsureAsync(keepUpToDate: true, Token);

        Assert.True(tools.Installed);
        Assert.Equal(Path.Combine(_directory, "yt-dlp"), tools.YtDlp);
        Assert.Equal(releases.YtDlp, await File.ReadAllBytesAsync(tools.YtDlp, Token));
        Assert.Equal(releases.Deno, await File.ReadAllBytesAsync(tools.Deno, Token));
        // ffmpeg and ffprobe from the archive's bin folder, and nothing else of it
        Assert.Equal("#!/bin/sh\necho ffmpeg\n", await File.ReadAllTextAsync(Path.Combine(tools.Ffmpeg, "ffmpeg"), Token));
        Assert.Equal("#!/bin/sh\necho ffprobe\n", await File.ReadAllTextAsync(Path.Combine(tools.Ffmpeg, "ffprobe"), Token));
        Assert.Equal(["ffmpeg", "ffprobe"], Directory.GetFiles(tools.Ffmpeg).Select(Path.GetFileName).Order());
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(tools.YtDlp).HasFlag(UnixFileMode.UserExecute));
            Assert.True(File.GetUnixFileMode(Path.Combine(tools.Ffmpeg, "ffmpeg")).HasFlag(UnixFileMode.UserExecute));
        }
        // Nothing half done is left
        Assert.Empty(Directory.GetFiles(_directory, "*.download").Concat(Directory.GetFiles(_directory, "*.partial", SearchOption.AllDirectories)));
        Assert.Equal(_ytDlp.Version, tools.Version);
        Assert.Equal(["--version"], Assert.Single(_ytDlp.Calls));
        Assert.Equal(
            ["yt-dlp/SHA2-256SUMS", "yt-dlp/SHA2-256SUMS.sig", "yt-dlp/yt-dlp_linux", "deno/deno-x86_64-unknown-linux-gnu.zip.sha256sum", "deno/deno-x86_64-unknown-linux-gnu.zip",
                "ffmpeg/checksums.sha256", "ffmpeg/ffmpeg-master-latest-linux64-gpl.tar.xz"],
            releases.Requests.Select(request => request.AbsolutePath.TrimStart('/')));
    }

    [Fact]
    public async Task On_windows_for_arm64_it_gets_the_programs_built_for_it()
    {
        var platform = new ToolPlatform(Windows: true, Arm64: true);
        var releases = new FakeReleases(platform);
        using var tools = Tools(releases, platform);

        await tools.EnsureAsync(keepUpToDate: true, Token);

        Assert.Equal(Path.Combine(_directory, "yt-dlp.exe"), tools.YtDlp);
        Assert.Equal(Path.Combine(_directory, "deno.exe"), tools.Deno);
        Assert.Equal(["ffmpeg.exe", "ffprobe.exe"], Directory.GetFiles(tools.Ffmpeg).Select(Path.GetFileName).Order());
        Assert.Equal(releases.Deno, await File.ReadAllBytesAsync(tools.Deno, Token));
        Assert.Contains(new Uri(FakeReleases.Sources.YtDlp, "yt-dlp_arm64.exe"), releases.Requests);
        Assert.Contains(new Uri(FakeReleases.Sources.Deno, "deno-aarch64-pc-windows-msvc.zip"), releases.Requests);
        Assert.Contains(new Uri(FakeReleases.Sources.Ffmpeg, "ffmpeg-master-latest-winarm64-gpl.zip"), releases.Requests);
    }

    [Fact]
    public async Task A_download_that_isnt_what_its_release_names_is_refused_and_not_kept()
    {
        var releases = new FakeReleases(Linux) { Tampered = "something else"u8.ToArray() };
        using var tools = Tools(releases);

        var refused = await Assert.ThrowsAsync<TransferException>(() => tools.EnsureAsync(keepUpToDate: true, Token));

        Assert.Equal(TransferErrorKind.Integrity, refused.Kind);
        Assert.False(File.Exists(tools.YtDlp));
        Assert.Empty(Directory.GetFiles(_directory, "*.download"));
    }

    [Theory]
    [InlineData("other checksums")]
    [InlineData("another key")]
    [InlineData("no signature")]
    public async Task A_yt_dlp_its_project_didnt_sign_is_refused_even_with_the_right_checksum(string how)
    {
        var releases = new FakeReleases(Linux);
        // Whoever can put another program there can name its checksum too, but not sign that
        var program = "a stranger's"u8.ToArray();
        var sums = System.Text.Encoding.UTF8.GetBytes($"{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(program))}  {Linux.YtDlpAsset}\n");
        using var stranger = System.Security.Cryptography.RSA.Create(2048);
        releases.Replace(Linux.YtDlpAsset, program);
        releases.Replace("SHA2-256SUMS", sums);
        if (how != "other checksums")
        {
            releases.Replace("SHA2-256SUMS.sig", how == "another key" ? FakeReleases.Sign(sums, stranger) : []);
        }
        using var tools = Tools(releases);

        var refused = await Assert.ThrowsAsync<TransferException>(() => tools.EnsureAsync(keepUpToDate: true, Token));

        Assert.Equal(TransferErrorKind.Integrity, refused.Kind);
        Assert.False(File.Exists(tools.YtDlp));
        Assert.DoesNotContain(new Uri(FakeReleases.Sources.YtDlp, Linux.YtDlpAsset), releases.Requests);
    }

    [Fact]
    public async Task A_real_release_of_yt_dlps_is_known_by_its_signature_and_a_changed_one_isnt()
    {
        // Those of 2026-12-13
        var sums = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "yt-dlp-SHA2-256SUMS"), Token);
        var signature = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "yt-dlp-SHA2-256SUMS.sig"), Token);

        Assert.True(ReleaseSignature.Verify(sums, signature, ReleaseSignature.YtDlpKey));
        Assert.False(ReleaseSignature.Verify([.. sums, (byte)'\n'], signature, ReleaseSignature.YtDlpKey));
        Assert.False(ReleaseSignature.Verify(sums, signature, FakeReleases.Sources.YtDlpKey));
        // Whatever is cut off or changed in it, it's no signature, and nothing fails
        for (var at = 0; at < signature.Length; at++)
        {
            Assert.False(ReleaseSignature.Verify(sums, signature.AsSpan(0, at), ReleaseSignature.YtDlpKey));
        }
        for (var at = 0; at < 48; at++)
        {
            foreach (var other in new byte[] { 0, 1, 0x7f, 0xff })
            {
                var changed = signature.ToArray();
                changed[at] ^= other;
                _ = ReleaseSignature.Verify(sums, changed, ReleaseSignature.YtDlpKey);
            }
        }
    }

    [Fact]
    public async Task Once_there_it_looks_for_a_new_yt_dlp_once_a_day_and_only_while_kept_up_to_date()
    {
        var releases = new FakeReleases(Linux);
        using var tools = Tools(releases);
        await tools.EnsureAsync(keepUpToDate: true, Token);
        var asked = releases.Requests.Count;

        // Within a day, or not kept up to date, nothing is asked
        _time.Now += TimeSpan.FromHours(23);
        await tools.EnsureAsync(keepUpToDate: true, Token);
        _time.Now += TimeSpan.FromDays(2);
        await tools.EnsureAsync(keepUpToDate: false, Token);
        Assert.Equal(asked, releases.Requests.Count);

        // A day on, its checksums are asked for, and a new version downloaded, but nothing else
        releases.Publish(ytDlp: "yt-dlp 2"u8.ToArray(), deno: "deno 2"u8.ToArray());
        _ytDlp.Version = "2027.01.01";
        await tools.EnsureAsync(keepUpToDate: true, Token);
        Assert.Equal(["yt-dlp/SHA2-256SUMS", "yt-dlp/SHA2-256SUMS.sig", "yt-dlp/yt-dlp_linux"], releases.Requests.Skip(asked).Select(request => request.AbsolutePath.TrimStart('/')));
        Assert.Equal("yt-dlp 2"u8.ToArray(), await File.ReadAllBytesAsync(tools.YtDlp, Token));
        Assert.Equal("deno 1"u8.ToArray(), await File.ReadAllBytesAsync(tools.Deno, Token));
        Assert.Equal("2027.01.01", tools.Version);

        // And then not again that day
        asked = releases.Requests.Count;
        await tools.EnsureAsync(keepUpToDate: true, Token);
        Assert.Equal(asked, releases.Requests.Count);
    }

    [Fact]
    public async Task While_a_new_yt_dlp_cant_be_got_it_goes_on_with_the_one_there_and_looks_again_after_an_hour()
    {
        var releases = new FakeReleases(Linux);
        using var tools = Tools(releases);
        await tools.EnsureAsync(keepUpToDate: true, Token);
        releases.Publish(ytDlp: "yt-dlp 2"u8.ToArray(), deno: "deno 1"u8.ToArray());

        // GitHub can't be reached
        _time.Now += TimeSpan.FromDays(1);
        releases.Failure = new HttpRequestException("No such host is known");
        await tools.EnsureAsync(keepUpToDate: true, Token);
        Assert.Equal("yt-dlp 1"u8.ToArray(), await File.ReadAllBytesAsync(tools.YtDlp, Token));
        Assert.Equal(_ytDlp.Version, tools.Version);

        // It isn't asked again for each transfer, but after an hour, and what it answers then may be broken
        var asked = releases.Requests.Count;
        await tools.EnsureAsync(keepUpToDate: true, Token);
        Assert.Equal(asked, releases.Requests.Count);
        (releases.Failure, releases.Tampered) = (null, "something else"u8.ToArray());
        _time.Now += TimeSpan.FromHours(1);
        await tools.EnsureAsync(keepUpToDate: true, Token);
        Assert.True(releases.Requests.Count > asked);
        Assert.Equal("yt-dlp 1"u8.ToArray(), await File.ReadAllBytesAsync(tools.YtDlp, Token));

        releases.Tampered = null;
        _time.Now += TimeSpan.FromHours(1);
        await tools.EnsureAsync(keepUpToDate: true, Token);
        Assert.Equal("yt-dlp 2"u8.ToArray(), await File.ReadAllBytesAsync(tools.YtDlp, Token));
    }

    [Fact]
    public async Task Updating_gets_each_program_whose_release_changed_and_says_yt_dlps_version()
    {
        var releases = new FakeReleases(Linux);
        using var tools = Tools(releases);
        await tools.EnsureAsync(keepUpToDate: false, Token);

        // Nothing new: only the checksums are asked for
        var asked = releases.Requests.Count;
        Assert.Equal(_ytDlp.Version, await tools.UpdateAsync(Token));
        Assert.Equal(["yt-dlp/SHA2-256SUMS", "yt-dlp/SHA2-256SUMS.sig", "deno/deno-x86_64-unknown-linux-gnu.zip.sha256sum", "ffmpeg/checksums.sha256"],
            releases.Requests.Skip(asked).Select(request => request.AbsolutePath.TrimStart('/')));

        releases.Publish(ytDlp: "yt-dlp 2"u8.ToArray(), deno: "deno 2"u8.ToArray());
        _ytDlp.Version = "2027.01.01";
        Assert.Equal("2027.01.01", await tools.UpdateAsync(Token));
        Assert.Equal("yt-dlp 2"u8.ToArray(), await File.ReadAllBytesAsync(tools.YtDlp, Token));
        Assert.Equal("deno 2"u8.ToArray(), await File.ReadAllBytesAsync(tools.Deno, Token));
    }

    [Fact]
    public async Task A_program_missing_is_got_again_without_the_others()
    {
        var releases = new FakeReleases(Linux);
        using var tools = Tools(releases);
        await tools.EnsureAsync(keepUpToDate: false, Token);
        File.Delete(tools.Deno);
        var asked = releases.Requests.Count;

        await tools.EnsureAsync(keepUpToDate: false, Token);

        Assert.True(tools.Installed);
        Assert.Equal(["deno/deno-x86_64-unknown-linux-gnu.zip.sha256sum", "deno/deno-x86_64-unknown-linux-gnu.zip"],
            releases.Requests.Skip(asked).Select(request => request.AbsolutePath.TrimStart('/')));
    }

    private YtDlpTools Tools(FakeReleases releases, ToolPlatform? platform = null) =>
        new(_directory, new HttpClient(releases), _ytDlp, platform ?? Linux, FakeReleases.Sources, _time);
}
