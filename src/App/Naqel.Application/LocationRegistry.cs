using Naqel.Data;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Application;

/// <summary>
/// The storage locations as they're kept, and the storage of each that works, made by the plugin that offers its kind.
/// </summary>
/// <param name="database">Where they're kept</param>
/// <param name="storages">The storages, which the transfers read from and save to</param>
/// <param name="kinds">The kinds of storage the plugins offer now</param>
internal sealed class LocationRegistry(NaqelDatabase database, StorageLocations storages, Func<IReadOnlyList<StorageKind>> kinds)
{
    private volatile IReadOnlyList<LocationEntry> _entries = [];

    /// <summary>The locations, in the order they were added.</summary>
    public IReadOnlyList<LocationEntry> Entries => _entries;

    /// <summary>The location called <paramref name="name"/>, or <c>null</c>.</summary>
    public LocationEntry? Find(string name) => _entries.FirstOrDefault(entry => entry.Stored.Name == name);

    /// <summary>The kind of storage called <paramref name="kind"/>, or <c>null</c> where no plugin offers it now.</summary>
    public StorageKind? KindOf(string kind) => kinds().FirstOrDefault(known => known.Kind == kind);

    /// <summary>The storage of a location that works, or <c>null</c>.</summary>
    public StorageLocation? StorageOf(LocationEntry entry) => entry.Problem == null ? storages.Find(entry.Stored.Name) : null;

    /// <summary>Reads the locations kept, and makes their storages, as Naqel starts.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        _entries = [.. (await database.LoadLocationsAsync(cancellationToken).ConfigureAwait(false)).Select(stored => new LocationEntry(stored, Problem: null))];
        Refresh();
    }

    /// <summary>
    /// Makes each location's storage through the plugin that offers its kind now: as Naqel starts, and whenever a plugin
    /// loads or unloads. A location whose kind no plugin offers, or whose storage can't be made, stays kept and listed, and
    /// works again once its plugin is back.
    /// </summary>
    /// <returns>Whether a location changed</returns>
    public bool Refresh()
    {
        var changed = false;
        var entries = new List<LocationEntry>();
        foreach (var entry in _entries)
        {
            var stored = entry.Stored;
            var kind = KindOf(stored.Kind);
            if (kind != null && kind == entry.Kind)
            {
                entries.Add(entry);
                continue;
            }
            changed = true;
            storages.Remove(stored.Name);
            if (kind == null)
            {
                entries.Add(new LocationEntry(stored, $"{stored.Kind} storage isn't available. Install a plugin that provides it"));
                continue;
            }
            try
            {
                storages.Add(stored.Name, PluginGuard.Run(kind.Create, "StorageKind.Create", () => kind.Create(stored.AllSettings())), stored.MaxActiveTransfers);
                entries.Add(new LocationEntry(stored, Problem: null, kind));
            }
#pragma warning disable CA1031 // A plugin's storage can fail in any way; the location is listed with why
            catch (Exception ex)
#pragma warning restore CA1031
            {
                entries.Add(new LocationEntry(stored, $"Couldn't set up the storage: {ex.Message}"));
            }
        }
        _entries = entries;
        return changed;
    }

    /// <summary>Keeps a new location.</summary>
    /// <param name="stored">The location</param>
    /// <param name="kind">Its kind</param>
    /// <param name="storage">Its storage</param>
    /// <param name="cancellationToken">Stops keeping it, which leaves nothing of it</param>
    public async Task<LocationEntry> AddAsync(StoredLocation stored, StorageKind kind, IStorage storage, CancellationToken cancellationToken)
    {
        storages.Add(stored.Name, storage, stored.MaxActiveTransfers);
        try
        {
            await database.SaveLocationAsync(stored, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            storages.Remove(stored.Name);
            throw;
        }
        var entry = new LocationEntry(stored, Problem: null, kind);
        _entries = [.. _entries, entry];
        return entry;
    }

    /// <summary>Keeps a location's new settings, with the storage they make; the parameters are those of <see cref="AddAsync"/>.</summary>
    public async Task<LocationEntry> UpdateAsync(StoredLocation stored, StorageKind kind, IStorage storage, CancellationToken cancellationToken)
    {
        await database.SaveLocationAsync(stored, cancellationToken).ConfigureAwait(false);
        storages.Set(stored.Name, storage, stored.MaxActiveTransfers);
        var entry = new LocationEntry(stored, Problem: null, kind);
        _entries = [.. _entries.Select(each => each.Stored.Name == stored.Name ? entry : each)];
        return entry;
    }

    /// <summary>Forgets a location; what's saved in it stays.</summary>
    public async Task RemoveAsync(string name, CancellationToken cancellationToken)
    {
        await database.DeleteLocationAsync(name, cancellationToken).ConfigureAwait(false);
        storages.Remove(name);
        _entries = [.. _entries.Where(entry => entry.Stored.Name != name)];
    }
}

/// <summary>
/// A storage location as kept, and why it isn't available, if it isn't, or the kind its storage was made with.
/// </summary>
internal sealed record LocationEntry(StoredLocation Stored, string? Problem, StorageKind? Kind = null);

/// <summary>
/// The settings of a location as its storage gets them.
/// </summary>
internal static class StoredLocationExtensions
{
    /// <summary>Its settings and its secrets together.</summary>
    public static Dictionary<string, string> AllSettings(this StoredLocation stored) =>
        stored.Settings.Where(setting => !stored.Secrets.ContainsKey(setting.Key)).Concat(stored.Secrets).ToDictionary(StringComparer.Ordinal);
}
