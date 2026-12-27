using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// What yt-dlp says while it downloads, through the lines Naqel asks it to print: each video's size and title, and how
/// many a playlist has, the progress of each of their formats (a video can be a picture and a sound downloaded one after
/// the other), and the files it ended with; and the errors it writes.
/// </summary>
/// <param name="before">How many of a playlist's videos earlier runs saved, which yt-dlp passes over without a word</param>
/// <param name="part">Whether it downloads only a part of the video, while the size it says is all of it</param>
public sealed partial class YtDlpOutput(int before = 0, bool part = false)
{
    /// <summary>The start of the line with what a video is, as JSON: its id, title and size, and how many its playlist has.</summary>
    public const string VideoPrefix = "[naqel-video] ";

    /// <summary>The start of a progress line.</summary>
    public const string ProgressPrefix = "[naqel-progress] ";

    /// <summary>The start of the line with a file yt-dlp ended with, as JSON: its path, its video's id, and what its name can have.</summary>
    public const string FilePrefix = "[naqel-file] ";

    /// <summary>
    /// The start of the line that asks for a video's room before it's downloaded, as JSON: how much it needs at most, or none
    /// where nothing says it, and the number of the answer. A plugin of yt-dlp's own prints it (<c>Sites/naqel_room.py</c>).
    /// </summary>
    public const string RoomPrefix = "[naqel-room] ";

    /// <summary>How long a transfer waits when a site says it's asked too much, before it's tried again.</summary>
    public static readonly TimeSpan RateLimitDelay = TimeSpan.FromMinutes(20);

    private static readonly string[] RateLimitWords = ["HTTP Error 429", "rate-limit", "rate limit"];

    // How a site says it wants a sign-in, or yt-dlp for it: by its options, which aren't Naqel's
    private static readonly string[] SignInWords = ["Use --cookies", "Use --username", "Sign in", "login", "log in", "logged in", "logged-in", "registered users", "private", "members-only"];
    private static readonly string[] OptionHints = ["Use --cookies", "Use --username"];

    private readonly Lock _lock = new();
    private long _doneBefore;
    private long _downloaded;
    private long? _partTotal;
    private readonly List<(string? Id, string? Title, long? Size, long Start)> _videos = [];
    // Of each playlist, as a channel's parts are each one
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private int _count;
    private double _rate;
    private readonly List<YtDlpFile> _files = [];
    private YtDlpQuestion? _question;
    private readonly List<string> _errors = [];
    private bool _inPlaylist;

    /// <summary>yt-dlp's arguments that print these lines, the progress twice a second at most.</summary>
    public static IReadOnlyList<string> Arguments { get; } =
    [
        "--newline", "--progress", "--progress-delta", "0.5", "--no-simulate",
        "--print", "video:" + VideoPrefix + "%(.{extractor_key,id,title,filesize,filesize_approx,n_entries,playlist_count,playlist_id,playlist_title})j",
        "--progress-template", "download:" + ProgressPrefix + "%(progress.downloaded_bytes)s %(progress.total_bytes)s %(progress.total_bytes_estimate)s %(progress.speed)s",
        "--print", "after_move:" + FilePrefix + "%(.{filepath,extractor_key,id,title,artist,creator,channel,uploader,upload_date,release_date,playlist_index,playlist_count,playlist_title,webpage_url_domain})j"
    ];

    /// <summary>The bytes downloaded so far, of every format.</summary>
    public long Transferred
    {
        get
        {
            lock (_lock)
            {
                return _doneBefore + _downloaded;
            }
        }
    }

    /// <summary>
    /// The size of every video this run downloads, as yt-dlp knows or guesses them, or <c>null</c>: until each of a
    /// playlist's videos has started or failed, as yt-dlp says a video's size only then.
    /// </summary>
    public long? Total
    {
        get
        {
            lock (_lock)
            {
                if (_videos.Count == 0 || before + _videos.Count + _errors.Count < _count || _videos.Any(video => video.Size == null))
                {
                    return null;
                }
                var total = _videos.Sum(video => video.Size!.Value);
                return total >= _doneBefore + _downloaded ? total : null;
            }
        }
    }

