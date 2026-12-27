using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// The sites yt-dlp knows, by the patterns of their links, so a link to any of them goes to it by itself, and those it
/// can sign in to with a password. yt-dlp says them, without the network: the list that comes with the plugin does until
/// yt-dlp is there, and from then on the one of the yt-dlp that's there, asked for anew whenever that changes.
/// </summary>
/// <param name="runner">Runs yt-dlp</param>
/// <param name="directory">The folder the list is kept in, with what has yt-dlp say it</param>
[SuppressMessage("Design", "CA1001", Justification = "The locks never create a wait handle, so they hold nothing to release")]
public sealed class YtDlpSites(IToolRunner runner, string directory)
{
    /// <summary>The link that has yt-dlp say its sites, through the plugin of its own it's run with.</summary>
    public const string Link = "naqel:sites";

    /// <summary>The link that has yt-dlp do nothing, through the same plugin, such as when it's only to read a browser's cookies.</summary>
    public const string NothingLink = "naqel:nothing";

    // What a site hands out as it is, such as a picture or an archive, is a download, not a page with a video
    private static readonly HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase)
    {
        ".7z", ".apk", ".appimage", ".bin", ".bz2", ".csv", ".deb", ".dmg", ".doc", ".docx", ".epub", ".exe", ".gif", ".gz", ".img", ".iso", ".jar", ".jpeg", ".jpg",
        ".msi", ".odt", ".pdf", ".pkg", ".png", ".ppt", ".pptx", ".rar", ".rpm", ".svg", ".tar", ".tgz", ".torrent", ".txt", ".webp", ".xls", ".xlsx", ".xz", ".zip", ".zst"
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _list = Path.Combine(directory, "sites.json");
    private readonly SemaphoreSlim _listing = new(1, 1);
    private readonly SemaphoreSlim _writing = new(1, 1);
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
    /// The names yt-dlp looks up a user name and a password by for <paramref name="site"/>, a domain such as
    /// <c>vimeo.com</c>, or none where it can't sign in there with them.
    /// </summary>
    public IReadOnlyList<string> LoginsFor(string site)
    {
        ArgumentNullException.ThrowIfNull(site);
        return [.. Current.Logins.Where(login => login.Hosts.Any(host => IsWithin(host, site) || IsWithin(site, WithoutWww(host)))).Select(login => login.Machine)];
    }

    /// <summary>Whether <paramref name="host"/> is <paramref name="domain"/> or a subdomain of it.</summary>
    public static bool IsWithin(string host, string domain)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(domain);
        return host.Equals(domain, StringComparison.OrdinalIgnoreCase) || domain.Length > 0 && host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The folder yt-dlp is given as <c>--plugin-dirs</c>, with Naqel's plugins of yt-dlp's: the one that answers a link of
    /// Naqel's own (<see cref="Link"/>, <see cref="NothingLink"/>), and the one that asks for a video's room.
    /// </summary>
    internal async Task<string> PluginsAsync(CancellationToken cancellationToken)
    {
        var plugins = Path.Combine(directory, "sites");
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var (kind, name) in new[] { ("extractor", "naqel_sites.py"), ("postprocessor", "naqel_room.py") })
            {
                // yt-dlp looks for its plugins in this folder of a folder of theirs
                var module = Path.Combine(plugins, "naqel", "yt_dlp_plugins", kind, name);
                var content = Resource(name);
                // Not again while it's as it should be, as another yt-dlp may be reading it
                if (!File.Exists(module) || await File.ReadAllTextAsync(module, cancellationToken).ConfigureAwait(false) != content)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(module)!);
                    await File.WriteAllTextAsync(module, content, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _writing.Release();
        }
        return plugins;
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
            var plugins = await PluginsAsync(cancellationToken).ConfigureAwait(false);
            var said = new StringBuilder();
            var errors = new YtDlpOutput();
            var exit = await runner.RunAsync(ytDlp, ["--ignore-config", "--plugin-dirs", plugins, "--dump-single-json", "--", Link], line => said.AppendLine(line), errors.TakeError, cancellationToken).ConfigureAwait(false);
            if (exit != 0)
            {
                throw errors.Failure(exit);
            }
            var list = (JsonSerializer.Deserialize<SiteList>(said.ToString(), Json) ?? new SiteList("", [], [])) with { Version = version };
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
            if (File.Exists(_list) && JsonSerializer.Deserialize<SiteList>(File.ReadAllText(_list), Json) is { Sites.Count: > 0, Logins: not null } list)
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

    private static string WithoutWww(string host) => host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;

    private sealed record SiteList(string Version, IReadOnlyList<Site> Sites, IReadOnlyList<Login>? Logins);

    private sealed record Site(string Name, IReadOnlyList<string> Patterns);

    // A site yt-dlp signs in to with a password: the name it looks it up by, and the hosts of its test links
    private sealed record Login(string Machine, IReadOnlyList<string> Hosts);

    private sealed record Known(string Version, int Count, IReadOnlyList<Regex> Patterns, IReadOnlyList<Login> Logins)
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
            return new Known(list.Version, list.Sites.Count, patterns, list.Logins ?? []);
        }
    }
}
