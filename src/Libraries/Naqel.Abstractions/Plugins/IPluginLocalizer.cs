namespace Naqel.Plugins;

/// <summary>
/// A plugin's own messages in Naqel's language, for what it says outside the web UI, such as a notification: from the
/// <c>messages</c> of its catalogs, <c>locales/&lt;language&gt;.json</c>, ICU MessageFormat, as the rest of its texts.
/// </summary>
/// <remarks>
/// The English is in the plugin's code, as its other texts are; a language it has no catalog or no such message for
/// gets the English. In a language written right to left, a text argument keeps its own direction.
/// </remarks>
public interface IPluginLocalizer
{
    /// <summary>
    /// The message <paramref name="key"/> (<c>messages.&lt;key&gt;</c> in a catalog) in Naqel's language now, or
    /// <paramref name="english"/>, formatted with <paramref name="arguments"/>, such as <c>{name}</c> or a plural
    /// (<c>{count, plural, one {# file} other {# files}}</c>).
    /// </summary>
    /// <param name="key">The message's key, such as <c>completed.title</c></param>
    /// <param name="english">The message in English</param>
    /// <param name="arguments">Its arguments by name</param>
    string Format(string key, string english, IReadOnlyDictionary<string, object?>? arguments = null);
}
