using System.Globalization;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// What yt-dlp says while it downloads, through the lines Naqel asks it to print: the video's size and title, the
/// progress of each of its formats (a video can be a picture and a sound downloaded one after the other), and the file it
/// ended with; and the errors it writes.
/// </summary>
public sealed class YtDlpOutput
{
    /// <summary>The start of the line with the video's size and title.</summary>
    public const string VideoPrefix = "[naqel-video] ";

    /// <summary>The start of a progress line.</summary>
    public const string ProgressPrefix = "[naqel-progress] ";

    /// <summary>The start of the line with the file yt-dlp ended with.</summary>
    public const string FilePrefix = "[naqel-file] ";

    private readonly Lock _lock = new();
    private long _doneBefore;
    private long _downloaded;
    private long? _partTotal;
    private long? _size;
    private double _rate;
    private string? _title;
    private string? _file;
    private string? _error;

    /// <summary>yt-dlp's arguments that print these lines, the progress twice a second at most.</summary>
    public static IReadOnlyList<string> Arguments { get; } =
    [
        "--newline", "--progress", "--progress-delta", "0.5", "--no-simulate",
        "--print", "video:" + VideoPrefix + "%(filesize,filesize_approx)s %(title)s",
        "--progress-template", "download:" + ProgressPrefix + "%(progress.downloaded_bytes)s %(progress.total_bytes)s %(progress.total_bytes_estimate)s %(progress.speed)s",
        "--print", "after_move:" + FilePrefix + "%(filepath)s"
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

    /// <summary>The video's size, as yt-dlp knows or guesses it, or <c>null</c>.</summary>
    public long? Total
    {
        get
        {
            lock (_lock)
            {
                return _size is { } size && size >= _doneBefore + _downloaded ? size : null;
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

    /// <summary>The video's title, once yt-dlp said it.</summary>
    public string? Title
    {
        get
        {
            lock (_lock)
            {
                return _title;
            }
        }
    }

    /// <summary>The file yt-dlp ended with, once it's done.</summary>
    public string? File
    {
        get
        {
            lock (_lock)
            {
                return _file;
            }
        }
    }

    /// <summary>The last error yt-dlp wrote, without its <c>ERROR:</c>.</summary>
    public string? Error
    {
        get
        {
            lock (_lock)
            {
                return _error;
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
                var rest = line[VideoPrefix.Length..];
                var space = rest.IndexOf(' ', StringComparison.Ordinal);
                _size = NumberOf(space < 0 ? rest : rest[..space]);
                _title = space < 0 ? null : rest[(space + 1)..].Trim() is { Length: > 0 } title ? title : null;
                return true;
            }
            if (line.StartsWith(FilePrefix, StringComparison.Ordinal))
            {
                _file = line[FilePrefix.Length..].Trim();
                _rate = 0;
                return true;
            }
            return false;
        }
    }

    /// <summary>Takes in a line of yt-dlp's errors, keeping the last error.</summary>
    public void TakeError(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.StartsWith("ERROR:", StringComparison.Ordinal))
        {
            lock (_lock)
            {
                _error = line["ERROR:".Length..].Trim();
            }
        }
    }

    /// <summary>
    /// What went wrong, from yt-dlp's error, as the kind of error Naqel knows: an address no extractor takes, a video
    /// that's gone or needs signing in, too many requests, or the network.
    /// </summary>
    /// <param name="exitCode">How yt-dlp exited</param>
    public TransferException Failure(int exitCode)
    {
        var error = Error;
        var message = error ?? $"yt-dlp failed (it exited with {exitCode.ToString(CultureInfo.InvariantCulture)})";
        var (kind, transient) = error switch
        {
            null => (TransferErrorKind.Unknown, false),
            _ when Has("Unsupported URL") => (TransferErrorKind.Unsupported, false),
            _ when Has("HTTP Error 429") || Has("rate-limit") || Has("rate limit") => (TransferErrorKind.RateLimited, true),
            _ when Has("Sign in") || Has("login") || Has("log in") || Has("private") || Has("members-only") => (TransferErrorKind.Unauthorized, false),
            _ when Has("unavailable") || Has("HTTP Error 404") || Has("does not exist") || Has("removed") => (TransferErrorKind.NotFound, false),
            _ when Has("timed out") => (TransferErrorKind.Timeout, true),
            _ when Has("Unable to download") || Has("Connection") || Has("network") || Has("HTTP Error 5") => (TransferErrorKind.Network, true),
            _ => (TransferErrorKind.Protocol, false)
        };
        return new TransferException(message, kind, isTransient: transient, side: TransferSide.Source);

        bool Has(string text) => error.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    private static long? NumberOf(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number >= 0 && !double.IsInfinity(number)
            ? (long)number
            : null;
}
