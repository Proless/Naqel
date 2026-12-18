using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Naqel.Plugin.YtDlp.Tests;

/// <summary>
/// yt-dlp as the tests have it: says its version, describes a video of three heights, and downloads it into the folder
/// it's given in two formats, a picture and a sound, printing what Naqel asks it to; or, asked for the playlist the link
/// is in, each of <see cref="Playlist"/>'s videos into a folder of the playlist's name; or fails as told, or waits
/// halfway until it's let go or stopped.
/// </summary>
internal sealed class FakeYtDlp : IToolRunner
{
    private readonly Lock _lock = new();
    private readonly List<IReadOnlyList<string>> _calls = [];

    public string Version { get; set; } = "2026.12.12";

    public string Title { get; set; } = "A clip";

    /// <summary>The videos of the playlist the link is in, by title, if it's in one.</summary>
    public IReadOnlyList<string>? Playlist { get; set; }

    public const string PlaylistTitle = "A list";

    public byte[] Content { get; set; } = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i % 251))];

    /// <summary>yt-dlp's error, which makes every download fail with it.</summary>
    public string? Error { get; set; }

    /// <summary>Holds a download halfway until it's set, or the download is stopped.</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>Set once a held download is halfway.</summary>
    public TaskCompletionSource Halfway { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Stopped { get; private set; }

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
        var whole = Playlist != null && arguments.Contains("--yes-playlist");
        if (arguments.Contains("--dump-single-json"))
        {
            // A playlist with its first video only, as asked
            output(whole ? "{\"title\": \"" + PlaylistTitle + "\", \"entries\": [{\"title\": \"" + Playlist![0] + "\", \"formats\": [" : "{\"title\": \"" + Title + "\", \"formats\": [");
            output("{\"format_id\": \"140\", \"vcodec\": \"none\", \"acodec\": \"mp4a\", \"height\": null},");
            output("{\"format_id\": \"18\", \"vcodec\": \"avc1\", \"height\": 360}, {\"format_id\": \"136\", \"vcodec\": \"avc1\", \"height\": 720},");
            output("{\"format_id\": \"137\", \"vcodec\": \"avc1\", \"height\": 1080}, {\"format_id\": \"248\", \"vcodec\": \"vp9\", \"height\": 1080}]}" + (whole ? "]}" : ""));
            return 0;
        }
        if (Error != null)
        {
            errors("WARNING: [youtube] something to say");
            errors("ERROR: " + Error);
            return 1;
        }

        var folder = ValueOf(arguments, "-P");
        var extension = arguments.Contains("--extract-audio") ? "m4a" : "mp4";
        if (whole)
        {
            // Into the folder its template names, which a playlist's title fills in
            var template = ValueOf(arguments, "-o");
            Assert.StartsWith("%(playlist_title,playlist_id|.)s/", template, StringComparison.Ordinal);
            Directory.CreateDirectory(Path.Combine(folder, PlaylistTitle));
            for (var i = 0; i < Playlist!.Count; i++)
            {
                var path = Path.Combine(folder, PlaylistTitle, $"{Playlist[i]} [v{i.ToString(CultureInfo.InvariantCulture)}].{extension}");
                output($"[naqel-video] {Content.Length} {Playlist.Count} {Playlist[i]}");
                output($"[naqel-progress] 1024 {Content.Length} NA NA");
                output($"[naqel-progress] {Content.Length} {Content.Length} NA 2000");
                await File.WriteAllBytesAsync(path, Content, cancellationToken);
                output("[naqel-file] " + path);
            }
            return 0;
        }
        var file = Path.Combine(folder, $"{Title} [abc123].{extension}");
        var picture = Content.Length * 2 / 3;
        var sound = Content.Length - picture;
        output($"[naqel-video] {Content.Length} 0 {Title}");
        output($"[naqel-progress] 1024 {picture} NA NA");
        output($"[naqel-progress] {picture / 2} {picture} NA 1500.5");
        if (Hold is { } hold)
        {
            Halfway.TrySetResult();
            try
            {
                await hold.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Stopped++;
                throw;
            }
        }
        output($"[naqel-progress] {picture} {picture} NA 2000");
        output($"[naqel-progress] 1024 NA {sound} NA");
        output($"[naqel-progress] {sound} {sound} NA 2000");
        await File.WriteAllBytesAsync(file, Content, cancellationToken);
        output("[naqel-file] " + file);
        return 0;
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

    public static ToolSources Sources { get; } = new(
        new Uri("https://releases.test/yt-dlp/"), new Uri("https://releases.test/deno/"), new Uri("https://releases.test/ffmpeg/"));

    public ToolPlatform Platform { get; }

    public byte[] YtDlp { get; private set; } = [];

    public byte[] Deno { get; private set; } = [];

    /// <summary>A file served instead of yt-dlp, which its checksum doesn't name.</summary>
    public byte[]? Tampered { get; set; }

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
            _files[new Uri(Sources.YtDlp, "SHA2-256SUMS")] = Sums(("yt-dlp", "other"u8.ToArray()), (Platform.YtDlpAsset, ytDlp), ("yt-dlp_macos", "other"u8.ToArray()));
            var denoZip = Zip((Platform.Executable("deno"), deno));
            _files[new Uri(Sources.Deno, Platform.DenoAsset)] = denoZip;
            _files[new Uri(Sources.Deno, Platform.DenoAsset + ".sha256sum")] = Sums((Platform.DenoAsset, denoZip));
            _files[new Uri(Sources.Ffmpeg, Platform.FfmpegAsset)] = ffmpeg;
            _files[new Uri(Sources.Ffmpeg, "checksums.sha256")] = Sums(("ffmpeg-master-latest-win32-gpl.zip", "other"u8.ToArray()), (Platform.FfmpegAsset, ffmpeg));
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _requests.Add(request.RequestUri!);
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
