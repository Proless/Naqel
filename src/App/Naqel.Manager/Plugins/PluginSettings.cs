using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// One plugin's settings: the values the user set, kept in the settings store, over its definitions' defaults, the
/// groups they're shown in, and the plugin's checks of their values together.
/// </summary>
internal sealed class PluginSettings(IReadOnlyDictionary<string, string> values) : IPluginSettings
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, string> _values = new(values, StringComparer.Ordinal);
    private readonly List<SettingDefinition> _definitions = [];
    private readonly List<SettingGroup> _groups = [];
    private readonly List<Action<IReadOnlyDictionary<string, string>>> _checks = [];

    public event Action<string>? Changed;

    public IReadOnlyList<SettingDefinition> Definitions
    {
        get
        {
            lock (_lock)
            {
                return [.. _definitions];
            }
        }
    }

    public IReadOnlyList<SettingGroup> Groups
    {
        get
        {
            lock (_lock)
            {
                return [.. _groups];
            }
        }
    }

    public string? GetValue(string key)
    {
        lock (_lock)
        {
            return _values.TryGetValue(key, out var value) ? value : _definitions.Find(definition => definition.Key == key)?.Default;
        }
    }

    public void Define(IReadOnlyList<SettingDefinition> definitions)
    {
        lock (_lock)
        {
            foreach (var definition in definitions)
            {
                _definitions.RemoveAll(known => known.Key == definition.Key);
                _definitions.Add(definition);
            }
        }
    }

    public void DefineGroup(SettingGroup group)
    {
        lock (_lock)
        {
            if (_groups.Exists(known => known.Key == group.Key))
            {
                throw new ArgumentException($"The group of settings {group.Key} is added already", nameof(group));
            }
            _groups.Add(group);
        }
    }

    public void DefineCheck(Action<IReadOnlyDictionary<string, string>> check)
    {
        lock (_lock)
        {
            _checks.Add(check);
        }
    }

    /// <summary>
    /// Every setting's value as it would be with <paramref name="changes"/>, a value or <c>null</c> for the default, by
    /// key: those set, and the defaults of the others that have one.
    /// </summary>
    public Dictionary<string, string> With(IReadOnlyDictionary<string, string?> changes)
    {
        lock (_lock)
        {
            var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var definition in _definitions)
            {
                var value = changes.TryGetValue(definition.Key, out var changed) ? changed ?? definition.Default
                    : _values.TryGetValue(definition.Key, out var kept) ? kept : definition.Default;
                if (value != null)
                {
                    resolved[definition.Key] = value;
                }
            }
            return resolved;
        }
    }

    /// <exception cref="ArgumentException">A check of the plugin's refuses the values, and says why</exception>
    public void Check(IReadOnlyDictionary<string, string> values)
    {
        Action<IReadOnlyDictionary<string, string>>[] checks;
        lock (_lock)
        {
            checks = [.. _checks];
        }
        foreach (var check in checks)
        {
            PluginGuard.Run(check, "Settings.Check", () =>
            {
                check(values);
                return true;
            });
        }
    }

    /// <summary>
    /// Takes values the store keeps now, a value or <c>null</c> for the default, and tells the plugin of each once all
    /// are taken.
    /// </summary>
    public void Set(IReadOnlyDictionary<string, string?> changes)
    {
        lock (_lock)
        {
            foreach (var (key, value) in changes)
            {
                if (value == null)
                {
                    _values.Remove(key);
                }
                else
                {
                    _values[key] = value;
                }
            }
        }
        foreach (var key in changes.Keys)
        {
            Changed.Raise("Settings.Changed", key);
        }
    }
}
