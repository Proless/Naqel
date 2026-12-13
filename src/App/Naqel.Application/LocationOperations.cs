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
        SettingRules.CheckAll(kind.Settings, request.Settings);
        var settings = WithDefaults(kind, request.Settings);

        IStorage storage;
        try
        {
            storage = kind.Create(settings);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw Errors.Invalid("locations.storageFailed", ("reason", ex.Message));
        }
        app.StorageLocations.Add(request.Name, storage, request.Mode);

        var secret = kind.Settings.Where(definition => definition.Kind == SettingKind.Secret).Select(definition => definition.Key).ToHashSet(StringComparer.Ordinal);
        var stored = new StoredLocation(request.Name, request.Kind)
        {
            Mode = request.Mode,
            Settings = settings.Where(setting => !secret.Contains(setting.Key)).ToDictionary(StringComparer.Ordinal),
            Secrets = settings.Where(setting => secret.Contains(setting.Key)).ToDictionary(StringComparer.Ordinal)
        };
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

    private static Dictionary<string, string> WithDefaults(StorageKind kind, IReadOnlyDictionary<string, string> values)
    {
        var settings = new Dictionary<string, string>(values, StringComparer.Ordinal);
        foreach (var definition in kind.Settings.Where(definition => definition.Default != null && !settings.ContainsKey(definition.Key)))
        {
            settings[definition.Key] = definition.Default!;
        }
        return settings;
    }

    private static LocationInfo ToInfo(LocationEntry entry) => new(entry.Stored.Name, entry.Stored.Kind, StorageLocations.UriOf(entry.Stored.Name))
    {
        Mode = entry.Stored.Mode,
        Settings = entry.Stored.Settings,
        Available = entry.Problem == null,
        Problem = entry.Problem
    };
}
