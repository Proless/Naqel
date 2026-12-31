using System.Text.RegularExpressions;

namespace Naqel.Plugins.Testing;

/// <summary>
/// Compares a plugin's catalogs with the texts it has: those of what it registered, and those a test names.
/// </summary>
internal static partial class TranslationCheck
{
    public static List<string> Run(FakeNaqel naqel, PluginCatalogs catalogs, IReadOnlyList<string> languages, PluginTexts texts)
    {
        var needed = Registered(naqel);
        foreach (var (key, values) in texts.Facts)
        {
            needed.Add($"facts.{key}.title");
            needed.UnionWith(values.Select(value => $"facts.{key}.values.{value}"));
        }
        var worded = texts.Messages.Select(message => KeyValuePair.Create($"messages.{message.Key}", message.Value)).Concat(texts.Others).ToList();
        needed.UnionWith(worded.Select(text => text.Key));
        // Often names, which stay as they are
        var allowed = new HashSet<string>(needed, StringComparer.Ordinal) { "name" };
        allowed.UnionWith(naqel.Engines.Select(engine => $"engines.{engine.Name}.title"));
        allowed.UnionWith(naqel.Resolvers.Where(resolver => resolver.Name.Length > 0).Select(resolver => $"resolvers.{resolver.Name}.title"));

        var problems = new List<string>();
        problems.AddRange(languages.Except(catalogs.Languages, StringComparer.OrdinalIgnoreCase).Select(language => $"{language}: there's no locales/{language}.json"));
        problems.AddRange(catalogs.Languages.Except(languages, StringComparer.OrdinalIgnoreCase).Select(language => $"{language}: isn't a language the plugin is to have"));
        foreach (var language in languages.Intersect(catalogs.Languages, StringComparer.OrdinalIgnoreCase))
        {
            var catalog = catalogs.ForLanguage(language);
            problems.AddRange(needed.Except(catalog.Keys).Select(key => $"{language}: {key} is missing"));
            problems.AddRange(catalog.Keys.Except(allowed).Select(key => $"{language}: {key} isn't a text of the plugin's"));
            problems.AddRange(worded
                .Where(text => catalog.TryGetValue(text.Key, out var translated) && !ArgumentsOf(text.Value).SetEquals(ArgumentsOf(translated)))
                .Select(text => $"{language}: {text.Key} has other arguments than its English"));
        }
        return problems;
    }

    private static HashSet<string> Registered(FakeNaqel naqel)
    {
        var needed = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(naqel.Manifest.Description))
        {
            needed.Add("description");
        }
        AddSettings(needed, "settings", naqel.Settings.Definitions);
        foreach (var group in naqel.Settings.Groups)
        {
            Add(needed, $"settingGroups.{group.Key}", group.Description);
        }
        foreach (var action in naqel.Actions)
        {
            Add(needed, action.EntryKind is { } kind ? $"entryKinds.{kind}.actions.{action.Key}" : $"actions.{action.Key}", action.Description);
        }
        foreach (var page in naqel.Pages)
        {
            Add(needed, $"pages.{page.Key}", page.Description);
        }
        foreach (var kind in naqel.StorageKinds)
        {
            Add(needed, $"storageKinds.{kind.Kind}", description: null);
            AddSettings(needed, $"storageKinds.{kind.Kind}.settings", kind.Settings);
        }
        foreach (var kind in naqel.EntryKinds)
        {
            Add(needed, $"entryKinds.{kind.Kind}", kind.Description);
            AddSettings(needed, $"entryKinds.{kind.Kind}.settings", kind.Settings);
        }
        foreach (var engine in naqel.Engines)
        {
            AddSettings(needed, "transferSettings", engine.TransferSettings);
        }
        foreach (var provider in naqel.AccountProviders)
        {
            Add(needed, $"services.{provider.Service}", description: null);
        }
        return needed;
    }

    private static void Add(HashSet<string> needed, string prefix, string? description)
    {
        needed.Add($"{prefix}.title");
        if (description != null)
        {
            needed.Add($"{prefix}.description");
        }
    }

    private static void AddSettings(HashSet<string> needed, string prefix, IReadOnlyList<SettingDefinition> settings)
    {
        foreach (var setting in settings)
        {
            Add(needed, $"{prefix}.{setting.Key}", setting.Description);
            needed.UnionWith(setting.ChoiceTitles.Keys.Select(choice => $"{prefix}.{setting.Key}.choices.{choice}"));
        }
    }

    // By the names in braces that start an argument
    private static HashSet<string> ArgumentsOf(string message) =>
        Argument().Matches(message).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*[,}]")]
    private static partial Regex Argument();
}
