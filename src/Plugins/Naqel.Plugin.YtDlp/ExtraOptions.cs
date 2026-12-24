using System.Text;
using System.Text.RegularExpressions;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// yt-dlp's own options as the user typed them, for what has no field: those it's run with, and those left out, as they
/// could run programs, reach files elsewhere, or undo what Naqel does itself.
/// </summary>
/// <remarks>
/// Only an option listed here by its full name is taken, with as many values as yt-dlp takes for it: yt-dlp also takes the
/// start of a name, so a list of those refused would let <c>--netrc-c</c> pass for <c>--netrc-cmd</c>, and a new yt-dlp can
/// bring others. Everything else, a link among them, is left out, never handed on.
/// </remarks>
public sealed partial class ExtraOptions
{
    /// <summary>Why an option is left out.</summary>
    public enum Reason
    {
        /// <summary>It runs programs, or code from elsewhere.</summary>
        Runs,

        /// <summary>It reads or writes files other than the video's.</summary>
        Files,

        /// <summary>It signs in, which is what accounts are for.</summary>
        SignsIn,

        /// <summary>It lets others read or change what's sent, the user's sign-ins among it.</summary>
        Unsafe,

        /// <summary>Naqel does it itself, or needs yt-dlp to do otherwise.</summary>
        Own,

        /// <summary>It isn't an option of yt-dlp's that Naqel knows, or it lacks a value.</summary>
        Unknown
    }

    // For reading a link at all, also as it's looked at
    private static readonly HashSet<string> Connecting = Names("""
        --proxy --socket-timeout --source-address --impersonate --force-ipv4 --force-ipv6 --geo-verification-proxy --xff
        --legacy-server-connect --user-agent --referer --add-headers --sleep-requests --extractor-retries --extractor-args
        --use-extractors --video-password --age-limit
        """);

    // For the download, and what becomes of it
    private static readonly HashSet<string> Downloading = Names("""
        --ignore-errors --no-abort-on-error --abort-on-error --live-from-start --no-live-from-start --wait-for-video --no-wait-for-video
        --mark-watched --no-mark-watched --preset-alias
        --min-filesize --max-filesize --date --datebefore --dateafter --match-filters --no-match-filters --break-match-filters
        --no-break-match-filters --max-downloads --skip-playlist-after-errors --playlist-random --playlist-reverse --lazy-playlist
        --no-lazy-playlist
        --throttled-rate --retries --file-access-retries --fragment-retries --retry-sleep --skip-unavailable-fragments
        --abort-on-unavailable-fragments --buffer-size --resize-buffer --no-resize-buffer --http-chunk-size --hls-use-mpegts
        --no-hls-use-mpegts --allow-dynamic-mpd --ignore-dynamic-mpd --hls-split-discontinuity --no-hls-split-discontinuity
        --sleep-interval --max-sleep-interval --sleep-subtitles
        --mtime --no-mtime --write-description --no-write-description --write-info-json --no-write-info-json --write-comments
        --no-write-comments --write-thumbnail --no-write-thumbnail --write-all-thumbnails --write-link --write-url-link
        --write-webloc-link --write-desktop-link
        --format --format-sort --format-sort-reset --format-sort-force --no-format-sort-force --video-multistreams
        --no-video-multistreams --audio-multistreams --no-audio-multistreams --prefer-free-formats --no-prefer-free-formats
        --check-formats --check-all-formats --no-check-formats --merge-output-format
        --write-subs --no-write-subs --write-auto-subs --no-write-auto-subs --all-subs --sub-format --sub-langs
        --extract-audio --audio-format --audio-quality --remux-video --recode-video --keep-video --no-keep-video --embed-subs
        --no-embed-subs --embed-thumbnail --no-embed-thumbnail --embed-metadata --no-embed-metadata --embed-chapters
        --no-embed-chapters --embed-info-json --no-embed-info-json --parse-metadata --replace-in-metadata --xattrs --fixup
        --convert-subs --convert-thumbnails --split-chapters --no-split-chapters --remove-chapters --no-remove-chapters
        --force-keyframes-at-cuts --no-force-keyframes-at-cuts
        --sponsorblock-mark --sponsorblock-remove --sponsorblock-chapter-title --no-sponsorblock --sponsorblock-api
        """);

