using System.Globalization;
using System.Text.Json;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// Which of a video's formats to download: the best, the best up to a height, only its sound, or asking each time;
/// each a value of the <c>quality</c> setting, and of a transfer's own.
/// </summary>
public static class VideoQuality
{
    /// <summary>The best picture and sound there are.</summary>
    public const string Best = "best";

    /// <summary>Only the sound, as an audio file.</summary>
    public const string Audio = "audio";

    /// <summary>Ask, with the qualities the video has.</summary>
    public const string Ask = "ask";

    /// <summary>The heights a quality can be at most, as setting values.</summary>
    public static IReadOnlyList<int> Heights { get; } = [2160, 1440, 1080, 720, 480];

    /// <summary>Every value of the setting, in the order the UIs offer them.</summary>
    public static IReadOnlyList<string> Choices { get; } =
        [Best, .. Heights.Select(height => height.ToString(CultureInfo.InvariantCulture)), Audio, Ask];

    /// <summary>The names the UIs show for the setting's values.</summary>
    public static IReadOnlyDictionary<string, string> ChoiceTitles { get; } = new Dictionary<string, string>(
        [
            new(Best, "Best"),
            .. Heights.Select(height => new KeyValuePair<string, string>(height.ToString(CultureInfo.InvariantCulture), $"Up to {height}p")),
            new(Audio, "Audio only"),
            new(Ask, "Ask each time")
        ], StringComparer.Ordinal);

    /// <summary>
    /// yt-dlp's format selection for a quality that isn't <see cref="Ask"/>: the best, the best up to a height, or else
    /// the smallest there is, or the best sound.
    /// </summary>
    /// <exception cref="ArgumentException">It isn't a quality</exception>
    public static string FormatOf(string quality) => quality switch
    {
        Best => "bv*+ba/b",
        Audio => "ba/b",
        _ when int.TryParse(quality, NumberStyles.None, CultureInfo.InvariantCulture, out var height) && height > 0 =>
            $"bv*[height<={height}]+ba/b[height<={height}]/wv*+ba/w",
        _ => throw new ArgumentException($"{quality} isn't a quality", nameof(quality))
    };

    /// <summary>
    /// The qualities to ask about for a video, from what yt-dlp says of it (<c>--dump-single-json</c>): the best, each
    /// height it has, highest first, and its sound only; for a playlist, those of the videos it describes.
    /// </summary>
    public static IReadOnlyList<string> ChoicesFor(JsonElement video)
    {
        var heights = new SortedSet<int>(Comparer<int>.Create((a, b) => b.CompareTo(a)));
        IEnumerable<JsonElement> videos = video.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array
            ? entries.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.Object)
            : [video];
        foreach (var each in videos)
        {
            AddHeights(each, heights);
        }
        return [Best, .. heights.Select(height => height.ToString(CultureInfo.InvariantCulture)), Audio];
    }

    private static void AddHeights(JsonElement video, SortedSet<int> heights)
    {
        if (video.TryGetProperty("formats", out var formats) && formats.ValueKind == JsonValueKind.Array)
        {
            foreach (var format in formats.EnumerateArray())
            {
                var hasPicture = !format.TryGetProperty("vcodec", out var codec) || codec.ValueKind != JsonValueKind.String || codec.GetString() != "none";
                if (hasPicture && format.TryGetProperty("height", out var height) && height.ValueKind == JsonValueKind.Number
                    && height.TryGetInt32(out var pixels) && pixels > 0)
                {
                    heights.Add(pixels);
                }
            }
        }
    }

    /// <summary>The name to show for a quality to ask about: <c>1080p</c> for a height.</summary>
    public static string TitleOf(string quality) =>
        quality switch
        {
            Best => "Best",
            Audio => "Audio only",
            _ => quality + "p"
        };
}
