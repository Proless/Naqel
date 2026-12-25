using System.Globalization;
using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The values a set of settings has, such as a kind of entry's or of storage's, as they apply.
/// </summary>
public static class SettingValues
{
    /// <summary>
    /// <paramref name="values"/> for <paramref name="definitions"/>, with their defaults for those not given, and none for
    /// a setting that doesn't apply (<see cref="SettingDefinition.VisibleWhen"/>); values no definition names are left out.
    /// </summary>
    public static Dictionary<string, string> Resolve(IReadOnlyList<SettingDefinition> definitions, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(values);
        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var definition in definitions)
        {
            if (values.TryGetValue(definition.Key, out var value) || (value = definition.Default) != null)
            {
                resolved[definition.Key] = value;
            }
        }
        foreach (var definition in definitions.Where(definition => !Applies(definition, resolved)))
        {
            resolved.Remove(definition.Key);
        }
        return resolved;
    }

    /// <summary>
    /// Whether <paramref name="value"/> is one a setting of its kind can have: a number for a number, <c>true</c> or
    /// <c>false</c>, one of the choices, or each of several one of them where it can have several; any text for text and
    /// secrets, and for a choice that doesn't say its choices, as they depend on a link.
    /// </summary>
    public static bool Fits(SettingDefinition definition, string value)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(value);
        return definition.Kind switch
        {
            SettingKind.Number => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
            SettingKind.Boolean => value is "true" or "false",
            SettingKind.Choice => definition.Choices.Count == 0
                || (definition.Multiple ? value.Split(',', StringSplitOptions.RemoveEmptyEntries).All(definition.Choices.Contains) : definition.Choices.Contains(value)),
            _ => true
        };
    }

    /// <summary>
    /// Whether a setting applies with these values: always, unless it's shown only while another has some values.
    /// </summary>
    public static bool Applies(SettingDefinition definition, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(values);
        return definition.VisibleWhen is not { } condition
            || (values.TryGetValue(condition.Key, out var value) && condition.Values.Contains(value, StringComparer.Ordinal));
    }
}
