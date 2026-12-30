namespace Naqel.Plugins.Testing;

/// <summary>
/// A plugin's settings in a test: the values it sets, over the defaults of the settings the plugin registered.
/// </summary>
public sealed class FakeSettings : IPluginSettings
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly List<SettingDefinition> _definitions = [];
    private readonly List<SettingGroup> _groups = [];

    /// <inheritdoc />
    public event Action<string>? Changed;

    /// <summary>The settings the plugin registered.</summary>
    public IReadOnlyList<SettingDefinition> Definitions => _definitions;

    /// <summary>The groups it registered for them.</summary>
    public IReadOnlyList<SettingGroup> Groups => _groups;

    /// <summary>
    /// A setting's value, or its default; setting it, to <c>null</c> for the default, is the user changing it.
    /// </summary>
    public string? this[string key]
    {
        get => _values.TryGetValue(key, out var value) ? value : _definitions.Find(definition => definition.Key == key)?.Default;
        set
        {
            if (value == null)
            {
                _values.Remove(key);
            }
            else
            {
                _values[key] = value;
            }
            Changed?.Invoke(key);
        }
    }

    /// <inheritdoc />
    public string? GetValue(string key) => this[key];

    internal void Define(IReadOnlyList<SettingDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (var definition in definitions)
        {
            _definitions.RemoveAll(known => known.Key == definition.Key);
            _definitions.Add(definition);
        }
    }

    internal void DefineGroup(SettingGroup group)
    {
        if (_groups.Exists(known => known.Key == group.Key))
        {
            throw new ArgumentException($"The group of settings {group.Key} is added already", nameof(group));
        }
        _groups.Add(group);
    }

    // Every setting's value as it would be with these
    internal Dictionary<string, string> With(IReadOnlyDictionary<string, string> changes)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var definition in _definitions)
        {
            if ((changes.TryGetValue(definition.Key, out var value) ? value : this[definition.Key]) is { } known)
            {
                values[definition.Key] = known;
            }
        }
        return values;
    }
}
