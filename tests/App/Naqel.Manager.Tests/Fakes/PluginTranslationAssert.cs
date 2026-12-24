namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// Checks a plugin's translations against the conventions for plugin translations, from what it registered (its settings
/// and their groups, kinds of storage and of entry, with their settings' choices, actions, pages and services): the keys each of its languages needs, and those it may have besides (its name and its engines' titles, which are often names that stay as they are).
/// </summary>
public static class PluginTranslationAssert
{
    /// <summary>
    /// Fails unless the plugin brings every one of <paramref name="languages"/>, each with every key it needs and no
    /// other than it may have. Facts come and go as the engine runs, so the test names them, with a text fact's values;
    /// so are the messages it formats with its localizer, each with its English, whose arguments each translation must
    /// have too; and the other keys it names, such as of its questions and errors, each with its English too.
    /// </summary>
    public static void Complete(LoadedPlugin plugin, string[] languages, (string Key, string English)[]? messages = null, (string Key, string English)[]? texts = null,
        params (string Key, string[] Values)[] facts)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        var needed = new HashSet<string>(StringComparer.Ordinal);
        if (plugin.Manifest.Description != null)
        {
            needed.Add("description");
        }
        Settings(needed, "settings", plugin.SettingDefinitions);
        foreach (var group in plugin.SettingGroups)
        {
            Described(needed, $"settingGroups.{group.Key}", group.Description);
        }
        foreach (var action in plugin.Actions)
        {
            Described(needed, action.EntryKind is { } kind ? $"entryKinds.{kind}.actions.{action.Key}" : $"actions.{action.Key}", action.Description);
        }
        foreach (var page in plugin.Pages)
        {
            Described(needed, $"pages.{page.Key}", page.Description);
        }
        foreach (var kind in plugin.Registrations.StorageKinds)
        {
            needed.Add($"storageKinds.{kind.Kind}.title");
            Settings(needed, $"storageKinds.{kind.Kind}.settings", kind.Settings);
        }
        foreach (var kind in plugin.EntryKinds)
        {
            needed.Add($"entryKinds.{kind.Kind}.title");
            if (kind.Description != null)
            {
                needed.Add($"entryKinds.{kind.Kind}.description");
            }
            Settings(needed, $"entryKinds.{kind.Kind}.settings", kind.Settings);
        }
        foreach (var engine in plugin.Registrations.Engines)
        {
            Settings(needed, "jobSettings", engine.JobSettings);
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
        needed.UnionWith((texts ?? []).Select(text => text.Key));
        var allowed = new HashSet<string>(needed, StringComparer.Ordinal) { "name" };
        allowed.UnionWith(plugin.Registrations.Engines.Select(engine => $"engines.{engine.Name}.title"));
        allowed.UnionWith(plugin.Registrations.AddedResolvers.Select(resolver => $"resolvers.{resolver.Name}.title"));

        Assert.Equal(languages.Order(), plugin.Translations.Languages.Order());
        foreach (var language in languages)
        {
            var keys = plugin.Translations.ForLanguage(language).Keys.ToHashSet(StringComparer.Ordinal);
            Assert.Empty(needed.Except(keys).Select(key => $"{language}: {key} is missing"));
            Assert.Empty(keys.Except(allowed).Select(key => $"{language}: {key} isn't one the plugin translates"));
            foreach (var (key, english) in (messages ?? []).Select(message => ($"messages.{message.Key}", message.English)).Concat(texts ?? []))
            {
                var translated = plugin.Translations.ForLanguage(language)[key];
                Assert.True(ArgumentsOf(english).SetEquals(ArgumentsOf(translated)), $"{language}: {key} has other arguments than its English");
            }
        }
    }

    // A title, and a description where there's one
    private static void Described(HashSet<string> needed, string prefix, string? description)
    {
        needed.Add($"{prefix}.title");
        if (description != null)
        {
            needed.Add($"{prefix}.description");
        }
    }

    // A set of settings' keys: each one's title, description and the titles of its choices
    private static void Settings(HashSet<string> needed, string prefix, IReadOnlyList<Naqel.Plugins.SettingDefinition> settings)
    {
        foreach (var setting in settings)
        {
            needed.Add($"{prefix}.{setting.Key}.title");
            if (setting.Description != null)
            {
                needed.Add($"{prefix}.{setting.Key}.description");
            }
            needed.UnionWith(setting.ChoiceTitles.Keys.Select(choice => $"{prefix}.{setting.Key}.choices.{choice}"));
        }
    }

    // A message's arguments, by the names in its braces that start an argument
    private static HashSet<string> ArgumentsOf(string message) =>
        System.Text.RegularExpressions.Regex.Matches(message, @"\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*[,}]")
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
}
