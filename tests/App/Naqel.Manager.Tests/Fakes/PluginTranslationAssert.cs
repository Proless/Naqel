namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// Checks a plugin's translations against the conventions for plugin translations, from what it registered: the keys each of its languages
/// needs, and those it may have besides (its name and its engines' titles, which are often names that stay as they are).
/// </summary>
public static class PluginTranslationAssert
{
    /// <summary>
    /// Fails unless the plugin brings every one of <paramref name="languages"/>, each with every key it needs and no
    /// other than it may have. Facts come and go as the engine runs, so the test names them, with a text fact's values;
    /// so are the messages it formats with its localizer, each with its English, whose arguments each translation must
    /// have too.
    /// </summary>
    public static void Complete(LoadedPlugin plugin, string[] languages, (string Key, string English)[]? messages = null, params (string Key, string[] Values)[] facts)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        var needed = new HashSet<string>(StringComparer.Ordinal);
        if (plugin.Manifest.Description != null)
        {
            needed.Add("description");
        }
        foreach (var setting in plugin.SettingDefinitions)
        {
            needed.Add($"settings.{setting.Key}.title");
            if (setting.Description != null)
            {
                needed.Add($"settings.{setting.Key}.description");
            }
        }
        foreach (var kind in plugin.Registrations.StorageKinds)
        {
            needed.Add($"storageKinds.{kind.Kind}.title");
            foreach (var setting in kind.Settings)
            {
                needed.Add($"storageKinds.{kind.Kind}.settings.{setting.Key}.title");
                if (setting.Description != null)
                {
                    needed.Add($"storageKinds.{kind.Kind}.settings.{setting.Key}.description");
                }
            }
        }
        foreach (var provider in plugin.Registrations.AccountProviders)
        {
            needed.Add($"services.{provider.Service}.title");
        }
        foreach (var (key, values) in facts)
        {
            needed.Add($"facts.{key}.title");
            needed.UnionWith(values.Select(value => $"facts.{key}.values.{value}"));
        }
        foreach (var (key, _) in messages ?? [])
        {
            needed.Add($"messages.{key}");
        }
        var allowed = new HashSet<string>(needed, StringComparer.Ordinal) { "name" };
        allowed.UnionWith(plugin.Registrations.Engines.Select(engine => $"engines.{engine.Name}.title"));

        Assert.Equal(languages.Order(), plugin.Translations.Languages.Order());
        foreach (var language in languages)
        {
            var keys = plugin.Translations.ForLanguage(language).Keys.ToHashSet(StringComparer.Ordinal);
            Assert.Empty(needed.Except(keys).Select(key => $"{language}: {key} is missing"));
            Assert.Empty(keys.Except(allowed).Select(key => $"{language}: {key} isn't one the plugin translates"));
            foreach (var (key, english) in messages ?? [])
            {
                var translated = plugin.Translations.ForLanguage(language)[$"messages.{key}"];
                Assert.True(ArgumentsOf(english).SetEquals(ArgumentsOf(translated)), $"{language}: messages.{key} has other arguments than its English");
            }
        }
    }

    // A message's arguments, by the names in its braces that start an argument
    private static HashSet<string> ArgumentsOf(string message) =>
        System.Text.RegularExpressions.Regex.Matches(message, @"\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*[,}]")
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
}
