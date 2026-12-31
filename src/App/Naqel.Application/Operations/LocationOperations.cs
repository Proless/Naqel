using Naqel.Contracts;
using Naqel.Data;
using Naqel.Files;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;
using Naqel.Streams;

namespace Naqel.Application;

internal sealed class LocationOperations(NaqelApp app) : ILocationOperations
{
    // The first location, which Naqel makes itself

    // How long trying a location may take
    private static readonly TimeSpan TestTime = TimeSpan.FromSeconds(30);

    private LocationRegistry Registry => app.LocationRegistry;

    public Task<IReadOnlyList<LocationInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<LocationInfo>>([.. Registry.Entries.Select(ToInfo)]);

    public Task<IReadOnlyList<StorageKindInfo>> ListKindsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<StorageKindInfo>>([.. app.PluginSet.StorageKinds.Select(kind => new StorageKindInfo(kind.Kind, kind.Title, kind.Settings)
        {
            PluginId = app.PluginIdOf(registrations => registrations.StorageKinds.Contains(kind))
        })]);

    public Task<LocationInfo> AddAsync(AddLocationRequest request, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        var title = CheckedTitle(request.Title ?? request.Name, of: null);
        var name = request.Name ?? LocationNames.From(title, IsTaken);
        if (IsTaken(name))
        {
            throw ErrorMessages.Create(NaqelErrorCode.AlreadyExists, "locations.exists", ("name", name));
        }
        var kind = Registry.KindOf(request.Kind)
            ?? throw Errors.Invalid("locations.noKind", ("kind", request.Kind));
        var stored = await StoredAsync(name, kind, request.Settings, kept: null, cancellationToken).ConfigureAwait(false) with { Title = title, MaxActiveTransfers = CheckedLimit(request.MaxActiveTransfers) };
        var entry = await Registry.AddAsync(stored, kind, Create(kind, stored), cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new LocationsChanged { Time = app.Now });
        return ToInfo(entry);
    }, cancellationToken);

    public Task<LocationInfo> UpdateAsync(string name, UpdateLocationRequest request, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        var known = Registry.Find(name) ?? throw Errors.NotFound("locations.notFound", ("name", name));
        var kind = Registry.KindOf(known.Stored.Kind)
            ?? throw ErrorMessages.Create(NaqelErrorCode.InvalidState, "locations.unavailable", ("name", known.Stored.Title), ("problem", known.Problem));
        var title = request.Title is { } given ? CheckedTitle(given, of: name) : known.Stored.Title;
        var stored = await StoredAsync(name, kind, request.Settings, kept: new KeptSettings(known.Stored.Settings, known.Stored.Secrets), cancellationToken).ConfigureAwait(false) with { Title = title, MaxActiveTransfers = CheckedLimit(request.MaxActiveTransfers) };
        var entry = await Registry.UpdateAsync(stored, kind, Create(kind, stored), cancellationToken).ConfigureAwait(false);
        if (stored.MaxActiveTransfers != known.Stored.MaxActiveTransfers)
        {
            // More may start now
            await app.Manager.CheckQueueAsync(cancellationToken).ConfigureAwait(false);
        }
        app.Events.Publish(new LocationsChanged { Time = app.Now });
        return ToInfo(entry);
    }, cancellationToken);

    private static int? CheckedLimit(int? most) => most < 0 ? throw Errors.Invalid("settings.negativeLimit") : most;

    private string TitleOf(string name) => Registry.Find(name)?.Stored.Title ?? name;

    private bool IsTaken(string name) => name == StoredFiles.Location || Registry.Find(name) != null || app.StorageLocations.Find(name)?.Storage is DeviceStorage;

    // What the user calls a location, which tells it from the others wherever they're listed
    private string CheckedTitle(string? title, string? of)
    {
        title = title?.Trim();
        if (string.IsNullOrEmpty(title))
        {
            throw Errors.Invalid("locations.noTitle");
        }
        return Registry.Entries.Any(entry => entry.Stored.Name != of && string.Equals(entry.Stored.Title, title, StringComparison.OrdinalIgnoreCase))
            ? throw ErrorMessages.Create(NaqelErrorCode.AlreadyExists, "locations.exists", ("name", title))
            : title;
    }

    // A location as it's kept from what the user gave, checked, with the defaults, and made ready by its kind; a secret
    // not given keeps its value, and one given as empty, as any other value, is none
    private static async Task<StoredLocation> StoredAsync(string name, StorageKind kind, IReadOnlyDictionary<string, string> given,
        KeptSettings? kept, CancellationToken cancellationToken)
    {
        var values = SettingRules.WithKeptSecrets(kind.Settings, given, kept);
        SettingRules.CheckAll(kind.Settings, values);
        IReadOnlyDictionary<string, string> settings = SettingValues.Resolve(kind.Settings, values);
        if (kind.Prepare != null)
        {
            try
            {
                var prepared = await kind.Prepare(settings, cancellationToken).ConfigureAwait(false);
                settings = prepared.Where(setting => kind.Settings.Any(definition => definition.Key == setting.Key)).ToDictionary(StringComparer.Ordinal);
            }
            catch (SettingConfirmationException ex) when (kind.Settings.FirstOrDefault(definition => definition.Key == ex.Key) is { } setting)
            {
                throw Errors.Invalid("locations.confirmSetting", ("title", setting.Title), ("setting", ex.Key), ("value", ex.Value));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw Errors.Invalid("locations.storageFailed", ("reason", ex.Message));
            }
        }
        var (shown, secrets) = SettingRules.Split(kind.Settings, settings);
        return new StoredLocation(name, kind.Kind) { Settings = shown, Secrets = secrets };
    }

    // The location's storage, made by its kind's plugin, which can refuse its settings
    private static IStorage Create(StorageKind kind, StoredLocation stored)
    {
        try
        {
            return PluginGuard.Run(kind.Create, "StorageKind.Create", () => kind.Create(stored.AllSettings()));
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
        // Whoever tries it wants to know how it is now, such as after mounting its share
        app.Details.Forget(location.Storage);
        await ThrowIfMissingAsync(location, cancellationToken).ConfigureAwait(false);
        // Transfers that wait for it go on now, not only once it's looked at again
        await app.Manager.CheckQueueAsync(cancellationToken).ConfigureAwait(false);
        return await TryAsync(location.Storage, cancellationToken).ConfigureAwait(false);
    });

    public Task<LocationTest> TestSettingsAsync(TestLocationRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        var kind = Registry.KindOf(request.Kind)
            ?? throw Errors.Invalid("locations.noKind", ("kind", request.Kind));
        KeptSettings? kept = null;
        if (request.Name is { } name)
        {
            var stored = (Registry.Find(name) ?? throw Errors.NotFound("locations.notFound", ("name", name))).Stored;
            kept = new KeptSettings(stored.Settings, stored.Secrets);
        }
        // Made ready as to be kept, so nothing is signed in to that the user hasn't confirmed
        var storage = Create(kind, await StoredAsync(request.Name ?? "", kind, request.Settings, kept, cancellationToken).ConfigureAwait(false));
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

    // The first location, made once, on the first start that can make it, and the default unless one is set
    internal async Task MakeDefaultAsync(string? folder, string name, CancellationToken cancellationToken)
    {
        if (folder == null || await app.AppSettings.IsDefaultLocationMadeAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }
        if (Registry.Find(name) == null)
        {
            try
            {
                Directory.CreateDirectory(folder);
                await AddAsync(new AddLocationRequest(name, NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = Path.GetFullPath(folder) } }, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NaqelException)
            {
                // Tried again on the next start
                System.Diagnostics.Trace.TraceWarning($"The location {name} couldn't be made at {folder}: {ex.Message}");
                return;
            }
        }
        if (app.AppSettings.Current.DefaultDestination == null)
        {
            await app.Settings.SetAsync(app.AppSettings.Current with { DefaultDestination = StorageLocations.UriOf(name) }, cancellationToken).ConfigureAwait(false);
        }
        await app.AppSettings.SetDefaultLocationMadeAsync(cancellationToken).ConfigureAwait(false);
    }

    // The location, kept and working
    private StorageLocation Available(string name)
    {
        var entry = Registry.Find(name) ?? throw Errors.NotFound("locations.notFound", ("name", name));
        return Registry.StorageOf(entry) ?? throw ErrorMessages.Create(NaqelErrorCode.InvalidState, "locations.unavailable", ("name", entry.Stored.Title), ("problem", entry.Problem));
    }

    // The same, with what holds it there, so nothing's done on the disk below a share that isn't mounted
    private async Task<StorageLocation> ReadyAsync(string name, CancellationToken cancellationToken)
    {
        var location = Available(name);
        await ThrowIfMissingAsync(location, cancellationToken).ConfigureAwait(false);
        return location;
    }

    private async Task ThrowIfMissingAsync(StorageLocation location, CancellationToken cancellationToken)
    {
        if (await app.MissingAsync(location, fresh: true, cancellationToken).ConfigureAwait(false) is { } missing)
        {
            throw missing.For(TitleOf(location.Name));
        }
    }

    private static string ReasonOf(Exception error) => error is TransferFailedException failed ? failed.Error.Message : error.Message;

    public Task<LocationDetails> GetDetailsAsync(string name, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        var location = Available(name);
        if (await app.MissingAsync(location, fresh: true, cancellationToken).ConfigureAwait(false) is { } missing)
        {
            // Its folder's, not what the disk below it has room for
            return new LocationDetails { Path = (location.Storage as FileStorage)?.Root, Missing = missing.Backend, Silent = missing.Silent };
        }
        try
        {
            return await app.Details.OfAsync(location.Storage, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw ErrorMessages.Create(NaqelErrorCode.Failed, "locations.detailsFailed", ex, ("reason", ReasonOf(ex)));
        }
    });

    public Task<LocationDetails> UseWithoutMountAsync(string name, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        var location = Available(name);
        await app.Mounts.ForgetAsync(name, cancellationToken).ConfigureAwait(false);
        await app.WorkFolder.ForgetMountAsync(location.Storage, cancellationToken).ConfigureAwait(false);
        app.Details.Forget(location.Storage);
        // What's there now is what it's on from here on
        var details = await GetDetailsAsync(name, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new LocationsChanged { Time = app.Now });
        await app.Manager.CheckQueueAsync(cancellationToken).ConfigureAwait(false);
        return details;
    });

    public Task RemoveAsync(string name, CancellationToken cancellationToken = default) => app.ChangeAsync(async () =>
    {
        if (Registry.Find(name) == null)
        {
            throw Errors.NotFound("locations.notFound", ("name", name));
        }
        var removed = app.StorageLocations.Find(name);
        await Registry.RemoveAsync(name, cancellationToken).ConfigureAwait(false);
        await app.Mounts.ForgetAsync(name, cancellationToken).ConfigureAwait(false);
        if (removed != null)
        {
            await app.WorkFolder.ForgetMountAsync(removed.Storage, cancellationToken).ConfigureAwait(false);
        }
        app.Events.Publish(new LocationsChanged { Time = app.Now });
    }, cancellationToken);

    public Task<IReadOnlyList<LocationItem>> BrowseAsync(string name, string path = "", CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        path = PathOf(path ?? "");
        var location = await ReadyAsync(name, cancellationToken).ConfigureAwait(false);
        var items = new List<LocationItem>();
        // A location's own folder is made with the first thing saved there, and is empty until then
        if (path.Length == 0 && await location.Storage.GetAsync("", cancellationToken).ConfigureAwait(false) == null)
        {
            return items;
        }
        await foreach (var item in location.Storage.ListAsync(path, recursive: false, cancellationToken).ConfigureAwait(false))
        {
            if (!StorageLocations.IsNaqels(item.Path))
            {
                items.Add(ToItem(name, item));
            }
        }
        return (IReadOnlyList<LocationItem>)[.. items.OrderBy(item => !item.IsFolder).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)];
    });

    public Task<LocationItem> CreateFolderAsync(string name, string path, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        path = PathOf(path, needed: true);
        if ((await ReadyAsync(name, cancellationToken).ConfigureAwait(false)).Storage is not IStorageFolders storage)
        {
            throw ErrorMessages.Create(NaqelErrorCode.NotSupported, "locations.cantCreateFolders", ("name", TitleOf(name)));
        }
        return ToItem(name, await StoredAsync(path, () => storage.CreateFolderAsync(path, cancellationToken)).ConfigureAwait(false));
    });

    public Task<LocationItem> MoveAsync(string name, MoveItemRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(request);
        var (storage, moves) = await MovingAsync(name, cancellationToken).ConfigureAwait(false);
        var from = PathOf(request.Path, needed: true);
        var to = PathOf(request.To, needed: true);
        if (to.StartsWith(from + "/", StringComparison.Ordinal))
        {
            throw Errors.Invalid("locations.intoItself", ("path", from));
        }
        var item = await FindAsync(storage, name, from, cancellationToken).ConfigureAwait(false);
        return ToItem(name, item.Path == to ? item : await MoveAsync(name, moves, item, to, deleting: false, cancellationToken).ConfigureAwait(false));
    });

    public Task<TrashedItem> TrashAsync(string name, string path, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        var (storage, moves) = await MovingAsync(name, cancellationToken).ConfigureAwait(false);
        if (storage is not IStorageDelete)
        {
            throw ErrorMessages.Create(NaqelErrorCode.NotSupported, "locations.cantDelete", ("name", TitleOf(name)));
        }
        var item = await FindAsync(storage, name, PathOf(path, needed: true), cancellationToken).ConfigureAwait(false);
        var trashed = Trash.PathFor(item.Path, app.Now);
        var moved = await MoveAsync(name, moves, item, trashed, deleting: true, cancellationToken).ConfigureAwait(false);
        return new TrashedItem(trashed.Split('/')[1], item.Name, item.Path, item.IsFolder, app.Now) { Size = item.IsFolder ? null : moved.Size };
    });

    public Task<IReadOnlyList<TrashedItem>> ListTrashAsync(string name, CancellationToken cancellationToken = default) => Errors.Guard(() =>
    {
        ArgumentNullException.ThrowIfNull(name);
        return Trash.ListAsync(Available(name).Storage, cancellationToken);
    });

    public Task<LocationItem> RestoreAsync(string name, string trashedId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        var (storage, moves) = await MovingAsync(name, cancellationToken).ConfigureAwait(false);
        var (item, trashed) = await TrashedAsync(storage, trashedId, cancellationToken).ConfigureAwait(false);
        var restored = await MoveAsync(name, moves, item, trashed.Path, deleting: false, cancellationToken).ConfigureAwait(false);
        // The folders it was in, there, are empty now
        await DeleteAsync(storage, $"{StorageLocations.TrashFolder}/{trashed.Id}", CancellationToken.None).ConfigureAwait(false);
        return ToItem(name, restored);
    });

    public Task DeleteTrashedAsync(string name, string trashedId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        var storage = (await ReadyAsync(name, cancellationToken).ConfigureAwait(false)).Storage;
        var (_, trashed) = await TrashedAsync(storage, trashedId, cancellationToken).ConfigureAwait(false);
        await DeleteAsync(storage, $"{StorageLocations.TrashFolder}/{trashed.Id}", cancellationToken).ConfigureAwait(false);
        app.Details.Forget(storage);
        return true;
    });

    public Task EmptyTrashAsync(string name, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        var storage = (await ReadyAsync(name, cancellationToken).ConfigureAwait(false)).Storage;
        await DeleteAsync(storage, StorageLocations.TrashFolder, cancellationToken).ConfigureAwait(false);
        app.Details.Forget(storage);
        return true;
    });

    public Task<LocationContent> OpenReadAsync(string name, string path = "", CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        path = PathOf(path);
        var storage = (await ReadyAsync(name, cancellationToken).ConfigureAwait(false)).Storage;
        var item = path.Length > 0 ? await FindAsync(storage, name, path, cancellationToken).ConfigureAwait(false) : null;
        return await StoredAsync(path, () => item is { IsFolder: false }
            ? app.Reader.OpenFileAsync(storage, item, cancellationToken)
            : app.Reader.OpenFolderAsync(storage, item?.Path ?? "", item?.Name ?? TitleOf(name), cancellationToken)).ConfigureAwait(false);
    });

    public Task<LocationArchive> CreateArchiveAsync(string name, CreateArchiveRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(request);
        if (Registry.Find(name) == null)
        {
            throw Errors.NotFound("locations.notFound", ("name", name));
        }
        if (request.Paths is not { Count: > 0 } paths)
        {
            throw Errors.Invalid("locations.nothingSelected");
        }
        var archive = await app.Archives.CreateAsync(name, [.. paths.Select(path => PathOf(path, needed: true))]).ConfigureAwait(false);
        return new LocationArchive(archive.Id, archive.Paths);
    });

    public Task<LocationContent> OpenArchiveAsync(string name, string archiveId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        var storage = (await ReadyAsync(name, cancellationToken).ConfigureAwait(false)).Storage;
        var archive = await app.Archives.GetAsync(name, archiveId).ConfigureAwait(false);
        return await StoredAsync(archive.Paths[0], () => app.Reader.OpenArchiveAsync(storage, archive.Paths, TitleOf(name), cancellationToken)).ConfigureAwait(false);
    });

    public Task<LocationUpload> CreateUploadAsync(string name, CreateUploadRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(request);
        var path = PathOf(request.Path, needed: true);
        if (request.Length < 0)
        {
            throw Errors.Invalid("locations.uploadLength", ("path", path));
        }
        if (!Enum.IsDefined(request.Mode))
        {
            throw Errors.Invalid("settings.writeMode");
        }
        var location = await ReadyAsync(name, cancellationToken).ConfigureAwait(false);
        return (await StoredAsync(path, () => app.Uploads.CreateAsync(location, path, request.Length, request.Mode, cancellationToken)).ConfigureAwait(false)).About;
    });

    public Task<LocationUpload> GetUploadAsync(string name, string uploadId, CancellationToken cancellationToken = default) => Errors.Guard(() =>
        Task.FromResult(UploadOf(name, uploadId).About));

    public Task<LocationUpload> WriteUploadAsync(string name, string uploadId, long offset, Stream content, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(content);
        var upload = UploadOf(name, uploadId);
        var storage = (await ReadyAsync(name, cancellationToken).ConfigureAwait(false)).Storage;
        return await StoredAsync(upload.Path, async () =>
        {
            await upload.WriteAsync(storage, offset, content, cancellationToken).ConfigureAwait(false);
            return upload.About;
        }).ConfigureAwait(false);
    });

    public Task<LocationItem> CompleteUploadAsync(string name, string uploadId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        var upload = UploadOf(name, uploadId);
        var storage = (await ReadyAsync(name, cancellationToken).ConfigureAwait(false)).Storage;
        var item = await StoredAsync(upload.Path, () => app.Uploads.CompleteAsync(upload, storage, path => DescribeAsync(storage, path), cancellationToken)).ConfigureAwait(false);
        app.Details.Forget(storage);
        return item;

        // The file has its name, whether the storage says more about it or not
        async Task<LocationItem> DescribeAsync(IStorage storage, string path)
        {
            StorageItem? item = null;
            try
            {
                item = await storage.GetAsync(path, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TransferException)
            {
            }
            return ToItem(name, item ?? new StorageItem(path, path[(path.LastIndexOf('/') + 1)..], IsFolder: false) { Size = upload.About.Length });
        }
    });

    public Task CancelUploadAsync(string name, string uploadId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        var upload = UploadOf(name, uploadId);
        var storage = (await ReadyAsync(name, cancellationToken).ConfigureAwait(false)).Storage;
        await StoredAsync(upload.Path, async () =>
        {
            await app.Uploads.CancelAsync(upload, storage, cancellationToken).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
        app.Details.Forget(storage);
        return true;
    });

    private Upload UploadOf(string name, string id)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Registry.Find(name) == null ? throw Errors.NotFound("locations.notFound", ("name", name)) : app.Uploads.Get(name, id);
    }

    // Whether there's still such a location, and its storage while that's there
    internal async Task<(bool Exists, IStorage? Storage)> FindStorageAsync(string name, CancellationToken cancellationToken)
    {
        if (Registry.Find(name) is not { } entry)
        {
            return (false, null);
        }
        return (true, Registry.StorageOf(entry) is { } location && await app.MissingAsync(location, fresh: true, cancellationToken).ConfigureAwait(false) == null ? location.Storage : null);
    }

    // A path in a location as asked for, never one in its trash, which only the operations for it reach
    private static string PathOf(string? path, bool needed = false)
    {
        var asked = (path ?? "").Trim('/');
        return asked.Length == 0 && !needed || RelativePath.IsValid(asked) && asked.Length > 0 && !StorageLocations.IsNaqels(asked)
            ? asked
            : throw Errors.Invalid("locations.notAPath", ("path", path));
    }

    private async Task<(IStorage Storage, IStorageMove Moves)> MovingAsync(string name, CancellationToken cancellationToken)
    {
        var storage = (await ReadyAsync(name, cancellationToken).ConfigureAwait(false)).Storage;
        return storage is IStorageMove moves ? (storage, moves) : throw ErrorMessages.Create(NaqelErrorCode.NotSupported, "locations.cantMove", ("name", TitleOf(name)));
    }

    private async Task<StorageItem> FindAsync(IStorage storage, string name, string path, CancellationToken cancellationToken) =>
        await StoredAsync(path, () => storage.GetAsync(path, cancellationToken)).ConfigureAwait(false) ?? throw Errors.NotFound("locations.pathNotFound", ("path", path), ("name", TitleOf(name)));

    private static async Task<(StorageItem Item, TrashedItem Trashed)> TrashedAsync(IStorage storage, string id, CancellationToken cancellationToken) =>
        await Trash.ReadAsync(storage, id ?? "", cancellationToken).ConfigureAwait(false) ?? throw Errors.NotFound("locations.notInTrash");

    // Moves something with the transfers in step, once none that isn't completed uses it. Once begun it isn't stopped, such as
    // by a browser that leaves: a server may move it all the same, and the transfers have to know
    private async Task<StorageItem> MoveAsync(string name, IStorageMove storage, StorageItem item, string to, bool deleting, CancellationToken cancellationToken)
    {
        if (app.Uploads.IsWriting(name, item.Path))
        {
            throw ErrorMessages.Create(NaqelErrorCode.InvalidState, "locations.beingWritten", ("path", item.Path));
        }
        try
        {
            return await app.Manager.MoveFilesAsync(new ItemMove(name, item.Path, to), deleting, async () =>
            {
                var moved = await StoredAsync(to, () => storage.MoveAsync(item, to, CancellationToken.None)).ConfigureAwait(false);
                return (moved, moved.Path);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (FilesInUseException ex)
        {
            throw ErrorMessages.Create(NaqelErrorCode.InvalidState, ex.Sharing ? "locations.shared" : "locations.inUse", ex,
                ("name", item.Name), ("count", ex.Transfers.Count), ("transfers", Errors.FirstFew(ex.Transfers, TitleOf)));
        }
    }

    private static string TitleOf(TransferInfo transfer) => transfer.Progress.Files is [var only] ? only.Name : transfer.Title ?? transfer.Source.ToString();

    private static async Task DeleteAsync(IStorage storage, string path, CancellationToken cancellationToken)
    {
        if (storage is IStorageDelete deletes && await storage.GetAsync(path, cancellationToken).ConfigureAwait(false) is { } item)
        {
            await StoredAsync(path, async () =>
            {
                await deletes.DeleteAsync(item, cancellationToken).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
        }
    }

    // What a storage does with files, its refusal worded for the user where it's one they can do something about
    private static async Task<T> StoredAsync<T>(string path, Func<Task<T>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.AlreadyExists)
        {
            throw ErrorMessages.Create(NaqelErrorCode.AlreadyExists, "locations.pathExists", ex, ("path", path));
        }
        catch (TransferException ex)
        {
            throw ErrorMessages.Create(NaqelErrorCode.Failed, "locations.failed", ex, ("reason", ReasonOf(ex)));
        }
    }

    private static LocationItem ToItem(string name, StorageItem item) => new(item.Name, item.Path, item.IsFolder, StorageLocations.UriOf(name, item.Path, item.IsFolder))
    {
        Size = item.IsFolder ? null : item.Size,
        Modified = item.Modified
    };

    private LocationInfo ToInfo(LocationEntry entry)
    {
        var storage = Registry.StorageOf(entry)?.Storage;
        return new LocationInfo(entry.Stored.Name, entry.Stored.Kind, StorageLocations.UriOf(entry.Stored.Name))
        {
            Title = entry.Stored.Title,
            MaxActiveTransfers = entry.Stored.MaxActiveTransfers,
            Settings = entry.Stored.Settings,
            Secrets = [.. entry.Stored.Secrets.Where(secret => secret.Value.Length > 0).Select(secret => secret.Key)],
            Available = entry.Problem == null,
            Problem = entry.Problem,
            Abilities = storage == null ? new StorageAbilities() : StorageAbilities.Of(storage)
        };
    }
}
