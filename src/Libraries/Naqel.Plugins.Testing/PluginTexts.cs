namespace Naqel.Plugins.Testing;

/// <summary>
/// The texts of a plugin that aren't in what it registers, for <see cref="FakeNaqel.FindTranslationProblems"/> to look for too.
/// </summary>
public sealed record PluginTexts
{
    /// <summary>The messages it words with <see cref="IPluginContext.Localizer"/>: each one's English by its key, such as <c>completed.title</c>.</summary>
    public IReadOnlyDictionary<string, string> Messages { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Texts under other keys, such as those of its errors, its prompts and its pages' fields: each one's English by its whole
    /// key, such as <c>pages.search.fields.query.title</c>.
    /// </summary>
    public IReadOnlyDictionary<string, string> Others { get; init; } = new Dictionary<string, string>();

    /// <summary>The facts it shows (<see cref="Fact"/>), by key, each with those of its values that are texts to translate.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Facts { get; init; } = new Dictionary<string, IReadOnlyList<string>>();
}
