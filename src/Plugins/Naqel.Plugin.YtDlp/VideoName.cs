namespace Naqel.Plugin.YtDlp;

/// <summary>
/// A video's file name as a preset has it: text with <c>{title}</c>, <c>{artist}</c>, <c>{channel}</c>, <c>{date}</c>,
/// <c>{number}</c> (its place in the playlist), <c>{site}</c> and <c>{id}</c> in it, and a <c>/</c> for a folder.
/// </summary>
/// <remarks>
/// Naqel names the file as it saves it, from what yt-dlp says of the video, not yt-dlp, whose templates could name any place
/// on the disk; while it's downloaded it has its default name, which no two videos share.
/// </remarks>
public static class VideoName
{
    /// <summary>The name of a video without a preset's, which yt-dlp gives it: its title and its id.</summary>
    public const string Default = "{title} [{id}]";

    private static readonly string[] Known = ["title", "artist", "channel", "date", "number", "site", "id"];

    /// <summary>
    /// Refuses a name with something in braces it doesn't know, one that has nothing of the video in its last part, so every
    /// video would have it, and one that leads out of the folder it's saved in.
    /// </summary>
    /// <exception cref="RefusedChoiceException">What's wrong</exception>
    public static void Check(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (PathPattern.NamesIn(name).FirstOrDefault(field => !Known.Contains(field)) is { } unknown)
        {
            throw new RefusedChoiceException("notInAName", "Unknown placeholder in file name: {field}", ("field", $"{{{unknown}}}"));
        }
        var parts = name.Split('/');
        if (name.Contains('\\') || parts.Any(part => part.Trim() is "" or "." or ".."))
        {
            throw new RefusedChoiceException("notAPath", "“{name}” isn't a valid file name", ("name", name));
        }
        if (!PathPattern.NamesIn(parts[^1]).Any(field => field is "title" or "id" or "number"))
        {
            throw new RefusedChoiceException("sameName", "The file name is the same for all videos. Add the title, number or ID.");
        }
    }

    /// <summary>
    /// The folder yt-dlp saves a playlist's videos in (with <c>--windows-filenames</c>), from its title: what a disk can't have
    /// in a name in the look-alikes yt-dlp takes for them. A video's own transfer goes into the same one, whichever way the
    /// playlist is downloaded.
    /// </summary>
    public static string FolderOf(string? title)
    {
        var name = string.Concat((title ?? "").Where(c => c == '\n' || !char.IsControl(c)).Select(c => c switch
        {
            '\n' => ' ',
            '/' => '\u29F8',
            '\\' => '\u29F9',
            '"' or '*' or ':' or '<' or '>' or '?' or '|' => (char)(c + 0xFEE0),
            _ => c
        }));
        // Which Windows drops; this way it's never a dot or two alone either, which would be another folder
        return name.EndsWith('.') || name.EndsWith(' ') ? name[..^1] + "#" : name;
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
        List<string> parts = [.. name.Split('/').Select(part => PathPattern.FillSegment(part, video)).OfType<string>()];
        // A folder whose name isn't known is left out, but not the file
        if (PathPattern.FillSegment(name.Split('/')[^1], video) is null)
        {
            parts.Add(PathPattern.SafeName(video("id") ?? "") ?? "video");
        }
        return string.Join('/', parts) + extension;
    }
}
