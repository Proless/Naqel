namespace Naqel.Plugin.YtDlp;

/// <summary>A video a search found: its link, title, and what the list of them says of it.</summary>
/// <param name="Link">Its page, which yt-dlp downloads it from</param>
/// <param name="Title">Its title, or else its link</param>
internal sealed record FoundVideo(Uri Link, string Title)
{
    /// <summary>How wide a picture of it is wanted at least, in pixels: twice as wide as a row shows it.</summary>
    public const int ThumbnailWidth = 240;

    /// <summary>Whose it is, or <c>null</c>.</summary>
    public string? Channel { get; init; }

    /// <summary>How long it is in seconds, or <c>null</c>, as for a live stream.</summary>
    public double? Duration { get; init; }

    /// <summary>How often it was watched, or <c>null</c>.</summary>
    public double? Views { get; init; }

    /// <summary>The address of a picture of it, or <c>null</c>.</summary>
    public Uri? Thumbnail { get; init; }

    /// <summary>The picture, once Naqel fetched it; empty without one.</summary>
    public ReadOnlyMemory<byte> Image { get; init; }

    /// <summary>The picture's media type, or <c>null</c>.</summary>
    public string? ImageType { get; init; }
}
