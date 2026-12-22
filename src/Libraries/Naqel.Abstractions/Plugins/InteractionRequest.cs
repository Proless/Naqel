namespace Naqel.Plugins;

/// <summary>
/// Something a plugin asks the user, such as a password for a protected link or which quality to download: a question
/// and a view, which every UI draws as it draws a view, with fields to fill in and buttons to answer with.
/// </summary>
/// <param name="Key">Its key in the plugin's catalogs, such as <c>questions.quality</c>, under which the UIs word it in
/// their language: <c>&lt;key&gt;.title</c>, its fields as <c>&lt;key&gt;.fields.&lt;field&gt;.…</c> and its buttons as
/// <c>&lt;key&gt;.actions.&lt;action&gt;.title</c></param>
/// <param name="Title">The question, in English, shown where a language has no <c>&lt;key&gt;.title</c></param>
/// <param name="View">What it's about and how to answer it: a title, a picture and facts, such as a video's, its blocks,
/// such as a text, a captcha's picture or its fields, and its buttons (<see cref="ActionsBlock"/>, at least one, not in
/// a group), each an answer, which the UIs show as the question's answers, the one pressed being
/// <see cref="InteractionAnswer.Action"/>. A button with a <see cref="ViewAction.Url"/> opens its page instead, such as a
/// service's sign-in page.</param>
public sealed record InteractionRequest(string Key, string Title, PluginView View)
{
    /// <summary>The arguments of its title, by name, as its English has them.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();

    /// <summary>The job it's about, if any; that job needs attention until the user answers.</summary>
    public string? JobId { get; init; }

    /// <summary>
    /// Its buttons that answer it: those of its view's <see cref="ActionsBlock"/>s, but those that open a page.
    /// </summary>
    public IEnumerable<ViewAction> Answers =>
        View.Blocks.OfType<ActionsBlock>().SelectMany(block => block.Actions).Where(action => action.Url == null);
}
