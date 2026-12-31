using Naqel.Contracts;
using Naqel.Plugins;
using static Naqel.Client.ServerApi;

namespace Naqel.Client;

internal sealed class TransferOperations(ServerApi api) : ITransferOperations
{
    public Task<IReadOnlyList<TransferInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<TransferInfo>>("transfers", cancellationToken);

    public Task<IReadOnlyList<SpeedSample>> GetSpeedHistoryAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<SpeedSample>>("transfers/speed", cancellationToken);

    public Task<TransferInfo> GetAsync(string transferId, CancellationToken cancellationToken = default) =>
        api.GetAsync<TransferInfo>($"transfers/{Segment(transferId)}", cancellationToken);

    public Task<TransferInfo> AddAsync(AddTransferRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<TransferInfo>(HttpMethod.Post, "transfers", request, cancellationToken);

    public Task<IReadOnlyList<AddTransferResult>> AddManyAsync(IReadOnlyList<AddTransferRequest> requests, CancellationToken cancellationToken = default) =>
        api.SendAsync<IReadOnlyList<AddTransferResult>>(HttpMethod.Post, "transfers/batch", requests, cancellationToken);

    public Task<InspectedLink> InspectAsync(InspectLinkRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<InspectedLink>(HttpMethod.Post, "transfers/inspect", request, cancellationToken);

    public Task<StoredFile> StoreFileAsync(string name, Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(content);
        return api.SendAsync<StoredFile>(HttpMethod.Post, $"transfers/files?name={Value(name)}", content, cancellationToken);
    }

    public Task SetResolverAsync(string transferId, string resolver, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Put, $"transfers/{Segment(transferId)}/resolver", cancellationToken, new SetResolverRequest(resolver));

    public Task<TransferView> GetViewAsync(string transferId, CancellationToken cancellationToken = default) =>
        api.GetAsync<TransferView>($"transfers/{Segment(transferId)}/view", cancellationToken);

    public Task<IReadOnlyList<TransferFileLinks>> GetLinksAsync(string transferId, CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<TransferFileLinks>>($"transfers/{Segment(transferId)}/links", cancellationToken);

    public Task PauseAsync(string transferId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Post, $"transfers/{Segment(transferId)}/pause", cancellationToken);

    public Task<IReadOnlyList<TransferFailure>> PauseManyAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken = default) =>
        api.SendAsync<IReadOnlyList<TransferFailure>>(HttpMethod.Post, "transfers/pause", transferIds, cancellationToken);

    public Task ResumeAsync(string transferId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Post, $"transfers/{Segment(transferId)}/resume", cancellationToken);

    public Task<IReadOnlyList<TransferFailure>> ResumeManyAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken = default) =>
        api.SendAsync<IReadOnlyList<TransferFailure>>(HttpMethod.Post, "transfers/resume", transferIds, cancellationToken);

    public Task RemoveAsync(string transferId, bool deleteData = false, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, $"transfers/{Segment(transferId)}?deleteData={(deleteData ? "true" : "false")}", cancellationToken);

    public Task<IReadOnlyList<TransferFailure>> RemoveManyAsync(IReadOnlyCollection<string> transferIds, bool deleteData = false, CancellationToken cancellationToken = default) =>
        api.SendAsync<IReadOnlyList<TransferFailure>>(HttpMethod.Post, $"transfers/remove?deleteData={(deleteData ? "true" : "false")}", transferIds, cancellationToken);

    public Task SetLimitsAsync(string transferId, TransferLimits limits, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Put, $"transfers/{Segment(transferId)}/limits", cancellationToken, limits);

    public Task SetLabelsAsync(string transferId, IReadOnlyCollection<string> labels, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Put, $"transfers/{Segment(transferId)}/labels", cancellationToken, labels.ToArray());
}

internal sealed class LocationOperations(ServerApi api) : ILocationOperations
{
    public Task<IReadOnlyList<LocationInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<LocationInfo>>("locations", cancellationToken);

