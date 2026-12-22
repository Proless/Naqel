namespace Naqel.Plugins;

/// <summary>
/// The user's answer to an <see cref="InteractionRequest"/>: the button pressed, and what's typed and chosen in its view.
/// </summary>
/// <param name="Action">The key of the button pressed; <c>null</c> when the user declined</param>
public sealed record InteractionAnswer(string? Action)
{
    /// <summary>
    /// The user declined to answer.
    /// </summary>
    public static InteractionAnswer Declined { get; } = new((string?)null);

    /// <summary>
    /// What's typed in the view's fields, by key, and the ids chosen of each block of items, separated by commas, as a
    /// page's request has them; a secret as it's typed.
    /// </summary>
    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Whether the user declined to answer.
    /// </summary>
    public bool IsDeclined => Action == null;
}
