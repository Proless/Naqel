using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// The sites yt-dlp knows, by the patterns of their links, so a link to any of them goes to it by itself. yt-dlp says
/// them, without the network: the list that comes with the plugin does until yt-dlp is there, and from then on the one
/// of the yt-dlp that's there, asked for anew whenever that changes.
/// </summary>
/// <param name="runner">Runs yt-dlp</param>
/// <param name="directory">The folder the list is kept in, with what has yt-dlp say it</param>
[SuppressMessage("Design", "CA1001", Justification = "The lock never creates a wait handle, so it holds nothing to release")]
public sealed class YtDlpSites(IToolRunner runner, string directory)
{
    /// <summary>The link that has yt-dlp say its sites, through the plugin of its own it's run with.</summary>
    public const string Link = "naqel:sites";

    // What a site hands out as it is, such as a picture or an archive, is a download, not a page with a video
    private static readonly HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase)
    {
        ".7z", ".apk", ".appimage", ".bin", ".bz2", ".csv", ".deb", ".dmg", ".doc", ".docx", ".epub", ".exe", ".gif", ".gz", ".img", ".iso", ".jar", ".jpeg", ".jpg",
        ".msi", ".odt", ".pdf", ".pkg", ".png", ".ppt", ".pptx", ".rar", ".rpm", ".svg", ".tar", ".tgz", ".torrent", ".txt", ".webp", ".xls", ".xlsx", ".xz", ".zip", ".zst"
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _list = Path.Combine(directory, "sites.json");
    private readonly SemaphoreSlim _listing = new(1, 1);
    private volatile Known? _known;

    /// <summary>The version of the yt-dlp whose sites these are.</summary>
    public string Version => Current.Version;

    /// <summary>How many sites there are.</summary>
    public int Count => Current.Count;

    private Known Current => _known ??= Load();

    /// <summary>Whether yt-dlp knows the site of <paramref name="link"/>, from the link alone, and it's no plain file there.</summary>
    public bool Know(Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var address = link.AbsoluteUri;
        return !Files.Contains(Path.GetExtension(link.AbsolutePath)) && Current.Patterns.Any(pattern => Matches(pattern, address));
    }

    /// <summary>
    /// Has yt-dlp say its sites, where those known are another version's. One that can't say them leaves those known.
    /// </summary>
    /// <param name="ytDlp">yt-dlp's path</param>
    /// <param name="version">Its version</param>
    /// <param name="cancellationToken">Stops asking</param>
    public async Task KeepUpAsync(string ytDlp, string version, CancellationToken cancellationToken)
    {
        await _listing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Version == version)
            {
                return;
            }
            // yt-dlp looks for its plugins in this folder of a folder of theirs
            var plugins = Path.Combine(directory, "sites");
            var module = Path.Combine(plugins, "naqel", "yt_dlp_plugins", "extractor", "naqel_sites.py");
            Directory.CreateDirectory(Path.GetDirectoryName(module)!);
            await File.WriteAllTextAsync(module, Resource("naqel_sites.py"), cancellationToken).ConfigureAwait(false);

            var said = new StringBuilder();
            var errors = new YtDlpOutput();
            var exit = await runner.RunAsync(ytDlp, ["--ignore-config", "--plugin-dirs", plugins, "--dump-single-json", "--", Link], line => said.AppendLine(line), errors.TakeError, cancellationToken).ConfigureAwait(false);
            if (exit != 0)
            {
                throw errors.Failure(exit);
            }
            var list = (JsonSerializer.Deserialize<SiteList>(said.ToString(), Json) ?? new SiteList("", [])) with { Version = version };
            if (list.Sites.Count == 0)
            {
                throw new TransferException("yt-dlp named no site", TransferErrorKind.Protocol, side: TransferSide.Engine);
            }
            _known = Known.Of(list);
            await File.WriteAllTextAsync(_list, JsonSerializer.Serialize(list, Json), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TransferException or JsonException or IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"yt-dlp {version} couldn't say the sites it knows, so those of {Version} stay: {ex.Message}");
        }
        finally
        {
            _listing.Release();
        }
    }

    private Known Load()
    {
        try
        {
            if (File.Exists(_list) && JsonSerializer.Deserialize<SiteList>(File.ReadAllText(_list), Json) is { Sites.Count: > 0 } list)
            {
                return Known.Of(list);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Said anew with the next transfer; until then, the plugin's own
        }
        return Known.Of(JsonSerializer.Deserialize<SiteList>(Resource("sites.json"), Json)!);
    }

    private static bool Matches(Regex pattern, string address)
    {
        try
        {
            return pattern.IsMatch(address);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static string Resource(string name)
    {
        using var stream = typeof(YtDlpSites).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The plugin has no {name}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private sealed record SiteList(string Version, IReadOnlyList<Site> Sites);

    private sealed record Site(string Name, IReadOnlyList<string> Patterns);

    private sealed record Known(string Version, int Count, IReadOnlyList<Regex> Patterns)
    {
        public static Known Of(SiteList list)
        {
            var patterns = new List<Regex>();
            foreach (var site in list.Sites)
            {
                foreach (var pattern in site.Patterns)
                {
                    try
                    {
                        patterns.Add(PythonPattern.ToRegex(pattern));
                    }
                    catch (ArgumentException ex)
                    {
                        // One .NET can't read leaves out its site, not all of them
                        Trace.TraceWarning($"yt-dlp's pattern for {site.Name} can't be read: {ex.Message}");
                    }
                }
            }
            return new Known(list.Version, list.Sites.Count, patterns);
        }
    }
}
