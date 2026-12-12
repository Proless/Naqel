using System.Globalization;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// Checks values against the settings plugins describe, so a UI's mistake is an error, not a plugin's surprise.
/// </summary>
internal static class SettingRules
{
    public static void Check(SettingDefinition definition, string? value)
    {
        if (value == null)
        {
            return;
        }
        var valid = definition.Kind switch
        {
            SettingKind.Number => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
            SettingKind.Boolean => value is "true" or "false",
            SettingKind.Choice => definition.Choices.Contains(value),
            _ => true
        };
        if (!valid)
        {
            throw definition.Kind switch
            {
                SettingKind.Number => Errors.Invalid("settings.number", ("title", definition.Title)),
                SettingKind.Boolean => Errors.Invalid("settings.boolean", ("title", definition.Title)),
                _ => Errors.Invalid("settings.choice", ("title", definition.Title), ("choices", string.Join(", ", definition.Choices))),
            };
        }
    }

    // All values of a whole set, such as a storage location's: none unknown, none required missing
    public static void CheckAll(IReadOnlyList<SettingDefinition> definitions, IReadOnlyDictionary<string, string> values)
    {
        foreach (var key in values.Keys.Where(key => definitions.All(definition => definition.Key != key)))
        {
            throw Errors.Invalid("settings.unknown", ("key", key));
        }
        foreach (var definition in definitions)
        {
            values.TryGetValue(definition.Key, out var value);
            if (definition.Required && string.IsNullOrEmpty(value) && definition.Default == null)
            {
                throw Errors.Invalid("settings.needed", ("title", definition.Title));
            }
            Check(definition, value);
        }
    }
}
