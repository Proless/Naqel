using System.Globalization;

namespace Naqel.Plugins.Testing;

/// <summary>
/// The entries of a plugin's lists in a test, of the kinds the plugin registered.
/// </summary>
public sealed class FakeEntries : IPluginEntries
{
    private readonly List<(string Kind, PluginEntry Entry)> _entries = [];
    private readonly List<EntryKind> _kinds = [];
    private int _added;

    /// <inheritdoc />
    public event Action<string>? Changed;

    internal IReadOnlyList<EntryKind> Kinds => _kinds;

    /// <summary>
    /// Adds an entry, as the user would, with its kind's defaults for the values not given.
    /// </summary>
    /// <param name="kind">The kind, which the plugin registered</param>
    /// <param name="name">The name the user gives it</param>
    /// <param name="values">Its settings' values, by key</param>
    /// <returns>The entry, as the plugin gets it</returns>
    /// <exception cref="ArgumentException">The plugin registered no such kind, or it has no such setting</exception>
    public PluginEntry Add(string kind, string name, IReadOnlyDictionary<string, string> values)
    {
        var entry = new PluginEntry((++_added).ToString(CultureInfo.InvariantCulture), name, Resolve(kind, values));
        _entries.Add((kind, entry));
        Changed?.Invoke(kind);
        return entry;
    }

    /// <summary>
    /// Removes an entry, as the user would.
    /// </summary>
    public void Remove(PluginEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (_entries.Find(known => known.Entry.Id == entry.Id) is { Kind: { } kind } found)
        {
            _entries.Remove(found);
            Changed?.Invoke(kind);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<PluginEntry> OfKind(string kind) => [.. _entries.Where(known => known.Kind == kind).Select(known => known.Entry)];

    internal void Define(EntryKind kind)
    {
        ArgumentNullException.ThrowIfNull(kind.Settings);
        if (_kinds.Exists(known => known.Kind == kind.Kind))
        {
            throw new ArgumentException($"The kind of entry {kind.Kind} is registered already", nameof(kind));
        }
        _kinds.Add(kind);
    }

    // Its values as the app gives them: with the defaults, and without those of settings that don't apply
    internal Dictionary<string, string> Resolve(string kind, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var settings = _kinds.Find(known => known.Kind == kind)?.Settings
            ?? throw new ArgumentException($"The plugin registered no kind of entry {kind}", nameof(kind));
        if (values.Keys.FirstOrDefault(key => !settings.Any(setting => setting.Key == key)) is { } unknown)
        {
            throw new ArgumentException($"The kind of entry {kind} has no setting {unknown}", nameof(values));
        }
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var setting in settings)
        {
            if (values.TryGetValue(setting.Key, out var value) || (value = setting.Default) != null)
            {
                all[setting.Key] = value;
            }
        }
        foreach (var setting in settings)
        {
            if (setting.VisibleWhen is { } condition && !(all.TryGetValue(condition.Key, out var other) && condition.Values.Contains(other, StringComparer.Ordinal)))
            {
                all.Remove(setting.Key);
            }
        }
        return all;
    }
}
