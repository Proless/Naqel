using System.Diagnostics;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using SharpCompress.Compressors.Xz;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// The programs the engine runs, in a folder of the plugin's own: yt-dlp, Deno, which yt-dlp needs for YouTube, and
/// ffmpeg, which joins a video's picture and sound. Each comes from its project's own releases on GitHub, checked against
/// the checksums published with them, yt-dlp's also against its project's signature, the first time it's needed; yt-dlp is kept up to date, as sites change often.
/// </summary>
/// <remarks>
/// Windows and Linux (with glibc), on x64 and Arm64. Installing and updating take turns, and a program is replaced only
/// once its new version is whole and checked.
/// </remarks>
public sealed class YtDlpTools : IDisposable
{
    /// <summary>How long yt-dlp goes without looking for a new version, while it's kept up to date.</summary>
    public static readonly TimeSpan UpdateInterval = TimeSpan.FromDays(1);

    /// <summary>How long it goes on with the yt-dlp it has before it looks again, after looking failed.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

    private const string StateFile = "installed.json";
    private static readonly JsonSerializerOptions StateJson = new() { WriteIndented = true };

    private readonly string _directory;
    private readonly HttpClient _http;
    private readonly IToolRunner _runner;
    private readonly ToolPlatform _platform;
    private readonly ToolSources _sources;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile string? _version;

