using System.Globalization;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// The qualities to download a video in: the best, the best up to a height, only its sound, formats picked by hand, or
/// asking each time; each a value of the plugin's <c>quality</c> setting, or of a transfer's own.
/// </summary>
public static class VideoQuality
{
    /// <summary>The best picture and sound there are.</summary>
    public const string Best = "best";

    /// <summary>Only the sound, as an audio file.</summary>
    public const string Audio = "audio";

    /// <summary>The picture and the sound picked from the video's formats, only for a transfer of its own.</summary>
    public const string Formats = "formats";

    /// <summary>Ask, with the qualities the video has.</summary>
    public const string Ask = "ask";

    /// <summary>The heights the plugin's setting offers, as it isn't about one video.</summary>
    public static IReadOnlyList<int> Heights { get; } = [2160, 1440, 1080, 720, 480];

    /// <summary>Every value of the plugin's setting, in the order the UIs offer them.</summary>
    public static IReadOnlyList<string> Choices { get; } = [Best, .. Heights.Select(OfHeight), Audio, Ask];

    /// <summary>The names the UIs show for the setting's values.</summary>
    public static IReadOnlyDictionary<string, string> ChoiceTitles { get; } = new Dictionary<string, string>(
        [
            new(Best, "Best"),
            .. Heights.Select(height => new KeyValuePair<string, string>(OfHeight(height), $"Up to {OfHeight(height)}")),
            new(Audio, "Audio only"),
            new(Ask, "Ask each time")
        ], StringComparer.Ordinal);

    /// <summary>The names for a transfer's own quality; a height, which is one the video has, is its own name.</summary>
    public static IReadOnlyDictionary<string, string> OwnChoiceTitles { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Best] = "Best",
        [Audio] = "Audio only",
        [Formats] = "Choose the formats",
        [Ask] = "Ask"
    };

    /// <summary>The quality of a height, such as <c>1080p</c>.</summary>
    public static string OfHeight(int height) => height.ToString(CultureInfo.InvariantCulture) + "p";

    /// <summary>The height a quality is, such as 1080 for <c>1080p</c>, or <c>null</c> when it isn't one.</summary>
    public static int? HeightOf(string quality)
    {
        ArgumentNullException.ThrowIfNull(quality);
        return quality.EndsWith('p') && int.TryParse(quality.AsSpan(0, quality.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var height) && height > 0
            ? height
            : null;
    }
}