    public Task<IReadOnlyList<StorageKindInfo>> ListKindsAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<StorageKindInfo>>("storage-kinds", cancellationToken);

    public Task<LocationInfo> AddAsync(AddLocationRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationInfo>(HttpMethod.Post, "locations", request, cancellationToken);

    public Task<LocationInfo> UpdateAsync(string name, UpdateLocationRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationInfo>(HttpMethod.Put, $"locations/{Segment(name)}", request, cancellationToken);

    public Task<LocationTest> TestAsync(string name, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationTest>(HttpMethod.Post, $"locations/{Segment(name)}/test", null, cancellationToken);

    public Task<LocationTest> TestSettingsAsync(TestLocationRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationTest>(HttpMethod.Post, "locations/test", request, cancellationToken);

    public Task<LocationDetails> GetDetailsAsync(string name, CancellationToken cancellationToken = default) =>
        api.GetAsync<LocationDetails>($"locations/{Segment(name)}/details", cancellationToken);

    public Task<LocationDetails> UseWithoutMountAsync(string name, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationDetails>(HttpMethod.Post, $"locations/{Segment(name)}/use-without-mount", null, cancellationToken);

    public Task RemoveAsync(string name, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, $"locations/{Segment(name)}", cancellationToken);

    public Task<IReadOnlyList<LocationItem>> BrowseAsync(string name, string path = "", CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<LocationItem>>($"locations/{Segment(name)}/items?path={Value(path)}", cancellationToken);

    public Task<LocationItem> CreateFolderAsync(string name, string path, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationItem>(HttpMethod.Post, $"locations/{Segment(name)}/folders", new CreateFolderRequest(path), cancellationToken);

    public Task<LocationItem> MoveAsync(string name, MoveItemRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationItem>(HttpMethod.Post, $"locations/{Segment(name)}/items/move", request, cancellationToken);

    public Task<TrashedItem> TrashAsync(string name, string path, CancellationToken cancellationToken = default) =>
        api.SendAsync<TrashedItem>(HttpMethod.Post, $"locations/{Segment(name)}/items/trash", new TrashItemRequest(path), cancellationToken);

    public Task<IReadOnlyList<TrashedItem>> ListTrashAsync(string name, CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<TrashedItem>>($"locations/{Segment(name)}/trash", cancellationToken);

    public Task<LocationItem> RestoreAsync(string name, string trashedId, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationItem>(HttpMethod.Post, $"locations/{Segment(name)}/trash/{Segment(trashedId)}/restore", null, cancellationToken);

    public Task DeleteTrashedAsync(string name, string trashedId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, $"locations/{Segment(name)}/trash/{Segment(trashedId)}", cancellationToken);

    public Task EmptyTrashAsync(string name, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, $"locations/{Segment(name)}/trash", cancellationToken);

    public Task<LocationContent> OpenReadAsync(string name, string path = "", CancellationToken cancellationToken = default) =>
        ServerContent.OpenAsync(api, $"locations/{Segment(name)}/content?path={Value(path)}", cancellationToken);

    public Task<LocationArchive> CreateArchiveAsync(string name, CreateArchiveRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationArchive>(HttpMethod.Post, $"locations/{Segment(name)}/archives", request, cancellationToken);

    public Task<LocationContent> OpenArchiveAsync(string name, string archiveId, CancellationToken cancellationToken = default) =>
        ServerContent.OpenAsync(api, $"locations/{Segment(name)}/archives/{Segment(archiveId)}/content", cancellationToken);

    public Task<LocationUpload> CreateUploadAsync(string name, CreateUploadRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationUpload>(HttpMethod.Post, $"locations/{Segment(name)}/uploads", request, cancellationToken);

    public Task<LocationUpload> GetUploadAsync(string name, string uploadId, CancellationToken cancellationToken = default) =>
        api.GetAsync<LocationUpload>($"locations/{Segment(name)}/uploads/{Segment(uploadId)}", cancellationToken);

    public Task<LocationUpload> WriteUploadAsync(string name, string uploadId, long offset, Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return api.SendAsync<LocationUpload>(HttpMethod.Put, FormattableString.Invariant($"locations/{Segment(name)}/uploads/{Segment(uploadId)}?offset={offset}"), content, cancellationToken);
    }

    public Task<LocationItem> CompleteUploadAsync(string name, string uploadId, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationItem>(HttpMethod.Post, $"locations/{Segment(name)}/uploads/{Segment(uploadId)}/complete", null, cancellationToken);

    public Task CancelUploadAsync(string name, string uploadId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, $"locations/{Segment(name)}/uploads/{Segment(uploadId)}", cancellationToken);
}

internal sealed class PromptOperations(ServerApi api) : IPromptOperations
{
    public Task<IReadOnlyList<PromptInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<PromptInfo>>("prompts", cancellationToken);

    public Task RespondAsync(string promptId, PromptResponse response, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Post, $"prompts/{Segment(promptId)}/response", cancellationToken, response);
}

internal sealed class AccountOperations(ServerApi api) : IAccountOperations
{
    public Task<IReadOnlyList<AccountInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<AccountInfo>>("accounts", cancellationToken);

    public Task<IReadOnlyList<ServiceInfo>> ListServicesAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<ServiceInfo>>("accounts/services", cancellationToken);

    public Task<AccountInfo> SignInAsync(string service, Uri? reference = null, CancellationToken cancellationToken = default) =>
        api.SendAsync<AccountInfo>(HttpMethod.Post, $"accounts/{Segment(service)}", new { reference }, cancellationToken);

    public Task SignOutAsync(string service, string accountId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, $"accounts/{Segment(service)}/{Segment(accountId)}", cancellationToken);
}

internal sealed class PluginOperations(ServerApi api) : IPluginOperations
{
    public Task<IReadOnlyList<PluginInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<PluginInfo>>("plugins", cancellationToken);

    public Task<PluginSearch> SearchAsync(string query = "", CancellationToken cancellationToken = default) =>
        api.GetAsync<PluginSearch>($"plugins/catalog?query={Value(query)}", cancellationToken);

    public Task<IReadOnlyList<PluginPackage>> GetUpdatesAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<PluginPackage>>("plugins/updates", cancellationToken);

    public Task InstallAsync(string pluginId, string? version = null, string? source = null, CancellationToken cancellationToken = default)
    {
        var query = string.Join('&', new[] { version == null ? null : "version=" + Value(version), source == null ? null : "source=" + Value(source) }.OfType<string>());
        return api.SendAsync(HttpMethod.Post, $"plugins/{Segment(pluginId)}/install{(query.Length == 0 ? "" : "?" + query)}", cancellationToken);
    }

    public Task<PluginInfo> InstallFileAsync(Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return api.SendAsync<PluginInfo>(HttpMethod.Post, "plugins/install", content, cancellationToken);
    }

    public Task RemoveAsync(string pluginId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, $"plugins/{Segment(pluginId)}", cancellationToken);

    public Task EnableAsync(string pluginId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Post, $"plugins/{Segment(pluginId)}/enable", cancellationToken);

    public Task DisableAsync(string pluginId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Post, $"plugins/{Segment(pluginId)}/disable", cancellationToken);

    public Task<IReadOnlyList<SettingValue>> GetSettingsAsync(string pluginId, CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<SettingValue>>($"plugins/{Segment(pluginId)}/settings", cancellationToken);

    public Task SetSettingsAsync(string pluginId, IReadOnlyDictionary<string, string?> values, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Put, $"plugins/{Segment(pluginId)}/settings", cancellationToken, values);

    public Task<PluginActionResult> RunActionAsync(string pluginId, string action, RunPluginActionRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<PluginActionResult>(HttpMethod.Post, $"plugins/{Segment(pluginId)}/actions/{Segment(action)}", request, cancellationToken);

    public Task<PageResponse> ShowPageAsync(string pluginId, string page, PageRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<PageResponse>(HttpMethod.Post, $"plugins/{Segment(pluginId)}/pages/{Segment(page)}", request, cancellationToken);

    public Task<IReadOnlyList<PluginEntryInfo>> ListEntriesAsync(string pluginId, CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<PluginEntryInfo>>($"plugins/{Segment(pluginId)}/entries", cancellationToken);

    public Task<PluginEntryInfo> AddEntryAsync(string pluginId, AddPluginEntryRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<PluginEntryInfo>(HttpMethod.Post, $"plugins/{Segment(pluginId)}/entries", request, cancellationToken);

    public Task<PluginEntryInfo> UpdateEntryAsync(string pluginId, string entryId, UpdatePluginEntryRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<PluginEntryInfo>(HttpMethod.Put, $"plugins/{Segment(pluginId)}/entries/{Segment(entryId)}", request, cancellationToken);

    public Task RemoveEntryAsync(string pluginId, string entryId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, $"plugins/{Segment(pluginId)}/entries/{Segment(entryId)}", cancellationToken);

    public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> GetTranslationsAsync(string language, CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>($"plugins/translations/{Segment(language)}", cancellationToken);
}

internal sealed class EngineOperations(ServerApi api) : IEngineOperations
{
    public Task<IReadOnlyList<EngineInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<EngineInfo>>("engines", cancellationToken);
}

internal sealed class ResolverOperations(ServerApi api) : IResolverOperations
{
    public Task<IReadOnlyList<ResolverInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<ResolverInfo>>("resolvers", cancellationToken);

    public Task<IReadOnlyList<LinkResolvers>> FindAsync(FindResolversRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<IReadOnlyList<LinkResolvers>>(HttpMethod.Post, "resolvers/find", request, cancellationToken);
}

internal sealed class SettingsOperations(ServerApi api) : ISettingsOperations
{
    public Task<NaqelSettings> GetAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<NaqelSettings>("settings", cancellationToken);

    public Task<NaqelSettings> SetAsync(NaqelSettings settings, CancellationToken cancellationToken = default) =>
        api.SendAsync<NaqelSettings>(HttpMethod.Put, "settings", settings, cancellationToken);

    public Task<WorkFolderInfo> GetWorkFolderAsync(CancellationToken cancellationToken = default) =>
        api.GetAsync<WorkFolderInfo>("settings/work-folder", cancellationToken);

    public Task<LocationDetails> TestWorkFolderAsync(string path, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationDetails>(HttpMethod.Post, "settings/work-folder/test", new WorkFolderRequest(path), cancellationToken);

    public Task<LocationDetails> UseWorkFolderWithoutMountAsync(string path, CancellationToken cancellationToken = default) =>
        api.SendAsync<LocationDetails>(HttpMethod.Post, "settings/work-folder/use-without-mount", new WorkFolderRequest(path), cancellationToken);
}

internal sealed class DeviceFileOperations(ServerApi api) : IDeviceFileOperations
{
    public Task<IReadOnlyList<DeviceFiles>> AddAsync(AddDeviceFilesRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<IReadOnlyList<DeviceFiles>>(HttpMethod.Post, "device-files", request, cancellationToken);

    public Task<DeviceFiles> GetAsync(string id, CancellationToken cancellationToken = default) =>
        api.GetAsync<DeviceFiles>($"device-files/{Segment(id)}", cancellationToken);

    public Task<NextDeviceRange> NextAsync(NextDeviceRangeRequest request, CancellationToken cancellationToken = default) =>
        api.SendAsync<NextDeviceRange>(HttpMethod.Post, "device-files/next", request, cancellationToken);

    public Task SendAsync(string id, int file, long offset, Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return api.SendAsync(HttpMethod.Put, FormattableString.Invariant($"device-files/{Segment(id)}/{file}?offset={offset}"), cancellationToken, content);
    }

    public Task RefuseAsync(string id, int file, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Post, FormattableString.Invariant($"device-files/{Segment(id)}/{file}/refuse"), cancellationToken);
}
