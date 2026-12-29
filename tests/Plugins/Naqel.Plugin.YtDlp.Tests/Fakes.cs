using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// yt-dlp as the tests have it: says its version, describes a video of three heights, and downloads it into the folder
/// it's given in two formats, a picture and a sound, printing what Naqel asks it to; or, asked for the playlist the link
/// is in, each of <see cref="Playlist"/>'s videos into a folder of the playlist's name, but for those its archive has; or
/// fails as told, with everything or some of a playlist's videos, or waits halfway until it's let go or stopped. It asks
/// Naqel for room before each video, and passes over those that are refused, as its plugin does.
/// </summary>
internal sealed class FakeYtDlp : IToolRunner
{
    private readonly Lock _lock = new();
    private readonly List<IReadOnlyList<string>> _calls = [];

    /// <summary>The version whose sites come with the plugin, so it isn't asked for them unless a test changes it.</summary>
    public static string Known { get; } = new YtDlpSites(new ProcessToolRunner(), Path.GetTempPath()).Version;

    public string Version { get; set; } = Known;

    /// <summary>The sites it says it knows, as JSON, or something else.</summary>
    public string Sites { get; set; } = """[{"name": "new", "patterns": ["https?://(?:www\\.)?new\\.test/(?P<id>\\d+)"]}]""";

    /// <summary>The sites it says it signs in to with a password, as JSON.</summary>
    public string Logins { get; set; } = """[{"machine": "new", "hosts": ["www.new.test", "short.test"]}]""";

    public string Title { get; set; } = "A clip";

    /// <summary>The videos of the playlist the link is in, by title, if it's in one.</summary>
    public IReadOnlyList<string>? Playlist { get; set; }

    public const string PlaylistTitle = "A list";

    /// <summary>What it says of a playlist or a channel instead, as its quick list.</summary>
    public string? Listing { get; set; }

