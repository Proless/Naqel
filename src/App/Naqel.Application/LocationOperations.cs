using Naqel.Contracts;
using Naqel.Data;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;
using Naqel.Streams;

namespace Naqel.Application;

internal sealed class LocationOperations(NaqelApp app) : ILocationOperations
{
    // How long trying a location may take
    private static readonly TimeSpan TestTime = TimeSpan.FromSeconds(30);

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
        var stored = await StoredAsync(request.Name, kind, request.Mode, request.Settings, kept: null, cancellationToken).ConfigureAwait(false);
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
        var stored = await StoredAsync(name, kind, request.Mode, request.Settings, kept: known.Stored.Secrets, cancellationToken).ConfigureAwait(false);
        var storage = Create(kind, stored);
        await app.Database.SaveLocationAsync(stored, cancellationToken).ConfigureAwait(false);
        app.StorageLocations.Set(name, storage, stored.Mode);
        var entry = new LocationEntry(stored, Problem: null, kind);
        app.SetLocationEntries([.. app.LocationEntries.Select(each => each.Stored.Name == name ? entry : each)]);
        app.Events.Publish(new LocationsChanged { Time = app.Now });
        return ToInfo(entry);
    }, cancellationToken);

    // A location as it's kept from what the user gave, checked, with the defaults, and made ready by its kind; a secret
    // not given keeps its value, and one given as empty, as any other value, is none
    private static async Task<StoredLocation> StoredAsync(string name, StorageKind kind, WriteMode mode, IReadOnlyDictionary<string, string> given,
        IReadOnlyDictionary<string, string>? kept, CancellationToken cancellationToken, bool prepare = true)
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
        IReadOnlyDictionary<string, string> settings = SettingValues.Resolve(kind.Settings, values);
        if (prepare && kind.Prepare != null)
        {
            try
            {
                var prepared = await kind.Prepare(settings, cancellationToken).ConfigureAwait(false);
                settings = prepared.Where(setting => kind.Settings.Any(definition => definition.Key == setting.Key)).ToDictionary(StringComparer.Ordinal);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw Errors.Invalid("locations.storageFailed", ("reason", ex.Message));
            }
        }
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

    public Task<LocationTest> TestAsync(string name, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        var location = Available(name);
        return await TryAsync(location.Storage, cancellationToken).ConfigureAwait(false);
    });

    public Task<LocationTest> TestSettingsAsync(TestLocationRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        var kind = app.PluginSet.StorageKinds.FirstOrDefault(kind => kind.Kind == request.Kind)
            ?? throw Errors.Invalid("locations.noKind", ("kind", request.Kind));
        IReadOnlyDictionary<string, string>? kept = null;
        if (request.Name is { } name)
        {
            kept = (app.LocationEntries.FirstOrDefault(entry => entry.Stored.Name == name) ?? throw Errors.NotFound("locations.notFound", ("name", name))).Stored.Secrets;
        }
        // As it's typed, not made ready, which a storage that can be tried doesn't need
        var storage = Create(kind, await StoredAsync(request.Name ?? "", kind, WriteMode.Overwrite, request.Settings, kept, cancellationToken, prepare: false).ConfigureAwait(false));
        try
        {
            return await TryAsync(storage, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            (storage as IDisposable)?.Dispose();
        }
    });

    // Lists the storage's folder, if it's there yet, then writes a file and deletes it again, where the storage can
    // delete, so nothing's left; each step that fails says why, in the storage's words
    private static async Task<LocationTest> TryAsync(IStorage storage, CancellationToken cancellationToken)
    {
        using var time = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        time.CancelAfter(TestTime);
        try
        {
            try
            {
                if (await storage.GetAsync("", time.Token).ConfigureAwait(false) is { IsFolder: true })
                {
                    await foreach (var _ in storage.ListAsync("", recursive: false, time.Token).ConfigureAwait(false))
                    {
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw ErrorMessages.Create(NaqelErrorCode.Failed, "locations.readFailed", ex, ("reason", ReasonOf(ex)));
            }
            if (storage is not IStorageDelete deleting)
            {
                return new LocationTest(Written: false);
            }
            try
            {
                var path = $".naqel-test-{Guid.NewGuid():N}";
                using var content = new MemoryStream("Naqel tried writing here, and deletes this file again"u8.ToArray());
                await Transfer.From(StreamSource.From(content, path)).To(storage.OpenWrite(path, WriteMode.Fail, null))
                    .WithMaxConnections(1).WithRetry(RetryPolicy.None).RunAsync(cancellationToken: time.Token).ConfigureAwait(false);
                var written = await storage.GetAsync(path, time.Token).ConfigureAwait(false)
                    ?? throw new TransferException("the file written isn't there", TransferErrorKind.NotFound, side: TransferSide.Target);
                await deleting.DeleteAsync(written, time.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw ErrorMessages.Create(NaqelErrorCode.Failed, "locations.writeFailed", ex, ("reason", ReasonOf(ex)));
            }
            return new LocationTest(Written: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw ErrorMessages.Create(NaqelErrorCode.Failed, "locations.testTimedOut", ("seconds", (int)TestTime.TotalSeconds));
        }
    }

    // The location, kept and working
    private StorageLocation Available(string name)
    {
        var entry = app.LocationEntries.FirstOrDefault(entry => entry.Stored.Name == name) ?? throw Errors.NotFound("locations.notFound", ("name", name));
        return entry.Problem == null && app.StorageLocations.Find(name) is { } location
            ? location
            : throw ErrorMessages.Create(NaqelErrorCode.InvalidState, "locations.unavailable", ("name", name), ("problem", entry.Problem));
    }

    private static string ReasonOf(Exception error) => error is TransferFailedException failed ? failed.Error.Message : error.Message;

    public Task<LocationSpace> GetSpaceAsync(string name, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        var location = Available(name);
        if (location.Storage is not IStorageSpace storage)
        {
            return new LocationSpace();
        }
        StorageSpace? space;
        try
        {
            space = await storage.GetSpaceAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw ErrorMessages.Create(NaqelErrorCode.Failed, "locations.spaceFailed", ex, ("reason", ReasonOf(ex)));
        }
        return new LocationSpace { Available = space?.Available, Total = space?.Total };
    });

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
        var location = Available(name);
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
