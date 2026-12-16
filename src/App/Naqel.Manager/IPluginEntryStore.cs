namespace Naqel.Manager;

/// <summary>
/// Where the entries of the plugins' lists are kept, by plugin id, in the order they were added.
/// </summary>
public interface IPluginEntryStore
{
    /// <summary>A plugin's entries, of every kind, in the order they were added.</summary>
    Task<IReadOnlyList<StoredPluginEntry>> GetAllAsync(string pluginId, CancellationToken cancellationToken);

    /// <summary>Adds an entry, or replaces the one with its id, keeping its place.</summary>
    Task SaveAsync(string pluginId, StoredPluginEntry entry, CancellationToken cancellationToken);

    /// <summary>Removes an entry, if there is one with that id.</summary>
    Task RemoveAsync(string pluginId, string id, CancellationToken cancellationToken);
}
