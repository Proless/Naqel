using Naqel.Contracts;
using Naqel.Data;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Application;

internal sealed class LocationOperations(NaqelApp app) : ILocationOperations
{
    public Task<IReadOnlyList<LocationInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<LocationInfo>>([.. app.LocationEntries.Select(ToInfo)]);

    public Task<IReadOnlyList<StorageKindInfo>> ListKindsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<StorageKindInfo>>([.. app.PluginSet.StorageKinds.Select(kind => new StorageKindInfo(kind.Kind, kind.Title, kind.Settings)
        {
            PluginId = app.PluginIdOf(registrations => registrations.StorageKinds.Contains(kind))
        })]);

    public Task<LocationInfo> AddAsync(AddLocationRequest request, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        if (app.LocationEntries.Any(entry => entry.Stored.Name == request.Name))
        {
            throw ErrorMessages.Create(NaqelErrorCode.AlreadyExists, "locations.exists", ("name", request.Name));
        }
        var kind = app.PluginSet.StorageKinds.FirstOrDefault(kind => kind.Kind == request.Kind)
            ?? throw Errors.Invalid("locations.noKind", ("kind", request.Kind));
        var stored = Stored(request.Name, kind, request.Mode, request.Settings, kept: null);
        app.StorageLocations.Add(request.Name, Create(kind, stored), request.Mode);
        try
        {
            await app.Database.SaveLocationAsync(stored, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            app.StorageLocations.Remove(request.Name);
            throw;
        }
        var entry = new LocationEntry(stored, Problem: null, kind);
        app.SetLocationEntries([.. app.LocationEntries, entry]);
        app.Events.Publish(new LocationsChanged { Time = app.Now });
        return ToInfo(entry);
    }, cancellationToken);

    public Task<LocationInfo> UpdateAsync(string name, UpdateLocationRequest request, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        var known = app.LocationEntries.FirstOrDefault(entry => entry.Stored.Name == name) ?? throw Errors.NotFound("locations.notFound", ("name", name));
        var kind = app.PluginSet.StorageKinds.FirstOrDefault(kind => kind.Kind == known.Stored.Kind)
            ?? throw ErrorMessages.Create(NaqelErrorCode.InvalidState, "locations.unavailable", ("name", name), ("problem", known.Problem));
        var stored = Stored(name, kind, request.Mode, request.Settings, kept: known.Stored.Secrets);
        var storage = Create(kind, stored);
        await app.Database.SaveLocationAsync(stored, cancellationToken).ConfigureAwait(false);
        app.StorageLocations.Set(name, storage, stored.Mode);
        var entry = new LocationEntry(stored, Problem: null, kind);
        app.SetLocationEntries([.. app.LocationEntries.Select(each => each.Stored.Name == name ? entry : each)]);
        app.Events.Publish(new LocationsChanged { Time = app.Now });
        return ToInfo(entry);
    }, cancellationToken);

    // A location as it's kept from what the user gave, checked, with the defaults; a secret not given keeps its value,
    // and one given as empty, as any other value, is none
    private static StoredLocation Stored(string name, StorageKind kind, WriteMode mode, IReadOnlyDictionary<string, string> given, IReadOnlyDictionary<string, string>? kept)
    {
        ArgumentNullException.ThrowIfNull(given);
        var secret = kind.Settings.Where(definition => definition.Kind == SettingKind.Secret).Select(definition => definition.Key).ToHashSet(StringComparer.Ordinal);
        var values = new Dictionary<string, string>(given, StringComparer.Ordinal);
        if (kept != null)
        {
            values = values.Where(value => value.Value.Length > 0).ToDictionary(StringComparer.Ordinal);
            foreach (var (key, value) in kept)
            {
                if (secret.Contains(key) && !given.ContainsKey(key))
                {
                    values[key] = value;
                }
            }
        }
        SettingRules.CheckAll(kind.Settings, values);
        var settings = SettingValues.Resolve(kind.Settings, values);
        return new StoredLocation(name, kind.Kind)
        {
            Mode = mode,
            Settings = settings.Where(setting => !secret.Contains(setting.Key)).ToDictionary(StringComparer.Ordinal),
            Secrets = settings.Where(setting => secret.Contains(setting.Key)).ToDictionary(StringComparer.Ordinal)
        };
    }

    // The location's storage, made by its kind's plugin, which can refuse its settings
    private static IStorage Create(StorageKind kind, StoredLocation stored)
    {
        try
        {
            return kind.Create(AllSettings(stored));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw Errors.Invalid("locations.storageFailed", ("reason", ex.Message));
        }
    }

    public Task RemoveAsync(string name, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        if (app.LocationEntries.All(entry => entry.Stored.Name != name))
        {
            throw Errors.NotFound("locations.notFound", ("name", name));
        }
        await app.Database.DeleteLocationAsync(name, cancellationToken).ConfigureAwait(false);
        app.StorageLocations.Remove(name);
        app.SetLocationEntries([.. app.LocationEntries.Where(entry => entry.Stored.Name != name)]);
        app.Events.Publish(new LocationsChanged { Time = app.Now });
    }, cancellationToken);

    public Task<IReadOnlyList<LocationItem>> BrowseAsync(string name, string path = "", CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        path = (path ?? "").Trim('/');
        if (path.Length > 0 && !RelativePath.IsValid(path))
        {
            throw Errors.Invalid("locations.notAPath", ("path", path));
        }
        var entry = app.LocationEntries.FirstOrDefault(entry => entry.Stored.Name == name) ?? throw Errors.NotFound("locations.notFound", ("name", name));
        if (entry.Problem != null || app.StorageLocations.Find(name) is not { } location)
        {
            throw ErrorMessages.Create(NaqelErrorCode.InvalidState, "locations.unavailable", ("name", name), ("problem", entry.Problem));
        }
        var items = new List<LocationItem>();
        await foreach (var item in location.Storage.ListAsync(path, recursive: false, cancellationToken).ConfigureAwait(false))
        {
            items.Add(new LocationItem(item.Name, item.Path, item.IsFolder, StorageLocations.UriOf(name, item.Path, item.IsFolder))
            {
                Size = item.IsFolder ? null : item.Size,
                Modified = item.Modified
            });
        }
        return (IReadOnlyList<LocationItem>)[.. items.OrderBy(item => !item.IsFolder).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)];
    });

    internal static Dictionary<string, string> AllSettings(StoredLocation stored)
    {
        var all = new Dictionary<string, string>(stored.Settings, StringComparer.Ordinal);
        foreach (var (key, value) in stored.Secrets)
        {
            all[key] = value;
        }
        return all;
    }

    private static LocationInfo ToInfo(LocationEntry entry) => new(entry.Stored.Name, entry.Stored.Kind, StorageLocations.UriOf(entry.Stored.Name))
    {
        Mode = entry.Stored.Mode,
        Settings = entry.Stored.Settings,
        Secrets = [.. entry.Stored.Secrets.Where(secret => secret.Value.Length > 0).Select(secret => secret.Key)],
        Available = entry.Problem == null,
        Problem = entry.Problem
    };
}
