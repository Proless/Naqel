using System.Globalization;
using System.Text;

namespace Naqel.Application;

/// <summary>
/// A location's name in links, made from what the user calls it.
/// </summary>
internal static class LocationNames
{
    // As long as a host may be, with room for a number after it
    private const int MostLetters = 58;

    /// <summary>
    /// A name for the location called <paramref name="title"/>, such as <c>films-on-the-nas</c>: its Latin letters, without
    /// their accents, and its digits, with hyphens for what's between them, or <c>location</c> where there are none, with
    /// a number after it where it's taken.
    /// </summary>
    public static string From(string title, Func<string, bool> isTaken)
    {
        var name = new StringBuilder(title.Length);
        foreach (var letter in title.Normalize(NormalizationForm.FormKD))
        {
            if (char.IsAsciiLetterOrDigit(letter))
            {
                name.Append(char.ToLowerInvariant(letter));
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark && name.Length > 0 && name[^1] != '-')
            {
                name.Append('-');
            }
        }
        var wanted = name.ToString(0, Math.Min(name.Length, MostLetters)).Trim('-');
        if (wanted.Length == 0)
        {
            wanted = "location";
        }
        var free = wanted;
        for (var number = 2; isTaken(free); number++)
        {
            free = string.Create(CultureInfo.InvariantCulture, $"{wanted}-{number}");
        }
        return free;
    }
}
