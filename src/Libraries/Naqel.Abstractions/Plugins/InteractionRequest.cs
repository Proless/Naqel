namespace Naqel.Plugins;

/// <summary>
/// Something a plugin asks the user, described as data so both UIs can show it without code of the plugin's own.
/// </summary>
/// <param name="Kind">What is asked</param>
/// <param name="Title">The question, to show</param>
public sealed record InteractionRequest(InteractionKind Kind, string Title)
{
    /// <summary>More about it, to show.</summary>
    public string? Message { get; init; }

    /// <summary>The answers to choose from, for <see cref="InteractionKind.Choice"/>.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>
    /// Names to show for some of <see cref="Choices"/>, by choice, such as <c>Audio only</c> for <c>audio</c>; a choice
    /// without one is shown as it is. English: with a <see cref="Key"/>, the plugin's catalogs word them as
    /// <c>&lt;key&gt;.choices.&lt;choice&gt;</c>.
    /// </summary>
    public IReadOnlyDictionary<string, string> ChoiceTitles { get; init; } = new Dictionary<string, string>();

    /// <summary>The page to open, for <see cref="InteractionKind.OpenUrl"/>.</summary>
    public Uri? Url { get; init; }

    /// <summary>The image to show, for <see cref="InteractionKind.Captcha"/>.</summary>
    public ReadOnlyMemory<byte> Image { get; init; }

    /// <summary>The image's media type, such as <c>image/png</c>.</summary>
    public string? ImageType { get; init; }

    /// <summary>The job it's about, if any; that job needs attention until the user answers.</summary>
    public string? JobId { get; init; }

    /// <summary>
    /// Its message's key in the plugin's catalogs, whose <c>&lt;key&gt;.title</c> and <c>&lt;key&gt;.message</c>
    /// the UIs show in their language; <see cref="Title"/> and <see cref="Message"/> are its English, shown where a
    /// language has none. <c>null</c> shows the English everywhere.
    /// </summary>
    public string? Key { get; init; }

    /// <summary>The arguments of its messages, by name, as their English has them.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();
}