    public byte[] Content { get; set; } = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i % 251))];

    /// <summary>
    /// What it says of a video, its formats worst first, as yt-dlp lists them: two sounds, a small picture with its own
    /// sound, one whose size only follows from its rate, two of 1080p, the better in WebM and fast, a storyboard, which is
    /// neither, and one whose id yt-dlp would take for more than an id.
    /// </summary>
    public string Video { get; set; } = """
        {"title": "TITLE", "duration": 100, "channel": "A channel", "thumbnail": "https://pictures.test/large.jpg",
         "thumbnails": [{"url": "https://pictures.test/small.jpg", "width": 120}, {"url": "https://pictures.test/medium.jpg", "width": 640}, {"url": "https://pictures.test/large.jpg", "width": 1280}],
         "formats": [
          {"format_id": "sb0", "ext": "mhtml", "vcodec": "none", "acodec": "none", "height": 90},
          {"format_id": "140", "ext": "m4a", "vcodec": "none", "acodec": "mp4a.40.2", "height": null, "filesize": 1000000, "abr": 129.5, "language": "en"},
          {"format_id": "251", "ext": "webm", "vcodec": "none", "acodec": "opus", "filesize_approx": 2000000, "abr": 160},
          {"format_id": "18", "ext": "mp4", "vcodec": "avc1.42001E", "acodec": "mp4a.40.2", "height": 360, "fps": 30, "filesize": 5000000},
          {"format_id": "136", "ext": "mp4", "vcodec": "avc1.4d401f", "acodec": "none", "height": 720, "fps": 30, "tbr": 800},
          {"format_id": "137", "ext": "mp4", "vcodec": "avc1.640028", "acodec": "none", "height": 1080, "fps": 30, "filesize": 40000000},
          {"format_id": "a+b", "ext": "mp4", "vcodec": "avc1", "acodec": "none", "height": 1080, "fps": 30},
          {"format_id": "303", "ext": "webm", "vcodec": "vp9", "acodec": "none", "height": 1080, "fps": 59.94, "filesize": 50000000}],
         "subtitles": {"en": [{"ext": "vtt", "name": "English"}], "de": [{"ext": "vtt"}], "live_chat": [{"ext": "json"}], "x-house": [{"ext": "vtt", "name": "House style"}], ".*": [{"ext": "vtt"}]},
         "automatic_captions": {"en-orig": [{"ext": "vtt", "name": "English (Original)"}], "fr": [{"ext": "vtt", "name": "French"}]}}
        """;

    /// <summary>yt-dlp's error, which makes every download, and every look at a link, fail with it.</summary>
    public string? Error { get; set; }

    /// <summary>The videos of the playlist it can't get, by their places in it from 0, each with its error.</summary>
    public Dictionary<int, string> Broken { get; } = [];

    /// <summary>How much room each video says it needs, by its place in the playlist from 0; its size unless a test says otherwise.</summary>
    public Func<int, long?>? Needs { get; set; }

    /// <summary>How often it asked for room.</summary>
    public int Asked { get; private set; }

    /// <summary>Called with each video that's whole, before it says so.</summary>
    public Action? Made { get; set; }

    /// <summary>The place in the playlist, from 0, of the video <see cref="Hold"/> holds.</summary>
    public int HoldAt { get; set; }

    /// <summary>Holds a download halfway until it's set, or the download is stopped.</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>Set once a held download is halfway.</summary>
    public TaskCompletionSource Halfway { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Stopped { get; private set; }

    /// <summary>The video's chapters' files, by name, where it's asked for one each.</summary>
    public IReadOnlyList<string> Chapters { get; set; } = [];

    /// <summary>What a single video's download ends with.</summary>
    public int ExitCode { get; set; }

    /// <summary>The file it says it ended with, instead of its own.</summary>
    public string? Says { get; set; }

    /// <summary>What it says of an option's value, before it does anything.</summary>
    public string? WrongOption { get; set; }

    /// <summary>What each run was given to sign in with, but those that only read a browser: its file of cookies and of passwords.</summary>
    public List<(string? Cookies, string? Passwords)> SignedIn { get; } = [];

    /// <summary>The files those were in, and where a browser's cookies went.</summary>
    public List<string> SecretFiles { get; } = [];

    /// <summary>The cookies a run ends with, from those it was given, as sites renew them.</summary>
    public Func<string, string>? Renew { get; set; }

    /// <summary>The cookies each browser has, of any site, as a <c>cookies.txt</c>; one it can't read has none here.</summary>
    public Dictionary<string, string> Browsers { get; } = [];

    /// <summary>How often a browser's cookies were read.</summary>
    public int BrowsersRead => Calls.Count(call => call.Contains("--cookies-from-browser"));

    public IReadOnlyList<IReadOnlyList<string>> Calls
    {
        get
        {
            lock (_lock)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>The downloads it ran, not asking its version or describing a video.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Downloads => [.. Calls.Where(call => !call.Contains("--version") && !call.Contains("--dump-single-json"))];

    /// <summary>How often it was asked for the sites it knows.</summary>
    public int SitesAsked => Calls.Count(call => call[^1] == YtDlpSites.Link);

    /// <summary>What each download was told it has already, as its archive said it when it ran.</summary>
    public List<string[]> Archives { get; } = [];

    /// <summary>The line it says a video with, as Naqel asks for it.</summary>
    public static string VideoLine(string? title, long? size, int? count = null, string id = "abc123") => "[naqel-video] " + JsonSerializer.Serialize(
        new { extractor_key = "Fake", id, title, filesize = (long?)null, filesize_approx = (double?)size, n_entries = count, playlist_count = count });

    /// <summary>The line it says a file with.</summary>
    public static string FileLine(string path, string id = "abc123", string title = "A clip", int? place = null) => "[naqel-file] " + JsonSerializer.Serialize(new
    {
        filepath = path,
        extractor_key = "Fake",
        id,
        title,
        channel = "A channel",
        upload_date = "20240131",
        playlist_index = place,
        playlist_count = place == null ? (int?)null : 3,
        webpage_url_domain = "fake.test"
    });

    public static string ValueOf(IReadOnlyList<string> arguments, string option) => arguments[arguments.ToList().IndexOf(option) + 1];

    public async Task<int> RunAsync(string program, IReadOnlyList<string> arguments, Action<string> output, Action<string> errors, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _calls.Add([.. arguments]);
        }
        await Task.Yield();
        if (arguments.Contains("--version"))
        {
            output(Version);
            return 0;
        }
        if (WrongOption is { } wrong)
        {
            errors("Usage: yt-dlp_linux [OPTIONS] URL [URL...]");
            errors("");
            errors("yt-dlp_linux: error: " + wrong);
            return 2;
        }
        if (arguments[^1] == YtDlpSites.NothingLink && !arguments.Contains("--cookies"))
        {
            return 0;
        }
        if (arguments.Contains("--cookies-from-browser"))
        {
            Assert.Equal("naqel:nothing", arguments[^1]);
            Assert.True(File.Exists(Path.Combine(ValueOf(arguments, "--plugin-dirs"), "naqel", "yt_dlp_plugins", "extractor", "naqel_sites.py")));
            var browser = ValueOf(arguments, "--cookies-from-browser");
            if (!Browsers.TryGetValue(browser, out var has))
            {
                errors($"ERROR: could not find {browser} cookies database");
                return 1;
            }
            lock (_lock)
            {
                SecretFiles.Add(ValueOf(arguments, "--cookies"));
            }
            await File.WriteAllTextAsync(ValueOf(arguments, "--cookies"), has, cancellationToken);
            return 0;
        }
        if (arguments[^1] != YtDlpSites.Link)
        {
            await SignInAsync(arguments, cancellationToken);
        }
        if (Error != null)
        {
            errors("WARNING: [youtube] something to say");
            errors("ERROR: " + Error);
            return 1;
        }
        if (arguments[^1] == YtDlpSites.Link)
        {
            // Through the plugin it's run with, which is where yt-dlp looks for one
            Assert.True(File.Exists(Path.Combine(ValueOf(arguments, "--plugin-dirs"), "naqel", "yt_dlp_plugins", "extractor", "naqel_sites.py")));
            output($"{{\"_type\": \"playlist\", \"entries\": [], \"sites\": {Sites}, \"logins\": {Logins}}}");
            return 0;
        }
        // The playlist where it's asked for, or where the link is one rather than a video in one
        var isPlaylist = arguments[^1].Contains("/playlist", StringComparison.Ordinal) || arguments[^1].Contains("/@", StringComparison.Ordinal);
        var whole = (Playlist ?? (Listing == null ? null : [])) != null && (isPlaylist || arguments.Contains("--yes-playlist"));
        if (arguments.Contains("--dump-single-json"))
        {
            // It repeats its arguments, and says which of the two it takes where the link names both
            errors("[debug] Command-line config: ['--ignore-config', '--no-playlist', '-v']");
            if (Playlist != null && !isPlaylist)
            {
                errors(whole
                    ? "[youtube:tab] Downloading playlist PL1 - add --no-playlist to download just the video abc123"
                    : "[youtube:tab] Downloading just the video abc123 because of --no-playlist");
            }
            if (!whole)
            {
                output(Video.Replace("TITLE", Title, StringComparison.Ordinal));
                return 0;
            }
            // A playlist by a quick list of its first videos, as asked, with none of their formats
            Assert.Contains("--flat-playlist", arguments);
            var most = int.Parse(ValueOf(arguments, "--playlist-items").Split(':')[1], CultureInfo.InvariantCulture);
            output(Listing ?? JsonSerializer.Serialize(new
            {
                _type = "playlist",
                title = PlaylistTitle,
                uploader = "Someone",
                playlist_count = Playlist!.Count,
                entries = Playlist.Take(most).Select((title, i) => new { _type = "url", id = "v" + i, title, duration = 61 + i })
            }));
            return 0;
        }

        var folder = ValueOf(arguments, "-P");
        var archive = await File.ReadAllLinesAsync(ValueOf(arguments, "--download-archive"), cancellationToken);
        lock (_lock)
        {
            Archives.Add(archive);
        }
        var extension = arguments.Contains("--extract-audio") ? "m4a" : "mp4";
        if (whole)
        {
            // Into the folder its template names, which a playlist's title fills in
            var template = ValueOf(arguments, "-o");
            Assert.StartsWith("%(playlist_title,playlist_id|.)s/", template, StringComparison.Ordinal);
            Directory.CreateDirectory(Path.Combine(folder, PlaylistTitle));
            // Those asked for, by their places in it from 1
            var places = arguments.Contains("--playlist-items")
                ? ValueOf(arguments, "--playlist-items").Split(',').SelectMany(PlacesOf).Where(place => place < Playlist!.Count).ToHashSet()
                : [.. Enumerable.Range(0, Playlist!.Count)];
            var (failed, asked) = (false, 0);
            for (var i = 0; i < Playlist!.Count; i++)
            {
                var id = $"v{i.ToString(CultureInfo.InvariantCulture)}";
                if (!places.Contains(i) || archive.Contains("fake " + id))
                {
                    continue;
                }
                if (Broken.TryGetValue(i, out var broken))
                {
                    errors($"ERROR: [fake] {id}: {broken}");
                    failed = true;
                    continue;
                }
                var path = Path.Combine(folder, PlaylistTitle, $"{Playlist[i]} [v{i.ToString(CultureInfo.InvariantCulture)}].{extension}");
                output(VideoLine(Playlist[i], Content.Length, places.Count, id));
                if (await AskAsync(arguments, ++asked, i, output, errors, cancellationToken) is { } refused)
                {
                    if (refused.Length == 0)
                    {
                        return 1;
                    }
                    failed = true;
                    continue;
                }
                output($"[naqel-progress] 1024 {Content.Length} NA NA");
                if (i == HoldAt)
                {
                    await HoldAsync(cancellationToken);
                }
                output($"[naqel-progress] {Content.Length} {Content.Length} NA 2000");
                await File.WriteAllBytesAsync(path, Content, cancellationToken);
                await WriteBesideAsync(path, arguments, cancellationToken);
                Made?.Invoke();
                output(FileLine(path, id, Playlist[i], i + 1));
            }
            return failed ? 1 : 0;
        }
        var file = Path.Combine(folder, $"{Title} [abc123].{extension}");
        var picture = Content.Length * 2 / 3;
        var sound = Content.Length - picture;
        if (archive.Contains("fake abc123"))
        {
            return 0;
        }
        output(VideoLine(Title, Content.Length));
        if (await AskAsync(arguments, 1, 0, output, errors, cancellationToken) != null)
        {
            return 1;
        }
        output($"[naqel-progress] 1024 {picture} NA NA");
        output($"[naqel-progress] {picture / 2} {picture} NA 1500.5");
        await HoldAsync(cancellationToken);
        output($"[naqel-progress] {picture} {picture} NA 2000");
        output($"[naqel-progress] 1024 NA {sound} NA");
        output($"[naqel-progress] {sound} {sound} NA 2000");
        await File.WriteAllBytesAsync(file, Content, cancellationToken);
        await WriteBesideAsync(file, arguments, cancellationToken);
        Made?.Invoke();
        output(FileLine(Says ?? file));
        return ExitCode;
    }

    // Asks for a video's room, as Naqel's plugin does, and waits for the answer: null once there's room, or else what it says,
    // or nothing where nobody answers anymore
    private async Task<string?> AskAsync(IReadOnlyList<string> arguments, int number, int place, Action<string> output, Action<string> errors, CancellationToken cancellationToken)
    {
        const string plugin = "NaqelRoom:when=before_dl;answers=";
        Assert.True(File.Exists(Path.Combine(ValueOf(arguments, "--plugin-dirs"), "naqel", "yt_dlp_plugins", "postprocessor", "naqel_room.py")));
        Assert.StartsWith(plugin, ValueOf(arguments, "--use-postprocessor"), StringComparison.Ordinal);
        var answers = Path.Combine(ValueOf(arguments, "-P"), ValueOf(arguments, "--use-postprocessor")[plugin.Length..]);
        lock (_lock)
        {
            Asked++;
        }
        output("[naqel-room] " + JsonSerializer.Serialize(new { answer = number, needs = Needs == null ? Content.Length : Needs(place) }));
        var answer = Path.Combine(answers, number.ToString(CultureInfo.InvariantCulture));
        try
        {
            while (!File.Exists(answer))
            {
                if (!Directory.Exists(answers))
                {
                    return "";
                }
                await Task.Delay(5, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            lock (_lock)
            {
                Stopped++;
            }
            throw;
        }
        var refusal = await File.ReadAllTextAsync(answer, cancellationToken);
        if (refusal.Length == 0)
        {
            return null;
        }
        errors("ERROR: " + refusal);
        return refusal;
    }

    // What yt-dlp leaves beside a video: subtitles also where they're only put into the file
    private async Task WriteBesideAsync(string file, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var name = Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file));
        foreach (var (option, ending) in new[] { ("--write-subs", ".de.vtt"), ("--write-thumbnail", ".jpg"), ("--write-description", ".description"), ("--write-info-json", ".info.json") })
        {
            if (arguments.Contains(option))
            {
                await File.WriteAllTextAsync(name + ending, option, cancellationToken);
            }
        }
        // Not finished, such as what another video is at
        await File.WriteAllTextAsync(name + ".f1.mp4.part", "part", cancellationToken);
        if (arguments.Contains("--split-chapters") && Chapters.Count > 0)
        {
            Assert.Contains(arguments, argument => argument.StartsWith("chapter:", StringComparison.Ordinal) && argument.Contains("%(title).200B [%(id)s]/", StringComparison.Ordinal));
            Directory.CreateDirectory(name);
            foreach (var chapter in Chapters)
            {
                await File.WriteAllBytesAsync(Path.Combine(name, chapter + Path.GetExtension(file)), Content, cancellationToken);
            }
        }
    }

    // Reads what it signs in with, and has the cookies as they are once it's done
    private async Task SignInAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var cookies = arguments.Contains("--cookies") ? ValueOf(arguments, "--cookies") : null;
        var passwords = arguments.Contains("--netrc") ? ValueOf(arguments, "--netrc-location") : null;
        foreach (var file in new[] { cookies, passwords }.OfType<string>())
        {
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(file)!));
            }
        }
        var given = cookies == null ? null : await File.ReadAllTextAsync(cookies, cancellationToken);
        var typed = passwords == null ? null : await File.ReadAllTextAsync(passwords, cancellationToken);
        lock (_lock)
        {
            SignedIn.Add((given, typed));
            SecretFiles.AddRange(new[] { cookies, passwords }.OfType<string>());
        }
        if (given != null && Renew is { } renew)
        {
            await File.WriteAllTextAsync(cookies!, renew(given), cancellationToken);
        }
    }

    // One place from 1, or those from one to another, as it takes them
    private IEnumerable<int> PlacesOf(string places)
    {
        var parts = places.Split(':');
        var from = int.Parse(parts[0], CultureInfo.InvariantCulture);
        var to = parts.Length == 1 ? from : parts[1].Length == 0 ? Playlist!.Count : int.Parse(parts[1], CultureInfo.InvariantCulture);
        return Enumerable.Range(from - 1, Math.Max(0, to - from + 1));
    }

    private async Task HoldAsync(CancellationToken cancellationToken)
    {
        if (Hold is not { } hold)
        {
            return;
        }
        Halfway.TrySetResult();
        try
        {
            await hold.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            lock (_lock)
            {
                Stopped++;
            }
            throw;
        }
    }
}

