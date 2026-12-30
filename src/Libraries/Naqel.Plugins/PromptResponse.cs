namespace Naqel.Plugins;

/// <summary>
/// The user's response to a <see cref="PromptRequest"/>: the button pressed, and what's typed and chosen in its view.
/// </summary>
/// <param name="Action">The key of the button pressed; <c>null</c> when the user declined</param>
public sealed record PromptResponse(string? Action)
{
    /// <summary>
    /// The user declined to respond.
    /// </summary>
    public static PromptResponse Declined { get; } = new((string?)null);

    /// <summary>
    /// What's typed in the view's fields, by key, and the ids chosen of each block of items, separated by commas, as a
    /// page's request has them; a secret as it's typed.
    /// </summary>
    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Whether the user declined to respond.
    /// </summary>
    public bool IsDeclined => Action == null;
}
