namespace Naqel.Manager;

/// <summary>
/// Entries kept in memory only, for tests and hosts without a database.
/// </summary>
public sealed class MemoryPluginEntryStore : IPluginEntryStore
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, List<StoredPluginEntry>> _plugins = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<IReadOnlyList<StoredPluginEntry>> GetAllAsync(string pluginId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<StoredPluginEntry>>(_plugins.TryGetValue(pluginId, out var entries) ? [.. entries] : []);
        }
    }

    /// <inheritdoc />
    public Task SaveAsync(string pluginId, StoredPluginEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_lock)
        {
            if (!_plugins.TryGetValue(pluginId, out var entries))
            {
                entries = [];
                _plugins[pluginId] = entries;
            }
            var index = entries.FindIndex(known => known.Id == entry.Id);
            if (index >= 0)
            {
                entries[index] = entry;
            }
            else
            {
                entries.Add(entry);
            }
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveAsync(string pluginId, string id, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_plugins.TryGetValue(pluginId, out var entries))
            {
                entries.RemoveAll(entry => entry.Id == id);
            }
        }
        return Task.CompletedTask;
    }
}