    /// <summary>The videos started so far, in order, each with its id (<see cref="YtDlpFile.Id"/>), its title, its size, and the bytes of it downloaded.</summary>
    public IReadOnlyList<(string? Id, string? Title, long? Size, long Transferred)> Videos
    {
        get
        {
            lock (_lock)
            {
                var transferred = _doneBefore + _downloaded;
                return [.. _videos.Select((video, i) => (video.Id, video.Title, video.Size, (i + 1 < _videos.Count ? _videos[i + 1].Start : transferred) - video.Start))];
            }
        }
    }

    /// <summary>Whether it downloads a playlist, as far as it said.</summary>
    public bool IsPlaylist
    {
        get
        {
            lock (_lock)
            {
                return _count > 0 || _videos.Count > 1;
            }
        }
    }

    /// <summary>How many videos it was asked for of a playlist, earlier runs' included, or 0 for a video in none.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _count;
            }
        }
    }

    /// <summary>How fast it downloads now, in bytes per second.</summary>
    public double Rate
    {
        get
        {
            lock (_lock)
            {
                return _rate;
            }
        }
    }

    /// <summary>The title of the video being downloaded, once yt-dlp said it.</summary>
    public string? Title
    {
        get
        {
            lock (_lock)
            {
                return _videos.Count > 0 ? _videos[^1].Title : null;
            }
        }
    }

    /// <summary>The files yt-dlp ended with so far, one for each video.</summary>
    public IReadOnlyList<YtDlpFile> Files
    {
        get
        {
            lock (_lock)
            {
                return [.. _files];
            }
        }
    }

    /// <summary>What yt-dlp asked last, and waits for the answer to before it goes on, if it asked anything.</summary>
    public YtDlpQuestion? Question
    {
        get
        {
            lock (_lock)
            {
                return _question;
            }
        }
    }

    /// <summary>Leaves out the video started last, which is passed over, as there's no room for it: it isn't among what's to come.</summary>
    public void PassOver()
    {
        lock (_lock)
        {
            if (_videos.Count > 0)
            {
                _videos.RemoveAt(_videos.Count - 1);
            }
        }
    }

    /// <summary>
    /// Whether yt-dlp said the link names a playlist besides a video in it, which it does when it's run with <c>-v</c>,
    /// whichever of them it was told to take.
    /// </summary>
    public bool InPlaylist
    {
        get
        {
            lock (_lock)
            {
                return _inPlaylist;
            }
        }
    }

    /// <summary>The errors yt-dlp wrote, without their <c>ERROR:</c>: one, or one for each of a playlist's videos it couldn't get.</summary>
    public IReadOnlyList<string> Errors
    {
        get
        {
            lock (_lock)
            {
                return [.. _errors];
            }
        }
    }

    /// <summary>Takes in a line of yt-dlp's output.</summary>
    /// <returns>Whether it said something new</returns>
    public bool Take(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        lock (_lock)
        {
            if (line.StartsWith(ProgressPrefix, StringComparison.Ordinal))
            {
                var parts = line[ProgressPrefix.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 4 || NumberOf(parts[0]) is not { } downloaded)
                {
                    return false;
                }
                var total = NumberOf(parts[1]) ?? NumberOf(parts[2]);
                // A format after another starts again from nothing, or with another length
                if (downloaded < _downloaded || (total != null && _partTotal != null && total != _partTotal && _downloaded >= _partTotal))
                {
                    _doneBefore += Math.Max(_partTotal ?? 0, _downloaded);
                    _downloaded = 0;
                }
                _downloaded = downloaded;
                _partTotal = total;
                _rate = double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var rate) && rate > 0 ? rate : 0;
                return true;
            }
            if (line.StartsWith(VideoPrefix, StringComparison.Ordinal))
            {
                if (Read(line[VideoPrefix.Length..]) is not { } video)
                {
                    return false;
                }
                // Those asked for, where only some of a playlist's are
                _counts[$"{TextOf(video, "playlist_id")} {TextOf(video, "playlist_title")}"] = (int)Math.Min(NumberOf(video, "n_entries") ?? NumberOf(video, "playlist_count") ?? 0, 1_000_000);
                _count = _counts.Values.Sum();
                _videos.Add((IdOf(video), TextOf(video, "title")?.Trim() is { Length: > 0 } title ? title : null,
                    part ? null : NumberOf(video, "filesize") ?? NumberOf(video, "filesize_approx"), _doneBefore + _downloaded));
                return true;
            }
            if (line.StartsWith(FilePrefix, StringComparison.Ordinal))
            {
                if (Read(line[FilePrefix.Length..]) is not { } file || TextOf(file, "filepath") is not { } path)
                {
                    return false;
                }
                _files.Add(new YtDlpFile(path, IdOf(file)) { Video = VideoOf(file) });
                _rate = 0;
                return true;
            }
            if (line.StartsWith(RoomPrefix, StringComparison.Ordinal))
            {
                if (Read(line[RoomPrefix.Length..]) is not { } question || NumberOf(question, "answer") is not { } answer)
                {
                    return false;
                }
                _question = new YtDlpQuestion(answer, NumberOf(question, "needs"));
                _rate = 0;
                return true;
            }
            return false;
        }
    }

    /// <summary>Takes in a line of yt-dlp's errors, keeping each error, and whether the link is in a playlist.</summary>
    public void TakeError(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (WrongOption().Match(line) is { Success: true } wrong)
        {
            // Said of an option's value, before it does anything
            lock (_lock)
            {
                _errors.Add(wrong.Groups[1].Value.Trim());
            }
        }
        else if (line.StartsWith("ERROR:", StringComparison.Ordinal))
        {
            lock (_lock)
            {
                _errors.Add(line["ERROR:".Length..].Trim());
            }
        }
        // "Downloading just the video … because of --no-playlist", or "Downloading playlist … - add --no-playlist to
        // download just the video …"; the arguments it repeats aren't it saying so
        else if (!line.StartsWith("[debug]", StringComparison.Ordinal) && line.Contains("--no-playlist", StringComparison.Ordinal))
        {
            lock (_lock)
            {
                _inPlaylist = true;
            }
        }
    }

    /// <summary>
    /// What went wrong, from yt-dlp's last error, or one that says it was asked too much, as the kind of error Naqel knows: an address no extractor takes, a video
    /// that's gone or needs signing in, too many requests, which are tried again after a while, or the network.
    /// </summary>
    /// <param name="exitCode">How yt-dlp exited</param>
    public TransferException Failure(int exitCode)
    {
        var errors = Errors;
        // Once a site says that, a playlist's other videos fail with whatever it says next
        var error = errors.FirstOrDefault(IsRateLimit) ?? (errors is [.., var last] ? last : null);
        var message = error == null ? null : WithoutHints(error);
        message ??= $"yt-dlp failed (it exited with {exitCode.ToString(CultureInfo.InvariantCulture)})";
        var (kind, transient) = error switch
        {
            null => (TransferErrorKind.Unknown, false),
            _ when Has("Unsupported URL") => (TransferErrorKind.Unsupported, false),
            _ when IsRateLimit(error) => (TransferErrorKind.RateLimited, true),
            _ when SignInWords.Any(Has) => (TransferErrorKind.Unauthorized, false),
            _ when Has("unavailable") || Has("HTTP Error 404") || Has("does not exist") || Has("removed") => (TransferErrorKind.NotFound, false),
            _ when Has("timed out") => (TransferErrorKind.Timeout, true),
            _ when Has("Unable to download") || Has("Connection") || Has("network") || Has("HTTP Error 5")
                // Which downloads a part of a video, and says no more
                || Has("ffmpeg exited with code") => (TransferErrorKind.Network, true),
            _ => (TransferErrorKind.Protocol, false)
        };
        // Sites say no time, or up to an hour; asking on makes it longer
        return new TransferException(message, kind, isTransient: transient, side: TransferSide.Source, retryDelay: kind == TransferErrorKind.RateLimited ? RateLimitDelay : null);

        bool Has(string text) => error.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    // What yt-dlp says to do on its command line, which is always last, isn't for the user of Naqel
    private static string WithoutHints(string error)
    {
        var hint = OptionHints.Select(text => error.IndexOf(text, StringComparison.Ordinal)).Where(at => at > 0).DefaultIfEmpty(error.Length).Min();
        var said = error[..hint].TrimEnd(' ', '.', ';');
        return hint == error.Length ? error : said + ".";
    }

    private static bool IsRateLimit(string error) =>
        RateLimitWords.Any(text => error.Contains(text, StringComparison.OrdinalIgnoreCase));

    // The program's name, as its file is called
    [GeneratedRegex(@"^\S*yt-dlp\S*: error: (.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex WrongOption();

    private static JsonElement? Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // What a file's name can have of its video (VideoName)
    private static Dictionary<string, string> VideoOf(JsonElement file)
    {
        var date = TextOf(file, "upload_date") ?? TextOf(file, "release_date");
        // As many digits as the playlist's last has, so they're in order
        var digits = Math.Max(2, (NumberOf(file, "playlist_count") ?? 0).ToString(CultureInfo.InvariantCulture).Length);
        return new (string Name, string? Value)[]
        {
            ("title", TextOf(file, "title")),
            ("artist", TextOf(file, "artist") ?? TextOf(file, "creator") ?? TextOf(file, "channel") ?? TextOf(file, "uploader")),
            ("channel", TextOf(file, "channel") ?? TextOf(file, "uploader") ?? TextOf(file, "creator")),
            ("date", DateOnly.TryParseExact(date, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null),
            ("number", NumberOf(file, "playlist_index")?.ToString("D" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)),
            ("playlist", TextOf(file, "playlist_title")),
            ("site", TextOf(file, "webpage_url_domain")),
            ("id", TextOf(file, "id"))
        }.Where(each => !string.IsNullOrWhiteSpace(each.Value)).ToDictionary(each => each.Name, each => each.Value!, StringComparer.Ordinal);
    }

    // As yt-dlp's archive of what it downloaded names a video
    private static string? IdOf(JsonElement video) =>
        TextOf(video, "extractor_key") is { Length: > 0 } extractor && TextOf(video, "id") is { Length: > 0 } id ? $"{extractor.ToLowerInvariant()} {id}" : null;

    private static string? TextOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? NumberOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && number >= 0 ? (long)number : null;

    private static long? NumberOf(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number >= 0 && !double.IsInfinity(number)
            ? (long)number
            : null;
}

/// <summary>
/// Whether there's room for a video, which yt-dlp asks before it downloads it.
/// </summary>
/// <param name="Answer">The number of the answer, by which its file is named</param>
/// <param name="Needs">How many bytes it needs at most, or <c>null</c> where nothing says it</param>
public sealed record YtDlpQuestion(long Answer, long? Needs);

/// <summary>
/// A file yt-dlp ended with.
/// </summary>
/// <param name="Path">Where it is</param>
/// <param name="Id">The id of the video it's of, as yt-dlp's archive of what it downloaded has it, such as
/// <c>youtube jNQXAC9IVRw</c>; <c>null</c> where it has none</param>
public sealed record YtDlpFile(string Path, string? Id)
{
    /// <summary>What yt-dlp says of the video that a file's name can have (<see cref="VideoName"/>), by its names there, and the
    /// title of its playlist, for the folder it goes to.</summary>
    public IReadOnlyDictionary<string, string> Video { get; init; } = new Dictionary<string, string>();
}