    private static readonly Dictionary<Reason, HashSet<string>> Refused = new()
    {
        [Reason.Runs] = Names("""
            --exec --no-exec --exec-before-download --no-exec-before-download --downloader --downloader-args --postprocessor-args
            --use-postprocessor --js-runtimes --no-js-runtimes --remote-components --no-remote-components --plugin-dirs
            --no-plugin-dirs --ffmpeg-location --netrc-cmd --alias --compat-options --update --no-update --update-to
            """),
        [Reason.Files] = Names("""
            --config-locations --no-config-locations --ignore-config --batch-file --no-batch-file --load-info-json --print-to-file
            --enable-file-urls --cache-dir --no-cache-dir --rm-cache-dir --write-pages --load-pages --dump-pages --output --paths
            --no-clean-info-json --download-archive --no-download-archive --force-write-archive
            """),
        [Reason.SignsIn] = Names("""
            --username --password --twofactor --netrc --netrc-location --cookies --no-cookies --cookies-from-browser
            --no-cookies-from-browser --ap-mso --ap-username --ap-password --ap-list-mso --client-certificate --client-certificate-key
            --client-certificate-password
            """),
        [Reason.Unsafe] = Names("--no-check-certificates --prefer-insecure")
    };

    // Every option yt-dlp has, by each of its names: the first of them, and how many values it takes
    private static readonly Dictionary<string, (string Name, int Values)> Known = Load();

    private ExtraOptions(IReadOnlyList<string> arguments, IReadOnlyList<string> connection, IReadOnlyList<(string Option, Reason Why)> leftOut)
    {
        Arguments = arguments;
        Connection = connection;
        LeftOut = leftOut;
    }

    /// <summary>None.</summary>
    public static ExtraOptions None { get; } = new([], [], []);

    /// <summary>The options taken, as yt-dlp's arguments, by their full names.</summary>
    public IReadOnlyList<string> Arguments { get; }

    /// <summary>Those of them that say how to reach a site, which a look at a link needs too.</summary>
    public IReadOnlyList<string> Connection { get; }

    /// <summary>The options left out, as they were typed, each once, and why.</summary>
    public IReadOnlyList<(string Option, Reason Why)> LeftOut { get; }

    /// <summary>
    /// The options in a text, as on a command line, with quotes around a value with spaces in it, over any number of lines:
    /// an option's values are on its own, unless that ends in a backslash. A line's rest after a <c>#</c> of its own is a
    /// comment.
    /// </summary>
    public static ExtraOptions Parse(string? text)
    {
        List<string> arguments = [], connection = [];
        List<(string, Reason)> leftOut = [];
        var words = new Queue<string>();
        foreach (var line in LineEnd().Replace(text ?? "", " ").Split('\n'))
        {
            words = new Queue<string>(WordsOf(line));
            while (words.TryDequeue(out var word))
            {
                TakeWord(word);
            }
        }
        return arguments.Count + leftOut.Count == 0 ? None : new ExtraOptions(arguments, connection, leftOut);

        void TakeWord(string word)
        {
            if (word.StartsWith("--", StringComparison.Ordinal) && word.Length > 2)
            {
                var at = word.IndexOf('=', StringComparison.Ordinal);
                Take(at < 0 ? word : word[..at], at < 0 ? null : word[(at + 1)..]);
            }
            else if (word.StartsWith('-') && word.Length > 1)
            {
                // Several at once, -xk, or one with its value, -fbest
                for (var i = 1; i < word.Length; i++)
                {
                    var name = "-" + word[i];
                    var takes = Known.GetValueOrDefault(name).Values > 0;
                    Take(name, takes && i + 1 < word.Length ? word[(i + 1)..] : null);
                    if (takes || !Known.ContainsKey(name))
                    {
                        break;
                    }
                }
            }
            else if (!word.Equals("yt-dlp", StringComparison.OrdinalIgnoreCase))
            {
                // A link, or a value too many: it would be downloaded too
                LeaveOut(word, Reason.Unknown);
            }
        }

        void Take(string typed, string? attached)
        {
            if (!Known.TryGetValue(typed, out var option))
            {
                LeaveOut(typed, Reason.Unknown);
                // What follows is its value, more likely than not
                if (attached == null && words.TryPeek(out var next) && !next.StartsWith('-'))
                {
                    words.Dequeue();
                }
                return;
            }
            List<string> values = attached == null ? [] : [attached];
            while (values.Count < option.Values && words.TryDequeue(out var value))
            {
                values.Add(value);
            }
            var connects = Connecting.Contains(option.Name);
            if (!connects && !Downloading.Contains(option.Name))
            {
                LeaveOut(typed, Refused.Where(refused => refused.Value.Contains(option.Name)).Select(refused => refused.Key).DefaultIfEmpty(Reason.Own).First());
            }
            else if (values.Count != option.Values)
            {
                LeaveOut(typed, Reason.Unknown);
            }
            else
            {
                // One value in the same word, so it's never taken for an option itself
                List<string> taken = option.Values == 1 ? [$"{option.Name}={values[0]}"] : [option.Name, .. values];
                arguments.AddRange(taken);
                if (connects)
                {
                    connection.AddRange(taken);
                }
            }
        }

        void LeaveOut(string typed, Reason why)
        {
            if (!leftOut.Contains((typed, why)))
            {
                leftOut.Add((typed, why));
            }
        }
    }

