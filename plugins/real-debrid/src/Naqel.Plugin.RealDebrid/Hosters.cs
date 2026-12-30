using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Naqel.Plugin.RealDebrid;

/// <summary>What a link is to Real-Debrid.</summary>
internal enum LinkKind
{
    /// <summary>Nothing it takes.</summary>
    None,

    /// <summary>A file at a file host.</summary>
    File,

    /// <summary>A folder at a file host, or a page of links.</summary>
    Folder,

    /// <summary>A link container, such as a DLC file.</summary>
    Container
}

/// <summary>
/// The links Real-Debrid takes: the patterns it lists for file hosts' files and folders, kept in a file so they're known
/// as Naqel starts, and asked for anew once a day, as the hosts come and go.
/// </summary>
internal sealed class Hosters
{
    /// <summary>The extensions of link containers it reads.</summary>
    public static readonly string[] Containers = [".dlc", ".ccf", ".ccf3", ".rsdf"];

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(200);

    private readonly HttpClient _client;
    private readonly string _path;
    private readonly TimeProvider _time;
    private volatile Patterns _patterns;
    private int _refreshing;

    public Hosters(HttpClient client, string path, TimeProvider time)
    {
        _client = client;
        _path = path;
        _time = time;
        _patterns = Load();
    }

    /// <summary>What <paramref name="link"/> is, from its address alone.</summary>
    public LinkKind KindOf(Uri link)
    {
        if (!link.IsAbsoluteUri || link.Scheme != Uri.UriSchemeHttp && link.Scheme != Uri.UriSchemeHttps)
        {
            return LinkKind.None;
        }
        var address = link.AbsoluteUri;
        var patterns = _patterns;
        // Folders first, as a host's pattern for files can take any of its links
        return Matches(patterns.Folders, address) ? LinkKind.Folder
            : Matches(patterns.Files, address) ? LinkKind.File
            : Containers.Any(extension => link.AbsolutePath.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) ? LinkKind.Container
            : LinkKind.None;
    }

    /// <summary>Asks for the patterns anew in the background once they're a day old, without holding anything up.</summary>
    public void KeepFresh()
    {
        if (_time.GetUtcNow() - _patterns.Fetched < TimeSpan.FromDays(1) || Interlocked.Exchange(ref _refreshing, 1) == 1)
        {
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await RefreshAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                // The ones known stay in use; asked again in an hour, not with every link
                Trace.TraceWarning($"Real-Debrid's list of file hosts couldn't be fetched: {ex.Message}");
                _patterns = _patterns with { Fetched = _time.GetUtcNow() - TimeSpan.FromHours(23) };
            }
            finally
            {
                Interlocked.Exchange(ref _refreshing, 0);
            }
        });
    }

    /// <summary>Asks Real-Debrid for the patterns, which it says without an account, and keeps them.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var list = new HosterList(_time.GetUtcNow(),
            await _client.GetFromJsonAsync<List<string>>(new Uri(RealDebridApi.Address, "hosts/regex"), cancellationToken).ConfigureAwait(false) ?? [],
            await _client.GetFromJsonAsync<List<string>>(new Uri(RealDebridApi.Address, "hosts/regexFolder"), cancellationToken).ConfigureAwait(false) ?? []);
        _patterns = Patterns.Of(list);
        await File.WriteAllTextAsync(_path, JsonSerializer.Serialize(list), cancellationToken).ConfigureAwait(false);
    }

    private Patterns Load()
    {
        try
        {
            if (File.Exists(_path) && JsonSerializer.Deserialize<HosterList>(File.ReadAllText(_path)) is { } list)
            {
                return Patterns.Of(list);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Fetched anew
        }
        return new Patterns(DateTimeOffset.MinValue, [], []);
    }

    private static bool Matches(IReadOnlyList<Regex> patterns, string address)
    {
        foreach (var pattern in patterns)
        {
            try
            {
                // From the link's start, or after its scheme, as a few leave that out: never a link inside another's query
                if (pattern.Match(address) is { Success: true, Index: <= 6 })
                {
                    return true;
                }
            }
            catch (RegexMatchTimeoutException)
            {
                // Not one of its links, then
            }
        }
        return false;
    }

    private sealed record HosterList(DateTimeOffset Fetched, IReadOnlyList<string> Files, IReadOnlyList<string> Folders);

    private sealed record Patterns(DateTimeOffset Fetched, IReadOnlyList<Regex> Files, IReadOnlyList<Regex> Folders)
    {
        public static Patterns Of(HosterList list) => new(list.Fetched, Read(list.Files), Read(list.Folders));

        // Written as PHP's, between slashes; one .NET can't read is left out rather than all of them
        private static List<Regex> Read(IReadOnlyList<string> patterns)
        {
            var read = new List<Regex>();
            foreach (var pattern in patterns)
            {
                var end = pattern.LastIndexOf('/');
                if (!pattern.StartsWith('/') || end < 2)
                {
                    continue;
                }
                try
                {
                    read.Add(new Regex(pattern[1..end], RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout));
                }
                catch (ArgumentException)
                {
                    // Left out
                }
            }
            return read;
        }
    }
}
