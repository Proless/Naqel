using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Naqel.Storage;

/// <summary>
/// The names a storage gives files besides those asked for: a partial file's while a transfer writes it, and a numbered
/// one that keeps a file beside another.
/// </summary>
/// <remarks>
/// A partial file belongs to one transfer: its name has a random id in it, such as <c>film.mkv.3f9c2a71.naqel-part</c>,
/// and a storage creates it only if there's none of that name, so no two transfers ever write into the same one. Storages
/// don't list partial files. The names fit the 255 bytes file systems allow, a long one being cut for it.
/// </remarks>
public static class StorageFileNames
{
    /// <summary>
    /// The end of every partial file's name.
    /// </summary>
    public const string PartialExtension = ".naqel-part";

    private const int LongestName = 255;
    private const int IdLength = 8;

    /// <summary>
    /// A new partial file's path for the file at <paramref name="path"/>, beside it; another one each time.
    /// </summary>
    /// <param name="path">The file's path, its segments separated by <c>/</c></param>
    public static string CreatePartial(string path)
    {
        var (folder, name) = Split(path);
        var id = new byte[IdLength / 2];
        using (var random = RandomNumberGenerator.Create())
        {
            random.GetBytes(id);
        }
        return folder + StemOfPartial(name) + BitConverter.ToString(id).Replace("-", "").ToLowerInvariant() + PartialExtension;
    }

    /// <summary>
    /// Whether <paramref name="path"/> names a partial file.
    /// </summary>
    public static bool IsPartial(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.EndsWith(PartialExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether <paramref name="partial"/> is one <see cref="CreatePartial"/> gives for the file at <paramref name="path"/>.
    /// </summary>
    /// <param name="partial">The partial file's path</param>
    /// <param name="path">The file's path</param>
    /// <param name="ignoreCase">Whether the storage's paths ignore case</param>
    public static bool IsPartialOf(string partial, string path, bool ignoreCase = false)
    {
        ArgumentNullException.ThrowIfNull(partial);
        var (folder, name) = Split(path);
        var start = folder + StemOfPartial(name);
        if (partial.Length != start.Length + IdLength + PartialExtension.Length || !IsPartial(partial) ||
            !partial.StartsWith(start, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return false;
        }
        for (var i = start.Length; i < start.Length + IdLength; i++)
        {
            if (!(partial[i] is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// The path that keeps a file beside the one at <paramref name="path"/>: <c>report (1).pdf</c> for
    /// <c>report.pdf</c> and 1.
    /// </summary>
    /// <param name="path">The file's path, its segments separated by <c>/</c></param>
    /// <param name="number">The number, from 1</param>
    public static string WithNumber(string path, int number)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number);
        var (folder, name) = Split(path);
        var dot = name.LastIndexOf('.');
        var (stem, extension) = dot > 0 ? (name.Substring(0, dot), name.Substring(dot)) : (name, "");
        var end = $" ({number.ToString(CultureInfo.InvariantCulture)}){extension}";
        return folder + Cut(stem, LongestName - Encoding.UTF8.GetByteCount(end)) + end;
    }

    private static string StemOfPartial(string name) => Cut(name, LongestName - PartialExtension.Length - IdLength - 1) + ".";

    private static (string Folder, string Name) Split(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var slash = path.LastIndexOf('/');
        return (path.Substring(0, slash + 1), path.Substring(slash + 1));
    }

    // At whole characters: one outside the basic plane is two chars and four bytes
    private static string Cut(string text, int bytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= bytes)
        {
            return text;
        }
        var end = 0;
        var used = 0;
        while (end < text.Length)
        {
            var pair = char.IsHighSurrogate(text[end]) && end + 1 < text.Length && char.IsLowSurrogate(text[end + 1]);
            used += pair ? 4 : text[end] < 0x80 ? 1 : text[end] < 0x800 ? 2 : 3;
            if (used > bytes)
            {
                break;
            }
            end += pair ? 2 : 1;
        }
        return text.Substring(0, end);
    }
}
