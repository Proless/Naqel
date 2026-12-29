using System.Globalization;

namespace Naqel.Plugins;

/// <summary>
/// Reads a plugin's settings as what they are, rather than as the text they're kept as.
/// </summary>
public static class PluginSettingsExtensions
{
    /// <summary>Whether a <see cref="SettingKind.Boolean"/> setting is on, or <c>null</c> where it has no value.</summary>
    public static bool? GetBoolean(this IPluginSettings settings, string key)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return bool.TryParse(settings.GetValue(key), out var on) ? on : null;
    }

    /// <summary>A <see cref="SettingKind.Number"/> setting's number, or <c>null</c> where it has none.</summary>
    public static double? GetNumber(this IPluginSettings settings, string key)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return double.TryParse(settings.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;
    }

    /// <summary>The lines of a <see cref="SettingDefinition.Multiline"/> setting, without empty ones and the spaces around them.</summary>
    public static IReadOnlyList<string> GetLines(this IPluginSettings settings, string key)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.GetValue(key)?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
    }
}