    /// <summary>Whether one of the options taken is <paramref name="name"/>.</summary>
    public bool Has(string name) => Arguments.Any(argument => argument == name || argument.StartsWith(name + "=", StringComparison.Ordinal));

    /// <summary>
    /// What's left out and why, in Naqel's language, a sentence for each reason; empty where nothing is.
    /// </summary>
    public string Explain(IPluginLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return string.Join(' ', LeftOut.GroupBy(each => each.Why).Select(group =>
        {
            var (key, english) = group.Key switch
            {
                Reason.Runs => ("leftOut.runs", "{options}: can run other programs."),
                Reason.Files => ("leftOut.files", "{options}: reaches other files."),
                Reason.SignsIn => ("leftOut.signsIn", "{options}: signs in, for which there is Accounts."),
                Reason.Unsafe => ("leftOut.unsafe", "{options}: would let others read what is sent."),
                Reason.Own => ("leftOut.own", "{options}: Naqel does this itself."),
                _ => ("leftOut.unknown", "{options}: not an option Naqel knows, or without its value.")
            };
            return localizer.Format(key, english, new Dictionary<string, object?> { ["options"] = string.Join(", ", group.Select(each => each.Option)) });
        }));
    }

    // Words as a shell has them: a backslash before a quote, a space or another backslash keeps it, but is otherwise itself,
    // as in a pattern or a path
    private static IEnumerable<string> WordsOf(string line)
    {
        var word = new StringBuilder();
        var started = false;
        char? quote = null;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            var next = i + 1 < line.Length ? line[i + 1] : '\0';
            if (c == '#' && quote == null && !started)
            {
                break;
            }
            if (c == '\\' && quote != '\'' && (next is '\\' or '"' || quote == null && (next == '\'' || char.IsWhiteSpace(next))))
            {
                word.Append(next);
                started = true;
                i++;
            }
            else if (c == quote)
            {
                quote = null;
            }
            else if (quote == null && (c is '"' or '\''))
            {
                quote = c;
                started = true;
            }
            else if (quote != null || !char.IsWhiteSpace(c))
            {
                word.Append(c);
                started = true;
            }
            else if (started)
            {
                yield return word.ToString();
                word.Clear();
                started = false;
            }
        }
        if (started)
        {
            yield return word.ToString();
        }
    }

    [GeneratedRegex(@"\\\r?\n")]
    private static partial Regex LineEnd();

    private static HashSet<string> Names(string names) => [.. names.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];

    // Sites/options.txt: an option's names, its first long one first, and how many values it takes
    private static Dictionary<string, (string Name, int Values)> Load()
    {
        using var stream = typeof(ExtraOptions).Assembly.GetManifestResourceStream("options.txt")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' '))
            .SelectMany(parts => parts[..^1].Select(name => (name, option: (parts[0], int.Parse(parts[^1], System.Globalization.CultureInfo.InvariantCulture)))))
            .ToDictionary(each => each.name, each => each.option, StringComparer.Ordinal);
    }

    /// <summary>The names this class lists that yt-dlp doesn't have, for the tests.</summary>
    internal static IEnumerable<string> Unlisted => Connecting.Concat(Downloading).Concat(Refused.Values.SelectMany(names => names)).Where(name => !Known.TryGetValue(name, out var option) || option.Name != name);
}