/// <summary>
/// The programs' releases, served from memory: each file, and the lists of their checksums, at the addresses
/// <see cref="Sources"/> names, for a platform; what was asked for is kept.
/// </summary>
internal sealed class FakeReleases : HttpMessageHandler
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Uri, byte[]> _files = [];
    private readonly List<Uri> _requests = [];

    public FakeReleases(ToolPlatform platform)
    {
        Platform = platform;
        Publish(ytDlp: "yt-dlp 1"u8.ToArray(), deno: "deno 1"u8.ToArray());
    }

    /// <summary>What yt-dlp's releases here are signed with.</summary>
    public static RSA SigningKey { get; } = RSA.Create(2048);

    public static ToolSources Sources { get; } = new(
        new Uri("https://releases.test/yt-dlp/"), new Uri("https://releases.test/deno/"), new Uri("https://releases.test/ffmpeg/"))
    { YtDlpKey = SigningKey.ExportRSAPublicKeyPem() };

    public ToolPlatform Platform { get; }

    public byte[] YtDlp { get; private set; } = [];

    public byte[] Deno { get; private set; } = [];

    /// <summary>What every request fails with, such as while the internet is gone, or <c>null</c>.</summary>
    public Exception? Failure { get; set; }

    /// <summary>A file served instead of yt-dlp, which its checksum doesn't name.</summary>
    public byte[]? Tampered { get; set; }

    /// <summary>Replaces a file of yt-dlp's release, such as its checksums.</summary>
    public void Replace(string name, byte[] content)
    {
        lock (_lock)
        {
            _files[new Uri(Sources.YtDlp, name)] = content;
        }
    }

    /// <summary>A signature as GnuPG makes one of a file, with the hash and time a release's has.</summary>
    public static byte[] Sign(byte[] content, RSA key)
    {
        // Version 4, of a file, RSA, SHA-512, and the time as the one thing signed beside the file
        byte[] signed = [4, 0, 1, 10, 0, 6, 5, 2, 0x6b, 0x1d, 0xa4, 0x3a];
        var hash = SHA512.HashData([.. content, .. signed, 4, 0xff, 0, 0, 0, (byte)signed.Length]);
        var value = key.SignHash(hash, HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1).SkipWhile(each => each == 0).ToArray();
        var bits = value.Length * 8 - System.Numerics.BitOperations.LeadingZeroCount((uint)value[0]) + 24;
        byte[] packet = [.. signed, 0, 0, hash[0], hash[1], (byte)(bits >> 8), (byte)bits, .. value];
        return [0x89, (byte)(packet.Length >> 8), (byte)packet.Length, .. packet];
    }

    public IReadOnlyList<Uri> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>Makes new releases of yt-dlp and Deno, and of ffmpeg with them.</summary>
    public void Publish(byte[] ytDlp, byte[] deno)
    {
        YtDlp = ytDlp;
        Deno = deno;
        var ffmpeg = Platform.Windows ? FfmpegZip(Platform, deno) : File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ffmpeg-linux64.tar.xz"));
        lock (_lock)
        {
            _files.Clear();
            _files[new Uri(Sources.YtDlp, Platform.YtDlpAsset)] = ytDlp;
            var sums = Sums(("yt-dlp", "other"u8.ToArray()), (Platform.YtDlpAsset, ytDlp), ("yt-dlp_macos", "other"u8.ToArray()));
            _files[new Uri(Sources.YtDlp, "SHA2-256SUMS")] = sums;
            _files[new Uri(Sources.YtDlp, "SHA2-256SUMS.sig")] = Sign(sums, SigningKey);
            var denoZip = Zip((Platform.Executable("deno"), deno));
            _files[new Uri(Sources.Deno, Platform.DenoAsset)] = denoZip;
            _files[new Uri(Sources.Deno, Platform.DenoAsset + ".sha256sum")] = Platform.Windows ? FileHash(Platform.DenoAsset, denoZip) : Sums((Platform.DenoAsset, denoZip));
            _files[new Uri(Sources.Ffmpeg, Platform.FfmpegAsset)] = ffmpeg;
            _files[new Uri(Sources.Ffmpeg, "checksums.sha256")] = Sums(("ffmpeg-master-latest-win32-gpl.zip", "other"u8.ToArray()), (Platform.FfmpegAsset, ffmpeg));
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _requests.Add(request.RequestUri!);
            if (Failure != null)
            {
                return Task.FromException<HttpResponseMessage>(Failure);
            }
            if (!_files.TryGetValue(request.RequestUri!, out var content))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            if (Tampered != null && request.RequestUri == new Uri(Sources.YtDlp, Platform.YtDlpAsset))
            {
                content = Tampered;
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
        }
    }

    private static byte[] Sums(params (string Name, byte[] Content)[] files) =>
        Encoding.UTF8.GetBytes(string.Concat(files.Select(file => $"{Convert.ToHexStringLower(SHA256.HashData(file.Content))}  {file.Name}\n")));

    // Deno's for Windows are what PowerShell's Get-FileHash wrote where it was built
    private static byte[] FileHash(string name, byte[] content) =>
        Encoding.UTF8.GetBytes($"\r\nAlgorithm : SHA256\r\nHash      : {Convert.ToHexString(SHA256.HashData(content))}\r\nPath      : C:\\a\\deno\\deno\\target\\release\\{name}\r\n\r\n");

    private static byte[] Zip(params (string Name, byte[] Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        }
        return stream.ToArray();
    }

    // As yt-dlp's builds have it: the programs in a bin folder, with others beside them
    private static byte[] FfmpegZip(ToolPlatform platform, byte[] version)
    {
        var root = platform.FfmpegAsset[..^".zip".Length] + "/";
        return Zip(
            (root + "LICENSE.txt", "GPL"u8.ToArray()),
            (root + "bin/ffmpeg.exe", [.. "ffmpeg "u8.ToArray(), .. version]),
            (root + "bin/ffplay.exe", "ffplay"u8.ToArray()),
            (root + "bin/ffprobe.exe", "ffprobe"u8.ToArray()));
    }
}

