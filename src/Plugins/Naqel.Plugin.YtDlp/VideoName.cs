using System.Text;
using System.Text.RegularExpressions;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// A video's file name as a preset has it: text with <c>{title}</c>, <c>{artist}</c>, <c>{channel}</c>, <c>{date}</c>,
/// <c>{number}</c> (its place in the playlist), <c>{site}</c> and <c>{id}</c> in it, and a <c>/</c> for a folder.
/// </summary>
/// <remarks>
/// Naqel names the file as it saves it, from what yt-dlp says of the video, not yt-dlp, whose templates could name any place
/// on the disk; while it's downloaded it has its default name, which no two videos share.
/// </remarks>
public static partial class VideoName
{
    /// <summary>The name of a video without a preset's, which yt-dlp gives it: its title and its id.</summary>
    public const string Default = "{title} [{id}]";

    // What a disk takes in a name, less an extension and a number for a second one
    private const int LongestName = 220;

    // What's left between two of a video's, where one of them isn't known
    private static readonly char[] Separators = [' ', '-', '–', '_', '.', ',', '·', '|'];

    // What Windows allows in no name, so it's the same wherever the file goes later
    private static readonly HashSet<char> Refused = [.. "\"<>|:*?/\\"];

    private static readonly string[] Known = ["title", "artist", "channel", "date", "number", "site", "id"];

    /// <summary>
    /// Refuses a name with something in braces it doesn't know, one that has nothing of the video in its last part, so every
    /// video would have it, and one that leads out of the folder it's saved in.
    /// </summary>
    /// <exception cref="ArgumentException">It says, in Naqel's language, what's wrong</exception>
    public static void Check(string name, IPluginLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(localizer);
        if (Fields().Matches(name).Select(field => field.Groups[1].Value).FirstOrDefault(field => !Known.Contains(field)) is { } unknown)
        {
            throw new ArgumentException(localizer.Format("notInAName", "A file name can't have {field}", new Dictionary<string, object?> { ["field"] = $"{{{unknown}}}" }));
        }
        var parts = name.Split('/');
        if (name.Contains('\\') || parts.Any(part => part.Trim() is "" or "." or ".."))
        {
            throw new ArgumentException(localizer.Format("notAPath", "{name} isn't a name in the folder it's saved in", new Dictionary<string, object?> { ["name"] = name }));
        }
        if (!Fields().Matches(parts[^1]).Any(field => field.Groups[1].Value is "title" or "id" or "number"))
        {
            throw new ArgumentException(localizer.Format("sameName", "Every video would have the same name: add its title, number or id"));
        }
    }

    /// <summary>
    /// The path a video is saved at, within its transfer's folder, with <paramref name="extension"/>; or <c>null</c> for the
    /// default name, which yt-dlp's file has already.
    /// </summary>
    /// <param name="name">The name, as the preset has it</param>
    /// <param name="video">What yt-dlp says of the video, by the names in braces; one it doesn't know is <c>null</c></param>
    /// <param name="extension">The file's extension, with its dot</param>
    public static string? PathOf(string name, Func<string, string?> video, string extension)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(video);
        ArgumentNullException.ThrowIfNull(extension);
        if (name == Default)
        {
            return null;
        }
        List<string> parts = [.. name.Split('/').Select(part => Fill(part, video)).OfType<string>()];
        // A folder whose name isn't known is left out, but not the file
        if (Fill(name.Split('/')[^1], video) is null)
        {
            parts.Add(Safe(video("id") ?? "") ?? "video");
        }
        return string.Join('/', parts) + extension;
    }

    // A part of the path: what's known of the video in it, safe on every system, and short enough
    private static string? Fill(string part, Func<string, string?> video)
    {
        var missing = false;
        var filled = Fields().Replace(part, field =>
        {
            var value = video(field.Groups[1].Value);
            missing |= string.IsNullOrWhiteSpace(value);
            return value?.Trim() ?? "";
        });
        // With one that isn't there, such as the number of a video in no playlist, goes the separator or the brackets around it
        filled = missing ? NothingInBrackets().Replace(filled, "").Trim(Separators) : filled.Trim();
        return Safe(filled);
    }

    // A name every system takes: without what one of them refuses, a device's name Windows has, a dot that hides it or that
    // Windows drops, or more than a disk takes; a title's slashes aren't folders. Nothing where none of it is left
    private static string? Safe(string name)
    {
        var safe = new string([.. name.Select(c => char.IsControl(c) || Refused.Contains(c) ? '_' : c)]).Trim().TrimStart('.');
        while (Encoding.UTF8.GetByteCount(safe) > LongestName)
        {
            // Not in the middle of a character of two
            safe = safe[..^(safe.Length > 1 && char.IsSurrogatePair(safe, safe.Length - 2) ? 2 : 1)];
        }
        safe = safe.Trim().TrimEnd('.', ' ');
        return safe.Length == 0 ? null : Device().IsMatch(safe) ? "_" + safe : safe;
    }

    [GeneratedRegex(@"\(\s*\)|\[\s*\]")]
    private static partial Regex NothingInBrackets();

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(\..*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Device();

    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex Fields();
}
