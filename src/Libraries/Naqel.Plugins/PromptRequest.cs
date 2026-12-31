namespace Naqel.Plugins;

/// <summary>
/// What a plugin prompts the user for, such as a password for a protected link or which quality to download: a title
/// and a view, which every UI draws as it draws a view, with fields to fill in and buttons to respond with.
/// </summary>
/// <param name="Key">Its key in the plugin's catalogs, such as <c>prompts.quality</c>, under which the UIs word it in
/// their language: <c>&lt;key&gt;.title</c>, its fields as <c>&lt;key&gt;.fields.&lt;field&gt;.…</c> and its buttons as
/// <c>&lt;key&gt;.actions.&lt;action&gt;.title</c></param>
/// <param name="Title">Its title, in English, shown where a language has no <c>&lt;key&gt;.title</c></param>
/// <param name="View">What it's about and how to respond: a title, a picture and facts, such as a video's, its blocks,
/// such as a text, a captcha's picture or its fields, and its buttons (<see cref="ActionsBlock"/>, at least one, not in
/// a group), each a response, which the UIs show at the prompt's foot, the one pressed being
/// <see cref="PromptResponse.Action"/>. A button with a <see cref="ViewAction.Url"/> opens its page instead, such as a
/// service's sign-in page.</param>
public sealed record PromptRequest(string Key, string Title, PluginView View)
{
    /// <summary>The arguments of its title, by name, as its English has them.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();

    /// <summary>The transfer it's about, if any; that transfer awaits the response (<see cref="TransferStatus.AwaitingResponse"/>).</summary>
    public string? TransferId { get; init; }

    /// <summary>
    /// Its buttons to respond with: those of its view's <see cref="ActionsBlock"/>s, but those that open a page.
    /// </summary>
    public IEnumerable<ViewAction> Responses =>
        View.Blocks.OfType<ActionsBlock>().SelectMany(block => block.Actions).Where(action => action.Url == null);
}