/// <summary>
/// The pictures of videos, each its address' name as its bytes; any of them can be missing, not a picture, or too big.
/// </summary>
internal sealed class FakePictures : HttpMessageHandler
{
    private readonly Lock _lock = new();
    private readonly List<Uri> _requests = [];

    /// <summary>The pictures asked for, some at once.</summary>
    public IReadOnlyList<Uri> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests];
            }
        }
    }

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public string Type { get; set; } = "image/jpeg";

    public byte[]? Content { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _requests.Add(request.RequestUri!);
        }
        var response = new HttpResponseMessage(Status) { Content = new ByteArrayContent(Content ?? Encoding.UTF8.GetBytes(request.RequestUri!.AbsolutePath)) };
        response.Content.Headers.ContentType = new(Type);
        return Task.FromResult(response);
    }
}

/// <summary>Naqel's language as the tests have it: a message by its key where they give one, or else its English, each {argument} put in.</summary>
internal sealed class Localizer : IPluginLocalizer
{
    public Dictionary<string, string> Messages { get; } = [];

    public string Format(string key, string english, IReadOnlyDictionary<string, object?>? arguments = null) =>
        (arguments ?? new Dictionary<string, object?>()).Aggregate(Messages.GetValueOrDefault(key, english),
            (text, argument) => text.Replace($"{{{argument.Key}}}", argument.Value?.ToString(), StringComparison.Ordinal));
}

