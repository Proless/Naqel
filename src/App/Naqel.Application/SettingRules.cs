using Naqel.Manager;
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
        if (!SettingValues.Fits(definition, value))
        {
            throw definition.Kind switch
            {
                SettingKind.Number => Errors.Invalid("settings.number", ("title", definition.Title)),
                SettingKind.Boolean => Errors.Invalid("settings.boolean", ("title", definition.Title)),
                _ => Errors.Invalid("settings.choice", ("title", definition.Title), ("choices", string.Join(", ", definition.Choices))),
            };
        }
    }

    /// <summary>
    /// What the user gave for a set of settings, such as a storage location's, over the secrets kept, which nobody is shown: a
    /// secret not given keeps its value, and one given as empty, as any other value, is none. A secret kept is only for the
    /// server it was given for, so where another is given (<see cref="SettingDefinition.IsAddress"/>), it has to be given again.
    /// </summary>
    public static Dictionary<string, string> WithKeptSecrets(IReadOnlyList<SettingDefinition> definitions, IReadOnlyDictionary<string, string> given, KeptSettings? kept)
    {
        ArgumentNullException.ThrowIfNull(given);
        var values = given.Where(value => value.Value.Length > 0).ToDictionary(StringComparer.Ordinal);
        if (kept == null)
        {
            return values;
        }
        var secrets = definitions.Where(definition => definition.Kind == SettingKind.Secret && !given.ContainsKey(definition.Key)
            && kept.Secrets.GetValueOrDefault(definition.Key) is { Length: > 0 }).ToList();
        if (secrets.Count > 0 && definitions.Any(definition => definition.IsAddress
            && ServerOf(values.GetValueOrDefault(definition.Key) ?? definition.Default) != ServerOf(kept.Settings.GetValueOrDefault(definition.Key) ?? definition.Default)))
        {
            // One that no longer applies isn't kept, so it needn't be given
            var withDefaults = new Dictionary<string, string>(values, StringComparer.Ordinal);
            foreach (var definition in definitions.Where(definition => definition.Default != null))
            {
                withDefaults.TryAdd(definition.Key, definition.Default!);
            }
            return secrets.Find(definition => SettingValues.Applies(definition, withDefaults)) is { } secret
                ? throw Errors.Invalid("settings.secretAgain", ("title", secret.Title))
                : values;
        }
        foreach (var definition in secrets)
        {
            values[definition.Key] = kept.Secrets[definition.Key];
        }
        return values;
    }

    // Of a URL, its server and whether it's encrypted; anything else is the server's name or port itself
    private static string ServerOf(string? address)
    {
        var text = address?.Trim() ?? "";
        return (Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Host.Length > 0 ? url.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped) : text).ToLowerInvariant();
    }

    /// <summary>The values that can be shown, and the secrets apart from them, to be kept encrypted.</summary>
    public static (Dictionary<string, string> Settings, Dictionary<string, string> Secrets) Split(IReadOnlyList<SettingDefinition> definitions, IReadOnlyDictionary<string, string> values)
    {
        var secrets = definitions.Where(definition => definition.Kind == SettingKind.Secret).Select(definition => definition.Key).ToHashSet(StringComparer.Ordinal);
        return (values.Where(value => !secrets.Contains(value.Key)).ToDictionary(StringComparer.Ordinal), values.Where(value => secrets.Contains(value.Key)).ToDictionary(StringComparer.Ordinal));
    }

    // All values of a whole set, such as a storage location's: none unknown, none required missing
    public static void CheckAll(IReadOnlyList<SettingDefinition> definitions, IReadOnlyDictionary<string, string> values)
    {
        foreach (var key in values.Keys.Where(key => definitions.All(definition => definition.Key != key)))
        {
            throw Errors.Invalid("settings.unknown", ("key", key));
        }
        // A setting that applies only while another has some values is checked only then
        var withDefaults = new Dictionary<string, string>(values, StringComparer.Ordinal);
        foreach (var definition in definitions.Where(definition => definition.Default != null && !values.ContainsKey(definition.Key)))
        {
            withDefaults[definition.Key] = definition.Default!;
        }
        foreach (var definition in definitions.Where(definition => SettingValues.Applies(definition, withDefaults)))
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

/// <summary>
/// What's kept of a set of settings, such as a location's, as it's changed or tried.
/// </summary>
/// <param name="Settings">The values anyone may see</param>
/// <param name="Secrets">The secrets</param>
internal sealed record KeptSettings(IReadOnlyDictionary<string, string> Settings, IReadOnlyDictionary<string, string> Secrets);
