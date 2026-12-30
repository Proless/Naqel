using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// One plugin's entries, of the kinds it registered, as the store keeps them and the plugin reads them.
/// </summary>
internal sealed class PluginEntries(IReadOnlyList<StoredPluginEntry> stored) : IPluginEntries
{
    private readonly Lock _lock = new();
    private readonly List<StoredPluginEntry> _entries = [.. stored];
    private readonly List<EntryKind> _kinds = [];
    private readonly Dictionary<string, Action<IReadOnlyDictionary<string, string>>> _checks = new(StringComparer.Ordinal);

    public event Action<string>? Changed;

    public IReadOnlyList<EntryKind> Kinds
    {
        get
        {
            lock (_lock)
            {
                return [.. _kinds];
            }
        }
    }

    // Those of the kinds it registered, as one it no longer registers has nothing to show them
    public IReadOnlyList<StoredPluginEntry> Stored
    {
        get
        {
            lock (_lock)
            {
                return [.. _entries.Where(entry => _kinds.Exists(kind => kind.Kind == entry.Kind))];
            }
        }
    }

    public IReadOnlyList<PluginEntry> OfKind(string kind)
    {
        lock (_lock)
        {
            if (_kinds.Find(known => known.Kind == kind) is not { } definition)
            {
                return [];
            }
            return [.. _entries.Where(entry => entry.Kind == kind)
                .Select(entry => new PluginEntry(entry.Id, entry.Name, SettingValues.Resolve(definition.Settings, entry.AllValues())))];
        }
    }

    public void Define(EntryKind kind, Action<IReadOnlyDictionary<string, string>>? check)
    {
        lock (_lock)
        {
            if (_kinds.Exists(known => known.Kind == kind.Kind))
            {
                throw new ArgumentException($"The kind of entry {kind.Kind} is registered already", nameof(kind));
            }
            _kinds.Add(kind);
            if (check != null)
            {
                _checks[kind.Kind] = check;
            }
        }
    }

    public void Check(string kind, IReadOnlyDictionary<string, string> values)
    {
        Action<IReadOnlyDictionary<string, string>>? check;
        lock (_lock)
        {
            check = _checks.GetValueOrDefault(kind);
        }
        if (check != null)
        {
            PluginGuard.Run(check, "Entries.Check", () =>
            {
                check(values);
                return true;
            });
        }
    }

    public void Set(StoredPluginEntry entry)
    {
        lock (_lock)
        {
            var index = _entries.FindIndex(known => known.Id == entry.Id);
            if (index >= 0)
            {
                _entries[index] = entry;
            }
            else
            {
                _entries.Add(entry);
            }
        }
        Changed.Raise("Entries.Changed", entry.Kind);
    }

    public void Remove(string id)
    {
        StoredPluginEntry? removed;
        lock (_lock)
        {
            removed = _entries.Find(entry => entry.Id == id);
            _entries.RemoveAll(entry => entry.Id == id);
        }
        if (removed != null)
        {
            Changed.Raise("Entries.Changed", removed.Kind);
        }
    }
}