/// <summary>A clock the test moves.</summary>
internal sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

internal static class Wait
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static async Task UntilAsync(Func<bool> condition, Func<string> because)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            try
            {
                await Task.Delay(20, timeout.Token);
            }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested)
            {
                Assert.Fail($"Timed out waiting until {because()}");
            }
        }
    }

    public static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);
}

/// <summary>The accounts of a manager that's there only after the engine, as in the app.</summary>
internal sealed class LateAccounts : IAccounts
{
    public IAccounts? Accounts { get; set; }

    public IReadOnlyList<AccountInfo> OfService(string service) => Accounts?.OfService(service) ?? [];

    public Task<string> GetTokenAsync(string service, string accountId, bool refresh, CancellationToken cancellationToken) =>
        Accounts!.GetTokenAsync(service, accountId, refresh, cancellationToken);
}

/// <summary>The user's presets, as the entries of the plugin's list of them.</summary>
internal sealed class FakeEntries : IPluginEntries
{
    public List<PluginEntry> Presets { get; } = [];

    public event Action<string>? Changed
    {
        add { }
        remove { }
    }

    /// <summary>The id of one that's removed once it has been listed: while a transfer is added, but not yet started.</summary>
    public string? Vanishing { get; set; }

    public IReadOnlyList<PluginEntry> OfKind(string kind)
    {
        IReadOnlyList<PluginEntry> listed = kind == Preset.KindName ? [.. Presets] : [];
        Presets.RemoveAll(preset => preset.Id == Vanishing);
        return listed;
    }
}