    /// <summary>
    /// The programs in <paramref name="directory"/>, downloaded with <paramref name="http"/>.
    /// </summary>
    /// <param name="directory">The folder they're kept in</param>
    /// <param name="http">What downloads them</param>
    /// <param name="runner">What runs yt-dlp, to ask its version</param>
    /// <param name="platform">The system they're for; this one's unless given</param>
    /// <param name="sources">Where they come from; their projects' releases unless given</param>
    /// <param name="time">The clock, for when yt-dlp was last updated</param>
    public YtDlpTools(string directory, HttpClient http, IToolRunner runner, ToolPlatform? platform = null, ToolSources? sources = null, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(runner);
        _directory = directory;
        _http = http;
        _runner = runner;
        _platform = platform ?? ToolPlatform.Current;
        _sources = sources ?? ToolSources.Releases;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>yt-dlp's path.</summary>
    public string YtDlp => Path.Combine(_directory, _platform.Executable("yt-dlp"));

    /// <summary>Deno's path.</summary>
    public string Deno => Path.Combine(_directory, _platform.Executable("deno"));

    /// <summary>The folder with ffmpeg and ffprobe.</summary>
    public string Ffmpeg => Path.Combine(_directory, "ffmpeg");

    /// <summary>Whether every program is there.</summary>
    public bool Installed =>
        File.Exists(YtDlp) && File.Exists(Deno)
        && File.Exists(Path.Combine(Ffmpeg, _platform.Executable("ffmpeg"))) && File.Exists(Path.Combine(Ffmpeg, _platform.Executable("ffprobe")));

    /// <summary>yt-dlp's version, such as <c>2026.12.12</c>, once it's known; <c>null</c> before.</summary>
    public string? Version => _version;

    /// <summary>
    /// Gets the programs that aren't there yet, and with <paramref name="keepUpToDate"/>, a new version of yt-dlp when
    /// there's one and it wasn't looked for within <see cref="UpdateInterval"/>. Where that fails, the one there is used.
    /// </summary>
    /// <exception cref="TransferException">A program that isn't there couldn't be downloaded, or wasn't what its checksum says</exception>
    public async Task EnsureAsync(bool keepUpToDate, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await ReadStateAsync(cancellationToken).ConfigureAwait(false);
            var installing = !Installed;
            if (installing)
            {
                // What it just got is new enough for the day
                state = await InstallAsync(state, missingOnly: true, cancellationToken).ConfigureAwait(false) with { Checked = _time.GetUtcNow() };
            }
            else if (keepUpToDate && _time.GetUtcNow() - state.Checked >= UpdateInterval)
            {
                try
                {
                    state = await UpdateYtDlpAsync(state, cancellationToken).ConfigureAwait(false);
                    state = state with { Checked = _time.GetUtcNow() };
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                    && ex is TransferException or HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
                {
                    // The one there still works, such as while GitHub can't be reached, or Windows won't replace it as it runs
                    Trace.TraceWarning($"yt-dlp couldn't be updated, so Naqel goes on with the one it has: {ex.Message}");
                    state = state with { Checked = _time.GetUtcNow() - UpdateInterval + RetryInterval };
                }
            }
            await WriteStateAsync(state, cancellationToken).ConfigureAwait(false);
            if (_version == null || installing)
            {
                await ReadVersionAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Gets the newest version of each program where it isn't the one there, and every program that isn't there.
    /// </summary>
    /// <returns>yt-dlp's version</returns>
    /// <exception cref="TransferException">A program couldn't be downloaded, or wasn't what its checksum says</exception>
    public async Task<string> UpdateAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await ReadStateAsync(cancellationToken).ConfigureAwait(false);
            state = await InstallAsync(state, missingOnly: false, cancellationToken).ConfigureAwait(false);
            await WriteStateAsync(state with { Checked = _time.GetUtcNow() }, cancellationToken).ConfigureAwait(false);
            return await ReadVersionAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    private async Task<ToolState> InstallAsync(ToolState state, bool missingOnly, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_directory);
        if (!missingOnly || !File.Exists(YtDlp))
        {
            state = await UpdateYtDlpAsync(state with { YtDlp = File.Exists(YtDlp) ? state.YtDlp : null }, cancellationToken).ConfigureAwait(false);
        }
        if (!missingOnly || !File.Exists(Deno))
        {
            var asset = _platform.DenoAsset;
            var expected = await ChecksumAsync(new Uri(_sources.Deno, asset + ".sha256sum"), asset, cancellationToken).ConfigureAwait(false);
            if (!File.Exists(Deno) || state.Deno != expected)
            {
                await DownloadAsync(new Uri(_sources.Deno, asset), expected, async file =>
                {
                    await using var zip = await ZipFile.OpenReadAsync(file, cancellationToken).ConfigureAwait(false);
                    var entry = zip.GetEntry(_platform.Executable("deno"))
                        ?? throw Broken($"{asset} has no {_platform.Executable("deno")}");
                    await PlaceAsync(entry.Open(), Deno, cancellationToken).ConfigureAwait(false);
                }, cancellationToken).ConfigureAwait(false);
                state = state with { Deno = expected };
            }
        }
        if (!missingOnly || !File.Exists(Path.Combine(Ffmpeg, _platform.Executable("ffmpeg"))))
        {
            var asset = _platform.FfmpegAsset;
            var expected = await ChecksumAsync(new Uri(_sources.Ffmpeg, "checksums.sha256"), asset, cancellationToken).ConfigureAwait(false);
            if (!Installed || state.Ffmpeg != expected)
            {
                await DownloadAsync(new Uri(_sources.Ffmpeg, asset), expected, file => ExtractFfmpegAsync(file, asset, cancellationToken), cancellationToken).ConfigureAwait(false);
                state = state with { Ffmpeg = expected };
            }
        }
        return state;
    }

    private async Task<ToolState> UpdateYtDlpAsync(ToolState state, CancellationToken cancellationToken)
    {
        var asset = _platform.YtDlpAsset;
        var expected = await SignedChecksumAsync(new Uri(_sources.YtDlp, "SHA2-256SUMS"), asset, _sources.YtDlpKey, cancellationToken).ConfigureAwait(false);
        if (File.Exists(YtDlp) && state.YtDlp == expected)
        {
            return state;
        }
        await DownloadAsync(new Uri(_sources.YtDlp, asset), expected, async file =>
        {
            await using var content = File.OpenRead(file);
            await PlaceAsync(content, YtDlp, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        _version = null;
        return state with { YtDlp = expected };
    }

    // ffmpeg and ffprobe from the archive's bin folder, a zip on Windows and a tar in xz on Linux
    private async Task ExtractFfmpegAsync(string file, string asset, CancellationToken cancellationToken)
    {
        string[] wanted = [_platform.Executable("ffmpeg"), _platform.Executable("ffprobe")];
        var found = 0;
        if (_platform.Windows)
        {
            await using var zip = await ZipFile.OpenReadAsync(file, cancellationToken).ConfigureAwait(false);
            foreach (var entry in zip.Entries.Where(entry => IsWanted(entry.FullName)))
            {
                await PlaceAsync(await entry.OpenAsync(cancellationToken).ConfigureAwait(false), Path.Combine(Ffmpeg, entry.Name), cancellationToken).ConfigureAwait(false);
                found++;
            }
        }
        else
        {
            await using var archive = File.OpenRead(file);
            await using var xz = new XZStream(archive);
            await using var tar = new TarReader(xz);
            while (await tar.GetNextEntryAsync(copyData: false, cancellationToken).ConfigureAwait(false) is { } entry)
            {
                if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile && IsWanted(entry.Name) && entry.DataStream is { } data)
                {
                    await PlaceAsync(data, Path.Combine(Ffmpeg, Path.GetFileName(entry.Name)), cancellationToken).ConfigureAwait(false);
                    found++;
                }
            }
        }
        if (found < wanted.Length)
        {
            throw Broken($"{asset} has no {string.Join(" or ", wanted)} in its bin folder");
        }

        bool IsWanted(string name)
        {
            var parts = name.Replace('\\', '/').Split('/');
            return parts.Length >= 2 && parts[^2] == "bin" && wanted.Contains(parts[^1]);
        }
    }

    // The checksum the release names for asset, from its list of checksums
    private async Task<string> ChecksumAsync(Uri list, string asset, CancellationToken cancellationToken)
    {
        var text = await GetAsync(list, response => response.Content.ReadAsStringAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        return ChecksumIn(text, asset) ?? throw Broken($"{list} names no checksum for {asset}");
    }

    // The checksum from a list that has to be signed, as whoever could change a program where it comes from could change the
    // list beside it too
    private async Task<string> SignedChecksumAsync(Uri list, string asset, string key, CancellationToken cancellationToken)
    {
        var content = await GetAsync(list, response => response.Content.ReadAsByteArrayAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        var signature = await GetAsync(new Uri(list.AbsoluteUri + ".sig"), response => response.Content.ReadAsByteArrayAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        if (!ReleaseSignature.Verify(content, signature, key))
        {
            throw new TransferException($"{list} isn't signed by its project, so what it names isn't used", TransferErrorKind.Integrity, side: TransferSide.Source);
        }
        return ChecksumIn(System.Text.Encoding.UTF8.GetString(content), asset) ?? throw Broken($"{list} names no checksum for {asset}");
    }

    // A line for each file, its checksum before its name; or, as Deno's for Windows are, what PowerShell's Get-FileHash
    // writes: "Hash : <checksum>" and then "Path : <where it was built>"
    private static string? ChecksumIn(string text, string asset)
    {
        string? hash = null;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 2)
            {
                continue;
            }
            var value = parts[1].TrimStart(':', ' ');
            if (parts[0] == "Hash")
            {
                hash = value;
            }
            else if (parts[0] == "Path" && hash != null && value.Split('\\', '/')[^1] == asset)
            {
                return hash.ToLowerInvariant();
            }
            else if (parts[1].TrimStart('*') == asset)
            {
                return parts[0].ToLowerInvariant();
            }
        }
        return null;
    }

    // Downloads into a file of its own beside the programs, checks it, and hands it over to be put in place
    private async Task DownloadAsync(Uri url, string expected, Func<string, Task> install, CancellationToken cancellationToken)
    {
        var file = Path.Combine(_directory, Path.GetRandomFileName() + ".download");
        try
        {
            await GetAsync(url, async response =>
            {
                await using var target = File.Create(file);
                await response.Content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);
            string actual;
            await using (var content = File.OpenRead(file))
            {
                actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(content, cancellationToken).ConfigureAwait(false));
            }
            if (actual != expected)
            {
                throw new TransferException($"{url} isn't the file its release names: its SHA-256 is {actual}, not {expected}", TransferErrorKind.Integrity, side: TransferSide.Source);
            }
            await install(file).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(file);
        }
    }

    private async Task<T> GetAsync<T>(Uri url, Func<HttpResponseMessage, Task<T>> read, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new TransferException($"Couldn't download {url}: {(int)response.StatusCode} {response.ReasonPhrase}",
                    response.StatusCode == System.Net.HttpStatusCode.NotFound ? TransferErrorKind.NotFound : TransferErrorKind.Network,
                    isTransient: (int)response.StatusCode >= 500, side: TransferSide.Source);
            }
            return await read(response).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new TransferException($"Couldn't download {url}: {ex.Message}", TransferErrorKind.Network, isTransient: true, side: TransferSide.Source, innerException: ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TransferException($"Couldn't download {url}: the request timed out", TransferErrorKind.Timeout, isTransient: true, side: TransferSide.Source, innerException: ex);
        }
    }

    // Writes a program beside where it goes, then moves it there, so a program is never half there
    private static async Task PlaceAsync(Stream content, string path, CancellationToken cancellationToken)
    {
        await using (content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var partial = path + ".partial";
            await using (var target = File.Create(partial))
            {
                await content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(partial, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
            File.Move(partial, path, overwrite: true);
        }
    }

    private async Task<string> ReadVersionAsync(CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        var exit = await _runner.RunAsync(YtDlp, ["--version"], lines.Add, _ => { }, cancellationToken).ConfigureAwait(false);
        var version = lines.FirstOrDefault(line => line.Trim().Length > 0)?.Trim();
        if (exit != 0 || version == null)
        {
            throw new TransferException($"yt-dlp doesn't run here (it exited with {exit.ToString(CultureInfo.InvariantCulture)})", TransferErrorKind.Unsupported, side: TransferSide.Engine);
        }
        _version = version;
        return version;
    }

    private async Task<ToolState> ReadStateAsync(CancellationToken cancellationToken)
    {
        var path = Path.Combine(_directory, StateFile);
        if (!File.Exists(path))
        {
            return new ToolState();
        }
        try
        {
            await using var content = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync<ToolState>(content, StateJson, cancellationToken).ConfigureAwait(false) ?? new ToolState();
        }
        catch (JsonException)
        {
            return new ToolState();
        }
    }

    private async Task WriteStateAsync(ToolState state, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, StateFile);
        await using var content = File.Create(path);
        await JsonSerializer.SerializeAsync(content, state, StateJson, cancellationToken).ConfigureAwait(false);
    }

    private static TransferException Broken(string message) => new(message, TransferErrorKind.Protocol, side: TransferSide.Source);

    // The checksums of what's installed, as their releases name them, and when yt-dlp was last looked for
    private sealed record ToolState
    {
        public string? YtDlp { get; init; }

        public string? Deno { get; init; }

        public string? Ffmpeg { get; init; }

        public DateTimeOffset Checked { get; init; }
    }
}

/// <summary>
/// The system the programs are for, which decides which of their releases' files are downloaded.
/// </summary>
/// <param name="Windows">Windows, or else Linux</param>
/// <param name="Arm64">Arm64, or else x64</param>
public sealed record ToolPlatform(bool Windows, bool Arm64)
{
    /// <summary>This system.</summary>
    /// <exception cref="PlatformNotSupportedException">It isn't Windows or Linux on x64 or Arm64</exception>
    public static ToolPlatform Current =>
        (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) && RuntimeInformation.OSArchitecture is Architecture.X64 or Architecture.Arm64
            ? new ToolPlatform(OperatingSystem.IsWindows(), RuntimeInformation.OSArchitecture == Architecture.Arm64)
            : throw new PlatformNotSupportedException("yt-dlp runs here only on Windows and Linux, on x64 or Arm64");

    /// <summary>yt-dlp's file in its releases.</summary>
    public string YtDlpAsset => Windows ? (Arm64 ? "yt-dlp_arm64.exe" : "yt-dlp.exe") : (Arm64 ? "yt-dlp_linux_aarch64" : "yt-dlp_linux");

    /// <summary>Deno's file in its releases.</summary>
    public string DenoAsset => $"deno-{(Arm64 ? "aarch64" : "x86_64")}-{(Windows ? "pc-windows-msvc" : "unknown-linux-gnu")}.zip";

    /// <summary>ffmpeg's file in yt-dlp's builds of it.</summary>
    public string FfmpegAsset => $"ffmpeg-master-latest-{(Windows ? "win" : "linux")}{(Arm64 ? "arm64" : "64")}-gpl.{(Windows ? "zip" : "tar.xz")}";

    /// <summary>A program's file name here, such as <c>deno.exe</c> on Windows.</summary>
    public string Executable(string name) => Windows ? name + ".exe" : name;
}

/// <summary>
/// Where the programs are downloaded from: each a folder of a release's files, with its checksums beside them.
/// </summary>
/// <param name="YtDlp">yt-dlp's latest release, with <c>SHA2-256SUMS</c> and its signature, <c>SHA2-256SUMS.sig</c></param>
/// <param name="Deno">Deno's latest release, with a <c>.sha256sum</c> for each file</param>
/// <param name="Ffmpeg">yt-dlp's latest builds of ffmpeg, with <c>checksums.sha256</c></param>
public sealed record ToolSources(Uri YtDlp, Uri Deno, Uri Ffmpeg)
{
    /// <summary>The key yt-dlp's releases are signed with, an RSA public key as PEM.</summary>
    public string YtDlpKey { get; init; } = ReleaseSignature.YtDlpKey;

    /// <summary>Their projects' releases on GitHub.</summary>
    public static ToolSources Releases { get; } = new(
        new Uri("https://github.com/yt-dlp/yt-dlp/releases/latest/download/"),
        new Uri("https://github.com/denoland/deno/releases/latest/download/"),
        new Uri("https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/"));
}
