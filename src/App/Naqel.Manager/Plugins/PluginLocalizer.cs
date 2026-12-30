using System.Globalization;
using Jeffijoe.MessageFormat;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// A plugin's messages in Naqel's language now: <c>messages.&lt;key&gt;</c> from its catalogs, or the English it
/// gives, formatted as ICU MessageFormat with CLDR's plurals. A translation that doesn't format is passed over for the
/// English, so a mistake in a catalog never keeps a plugin from saying something.
/// </summary>
internal sealed class PluginLocalizer(Func<string, IReadOnlyDictionary<string, string>> translations, IAppEnvironment environment) : IPluginLocalizer
{
    private const string Family = "messages.";

    private readonly Lock _lock = new();
    private readonly Dictionary<string, MessageFormatter> _formatters = new(StringComparer.Ordinal);

    public string Format(string key, string english, IReadOnlyDictionary<string, object?>? arguments = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(english);
        var culture = environment.Culture;
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in arguments ?? new Dictionary<string, object?>())
        {
            // In a language written right to left, a text argument, such as a file's name, keeps its own direction
            values[name] = value is string text && culture.TextInfo.IsRightToLeft ? $"⁨{text}⁩" : value;
        }
        if (translations(environment.Language).TryGetValue(Family + key, out var translated))
        {
            try
            {
                return FormatIn(culture, translated, values);
            }
            catch (Exception ex) when (ex is MessageFormatterException or FormatException or ArgumentException or KeyNotFoundException)
            {
                // The English, below
            }
        }
        return FormatIn(CultureInfo.GetCultureInfo("en"), english, values);
    }

    private string FormatIn(CultureInfo culture, string message, Dictionary<string, object?> values)
    {
        lock (_lock)
        {
            if (!_formatters.TryGetValue(culture.Name, out var formatter))
            {
                _formatters[culture.Name] = formatter = new MessageFormatter(true, culture);
            }
            return formatter.FormatMessage(message, values);
        }
    }
}
