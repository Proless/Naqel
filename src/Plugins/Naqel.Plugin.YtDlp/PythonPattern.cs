using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// yt-dlp's patterns of links, Python regular expressions, as .NET's. The two are written nearly the same, but .NET names
/// groups another way, takes <c>{,3}</c> literally, refuses some escapes, and reads patterns spread over lines with
/// comments (Python's verbose ones) differently, so those are written without what's between.
/// </summary>
internal static partial class PythonPattern
{
    // A link is short, so a pattern that takes longer than this has gone astray
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// <paramref name="pattern"/> as one that matches from a link's start, as yt-dlp's do.
    /// </summary>
    /// <exception cref="ArgumentException">It isn't one .NET can read</exception>
    public static Regex ToRegex(string pattern) => new($@"\A(?:{Translate(pattern)})", RegexOptions.CultureInvariant, Timeout);

    /// <summary>
    /// <paramref name="pattern"/> as .NET writes it, with nothing in it that's only there to be read.
    /// </summary>
    /// <exception cref="ArgumentException">A class or a group in it has no end</exception>
    public static string Translate(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var translated = new StringBuilder(pattern.Length);
        // Whether each group around the place read is verbose; the outermost is the pattern itself
        var verbose = new Stack<bool>([false]);
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            switch (c)
            {
                case '\\' when i + 1 < pattern.Length:
                    translated.Append(Escaped(pattern[++i]));
                    break;
                case '[':
                    i = CopyClass(pattern, i, translated);
                    break;
                case '(':
                    i = OpenGroup(pattern, i, translated, verbose);
                    break;
                case ')':
                    if (verbose.Count > 1)
                    {
                        verbose.Pop();
                    }
                    translated.Append(c);
                    break;
                case '{' when i + 1 < pattern.Length && pattern[i + 1] == ',':
                    translated.Append("{0");
                    break;
                case '#' when verbose.Peek():
                    i = pattern.IndexOf('\n', i) is >= 0 and var end ? end : pattern.Length;
                    break;
                default:
                    if (!verbose.Peek() || !char.IsWhiteSpace(c))
                    {
                        translated.Append(c);
                    }
                    break;
            }
        }
        return translated.ToString();
    }

    // Python takes an escape of anything that has no meaning as itself; .NET refuses some
    private static string Escaped(char c) => c switch
    {
        'Z' => @"\z",
        '_' => "_",
        _ when c > 127 => c.ToString(),
        _ => string.Create(CultureInfo.InvariantCulture, $@"\{c}")
    };

    // A class such as [^/?#], as it is, in a verbose pattern too; a [ in it is only a [, which .NET can take for more
    private static int CopyClass(string pattern, int start, StringBuilder translated)
    {
        var i = start + 1;
        translated.Append('[');
        if (i < pattern.Length && pattern[i] == '^')
        {
            translated.Append('^');
            i++;
        }
        if (i < pattern.Length && pattern[i] == ']')
        {
            translated.Append(@"\]");
            i++;
        }
        for (; i < pattern.Length && pattern[i] != ']'; i++)
        {
            translated.Append(pattern[i] switch
            {
                '\\' when i + 1 < pattern.Length => Escaped(pattern[++i]),
                '[' => @"\[",
                var c => c.ToString()
            });
        }
        if (i >= pattern.Length)
        {
            throw new ArgumentException($"A class in the pattern has no end: {pattern[start..]}", nameof(pattern));
        }
        translated.Append(']');
        return i;
    }

    // What starts with a parenthesis: a group, plain, named or with flags of its own, a comment, or flags for what follows.
    // Answers the last place read.
    private static int OpenGroup(string pattern, int start, StringBuilder translated, Stack<bool> verbose)
    {
        var rest = pattern.AsSpan(start);
        if (Flags().Match(pattern, start, pattern.Length - start) is { Success: true } flags && flags.Index == start)
        {
            var (on, off) = (flags.Groups["on"].Value, flags.Groups["off"].Value);
            var isVerbose = on.Contains('x', StringComparison.Ordinal) || verbose.Peek() && !off.Contains('x', StringComparison.Ordinal);
            // .NET has these of Python's; the others say how to read letters, as .NET reads them already
            var (keepOn, keepOff) = (Known(on), Known(off));
            var written = keepOn + (keepOff.Length > 0 ? "-" + keepOff : "");
            if (flags.Groups["end"].Value == ")")
            {
                verbose.Pop();
                verbose.Push(isVerbose);
                translated.Append(written.Length > 0 ? $"(?{written})" : "");
            }
            else
            {
                verbose.Push(isVerbose);
                translated.Append(CultureInfo.InvariantCulture, $"(?{written}:");
            }
            return start + flags.Length - 1;
        }
        if (rest.StartsWith("(?#"))
        {
            return End(pattern, start);
        }
        if (rest.StartsWith("(?P="))
        {
            var end = End(pattern, start);
            translated.Append(CultureInfo.InvariantCulture, $@"\k<{pattern[(start + 4)..end]}>");
            return end;
        }
        verbose.Push(verbose.Peek());
        if (rest.StartsWith("(?P<"))
        {
            translated.Append("(?<");
            return start + 3;
        }
        if (rest.StartsWith("(?("))
        {
            // Whether a group matched, by its name or number
            var end = End(pattern, start);
            translated.Append(pattern, start, end - start + 1);
            return end;
        }
        translated.Append('(');
        return start;
    }

    private static int End(string pattern, int start) =>
        pattern.IndexOf(')', start) is >= 0 and var end ? end : throw new ArgumentException($"A group in the pattern has no end: {pattern[start..]}", nameof(pattern));

    private static string Known(string flags) => string.Concat(flags.Where(flag => flag is 'i' or 'm' or 's'));

    [GeneratedRegex(@"\(\?(?=[a-zA-Z-]+[:)])(?<on>[aiLmsux]*)(?:-(?<off>[imsx]+))?(?<end>[:)])")]
    private static partial Regex Flags();
}
