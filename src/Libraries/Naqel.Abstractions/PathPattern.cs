using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Naqel;

/// <summary>
/// A path the user writes with what's known of a thing in it, such as <c>films/{channel}/{title}</c>: a name in braces
/// stands for what's known by it, and <c>/</c> parts folders, as in a <see cref="RelativePath"/>.
/// </summary>
/// <remarks>
/// What's put in may come from anywhere, such as a video's title, so it never makes a folder or leads out of one: each
/// segment becomes a name every system takes. A segment none of whose names is known is left out.
/// </remarks>
public static class PathPattern
{
    // What a disk takes in a name, less an extension and a number for a second one
    private const int LongestName = 220;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    // What's left between two names, where one of them isn't known
    private static readonly char[] Separators = [' ', '-', '–', '_', '.', ',', '·', '|'];

    // What Windows allows in no name, so it's the same wherever the file goes later
    private static readonly HashSet<char> Refused = [.. "\"<>|:*?/\\"];

    private static readonly Regex Names = new(@"\{([^{}]*)\}", RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex NothingInBrackets = new(@"\(\s*\)|\[\s*\]", RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex Device = new(@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(\..*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    /// <summary>
    /// The names in braces in <paramref name="pattern"/>, in order, without their braces.
    /// </summary>
    public static IReadOnlyList<string> NamesIn(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        return [.. Names.Matches(pattern).Cast<Match>().Select(name => name.Groups[1].Value)];
    }

    /// <summary>
    /// The path <paramref name="pattern"/> is with what's known in it, empty where none of its segments is left.
    /// </summary>
    /// <param name="pattern">The path, in the form <see cref="RelativePath"/> describes, with names in braces</param>
    /// <param name="value">What's known by a name, or <c>null</c></param>
    public static string Fill(string pattern, Func<string, string?> value)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(value);
        return string.Join("/", pattern.Split('/').Select(segment => FillSegment(segment, value)).Where(segment => segment != null));
    }

    /// <summary>
    /// One segment of a pattern with what's known in it, as a name every system takes; <c>null</c> where nothing is left of
    /// it. With a name that isn't known goes the separator or the brackets around it.
    /// </summary>
    /// <param name="segment">The segment, with names in braces</param>
    /// <param name="value">What's known by a name, or <c>null</c></param>
    public static string? FillSegment(string segment, Func<string, string?> value)
    {
        ArgumentNullException.ThrowIfNull(segment);
        ArgumentNullException.ThrowIfNull(value);
        var missing = false;
        var filled = Names.Replace(segment, name =>
        {
            var known = value(name.Groups[1].Value);
            missing |= string.IsNullOrWhiteSpace(known);
            return known?.Trim() ?? "";
        });
        return SafeName(missing ? NothingInBrackets.Replace(filled, "").Trim(Separators) : filled);
    }

    /// <summary>
    /// <paramref name="name"/> as a name every system takes for a file or folder: without what one of them refuses, a
    /// device's name Windows has, a dot that hides it or that Windows drops, or more than a disk takes; its slashes aren't
    /// folders. <c>null</c> where nothing of it is left.
    /// </summary>
    public static string? SafeName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var safe = new string([.. name.Select(c => char.IsControl(c) || Refused.Contains(c) ? '_' : c)]).Trim().TrimStart('.');
        while (Encoding.UTF8.GetByteCount(safe) > LongestName)
        {
            // Not in the middle of a character of two
            safe = safe.Substring(0, safe.Length - (safe.Length > 1 && char.IsSurrogatePair(safe, safe.Length - 2) ? 2 : 1));
        }
        safe = safe.Trim().TrimEnd('.', ' ');
        return safe.Length == 0 ? null : Device.IsMatch(safe) ? "_" + safe : safe;
    }
}
