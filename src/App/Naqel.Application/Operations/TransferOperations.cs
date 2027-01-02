using System.Web;
using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Application;

internal sealed class TransferOperations(NaqelApp app) : ITransferOperations
{
    // A title is only to be read in a list
    private const int LongestTitle = 300;

    public Task<IReadOnlyList<TransferInfo>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(app.Manager.Transfers);

    public Task<IReadOnlyList<SpeedSample>> GetSpeedHistoryAsync(CancellationToken cancellationToken = default) => Task.FromResult(app.Speeds.Samples);

    public Task<TransferInfo> GetAsync(string transferId, CancellationToken cancellationToken = default) =>
        app.Manager.Find(transferId) is { } transfer ? Task.FromResult(transfer) : Task.FromException<TransferInfo>(Errors.NotFound("transfers.notFound", ("id", transferId)));

    public Task<TransferInfo> AddAsync(AddTransferRequest request, CancellationToken cancellationToken = default) => AddAsync(request, addedBy: null, cancellationToken);

    /// <summary>
    /// Adds a transfer a plugin adds itself, as the user's are, with what's wrong in the plugin contracts' terms.
    /// </summary>
    internal async Task<TransferInfo> AddForPluginAsync(string pluginId, NewTransfer transfer, CancellationToken cancellationToken)
    {
        try
        {
            return await AddAsync(new AddTransferRequest(transfer.Source)
            {
                Destination = transfer.Destination,
                Folder = transfer.Folder,
                Title = transfer.Title,
                Labels = transfer.Labels,
                WriteMode = transfer.WriteMode,
                Resolver = transfer.Resolver,
                Settings = transfer.Settings
            }, pluginId, cancellationToken).ConfigureAwait(false);
        }
        catch (NaqelException ex)
        {
            throw ex.Code switch
            {
                NaqelErrorCode.UnsupportedLink => new TransferException(ex.Message, TransferErrorKind.Unsupported, innerException: ex),
                NaqelErrorCode.InvalidArgument => new ArgumentException(ex.Message, nameof(transfer), ex),
                _ => new InvalidOperationException(ex.Message, ex)
            };
        }
    }

    private Task<TransferInfo> AddAsync(AddTransferRequest request, string? addedBy, CancellationToken cancellationToken) =>
        Errors.Guard(() => app.Manager.AddAsync(Prepare(request, addedBy), cancellationToken));

    public async Task<IReadOnlyList<AddTransferResult>> AddManyAsync(IReadOnlyList<AddTransferRequest> requests, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var errors = new NaqelError?[requests.Count];
        var prepared = new List<PreparedTransfer>(requests.Count);
        for (var i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            try
            {
                prepared.Add(Errors.Guard(() => Prepare(request, addedBy: null)));
            }
            catch (NaqelException ex)
            {
                errors[i] = NaqelError.Of(ex);
            }
        }
        var added = new Queue<TransferInfo>(await Errors.Guard(() => app.Manager.AddManyAsync(prepared, cancellationToken)).ConfigureAwait(false));
        return [.. errors.Select(error => error == null ? new AddTransferResult(added.Dequeue(), null) : new AddTransferResult(null, error))];
    }

    // What the request asks for, checked, for the manager to add
    private PreparedTransfer Prepare(AddTransferRequest request, string? addedBy)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Source is not { IsAbsoluteUri: true })
        {
            throw Errors.Invalid("transfers.linkNotAbsolute");
        }
        request = request with { Destination = SettingsPasswords.Restore(request.Destination, app.AppSettings.Current) };
        if (!RelativePath.IsValid(request.Folder) || request.Folder.Contains('\\', StringComparison.Ordinal))
        {
            throw Errors.Invalid("transfers.folder", ("folder", request.Folder));
        }
        // The resolver chosen, or else the first that takes the link, which gets only its own settings, checked as a
        // plugin's are
        var resolver = ResolverFor(request.Source, request.Destination, request.Move ? NaqelEngine.EngineName : request.Resolver);
        // Where the rules say, by what's known now, and again once the engine knows what the transfer holds
        var byRules = request.Destination == null && app.AppSettings.Current.Rules.Count > 0;
        var destination = request.Destination
            ?? app.Rules.Find(request.Source, resolver.Engine, resolver.Name, request.Labels, content: null)
            ?? app.AppSettings.Current.DefaultDestination
            ?? throw Errors.Invalid("transfers.noDestination");
        destination = Destinations.FolderIn(destination, request.Folder);
        app.Destinations.Check(destination, resolver);
        CheckSaves(resolver, destination);
        if (request.Move)
        {
            CheckMove(request.Source, request.Destination == null ? null : destination);
        }
        else if (resolver.Engine is NaqelEngine && app.Manager.SavesIntoItself(request.Source, destination))
        {
            // What it saved there would be the folder's too, and copied with it by the next run
            throw Errors.Invalid("transfers.copyIntoItself", ("path", Uri.UnescapeDataString(request.Source.AbsolutePath).Trim('/') is { Length: > 0 } path ? path : request.Source.Host));
        }
        // A transfer that doesn't say what to do with a file that's there gets the setting's, kept with it
        var writeMode = request.WriteMode ?? app.AppSettings.Current.WriteMode;
        if (!Enum.IsDefined(writeMode))
        {
            throw Errors.Invalid("transfers.writeMode");
        }
        // A transfer that doesn't say how many connections it may use gets the setting's, kept with it
        var limits = request.Limits ?? TransferLimits.None;
        if (limits.MaxConnections == null)
        {
            limits = limits with { MaxConnections = app.AppSettings.Current.ConnectionsPerTransfer };
        }
        var settings = request.Settings.GetValueOrDefault(resolver.Name) ?? new Dictionary<string, string>();
        CheckSettings(resolver, settings);
        var title = (request.Title ?? MagnetNameOf(request.Source))?.Trim();
        return app.Manager.Prepare(resolver, request.Source, destination, request.Labels, limits, writeMode, settings, transfer => transfer with
        {
            AddedBy = addedBy,
            ByRules = byRules,
            Folder = request.Folder,
            Move = request.Move,
            GivenTitle = string.IsNullOrEmpty(title) ? null : title.Length <= LongestTitle ? title : title[..LongestTitle]
        });
    }

    // What can be moved where: something in a location that can delete, to another place in one, as nothing else can take it back
    private void CheckMove(Uri source, Uri? destination)
    {
        if (source.Scheme != StorageLocations.Scheme || source.Host == StoredFiles.Location || !app.StorageLocations.TryLocate(source, out var storage, out var from) ||
            storage is DeviceStorage || from.Length == 0 || StorageLocations.IsNaqels(from))
        {
            throw Errors.Invalid("transfers.moveFrom");
        }
        if (storage is not IStorageDelete)
        {
            throw ErrorMessages.Create(NaqelErrorCode.NotSupported, "locations.cantDelete", ("name", app.LocationRegistry.Find(source.Host)?.Stored.Title ?? source.Host));
        }
        if (destination?.Scheme != StorageLocations.Scheme || !app.StorageLocations.TryLocate(destination, out _, out var to))
        {
            throw Errors.Invalid("transfers.moveTo");
        }
        if (destination.Host != source.Host)
        {
            return;
        }
        if (to.StartsWith(from + "/", StringComparison.Ordinal))
        {
            throw Errors.Invalid("locations.intoItself", ("path", from));
        }
        if (to == from || !source.AbsolutePath.EndsWith('/') && to == (from.LastIndexOf('/') is >= 0 and var slash ? from[..slash] : ""))
        {
            throw Errors.Invalid("transfers.moveNowhere", ("path", from));
        }
    }

    public Task<InspectedLink> InspectAsync(InspectLinkRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Source is not { IsAbsoluteUri: true })
        {
            throw Errors.Invalid("transfers.linkNotAbsolute");
        }
        var resolver = ResolverFor(request.Source, destination: null, request.Resolver);
        CheckSettings(resolver, request.Settings);
        try
        {
            return new InspectedLink(resolver.Name, await resolver.InspectAsync(request.Source, request.Settings, cancellationToken).ConfigureAwait(false));
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.Unauthorized && app.ServiceOf(resolver.Name) is { } service && (service != WebsiteAccounts.ServiceName || request.Source.Scheme is "http" or "https"))
        {
            throw new NaqelException(NaqelErrorCode.SignInNeeded, ex.Message, ex) { Service = service };
        }
    });

    public Task<TransferView> GetViewAsync(string transferId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        try
        {
            return new TransferView(await app.Manager.GetViewAsync(transferId, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException)
        {
            throw Errors.NotFound("transfers.notFound", ("id", transferId));
        }
    });

    public Task<IReadOnlyList<TransferFileLinks>> GetLinksAsync(string transferId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        try
        {
            return await app.Manager.GetLinksAsync(transferId, cancellationToken).ConfigureAwait(false);
        }
        catch (KeyNotFoundException)
        {
            throw Errors.NotFound("transfers.notFound", ("id", transferId));
        }
    });

    public Task PauseAsync(string transferId, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.PauseAsync(transferId, cancellationToken));

    public Task<IReadOnlyList<TransferFailure>> PauseManyAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken = default) =>
        FailuresOfAsync(() => app.Manager.PauseManyAsync(transferIds, cancellationToken));

    public Task ResumeAsync(string transferId, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.ResumeAsync(transferId, cancellationToken));

    public Task<IReadOnlyList<TransferFailure>> ResumeManyAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken = default) =>
        FailuresOfAsync(() => app.Manager.ResumeManyAsync(transferIds, cancellationToken));

    public Task RemoveAsync(string transferId, bool deleteData = false, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.RemoveAsync(transferId, deleteData, cancellationToken));

    public Task<IReadOnlyList<TransferFailure>> RemoveManyAsync(IReadOnlyCollection<string> transferIds, bool deleteData = false, CancellationToken cancellationToken = default) =>
        FailuresOfAsync(() => app.Manager.RemoveManyAsync(transferIds, deleteData, cancellationToken));

    // What a command on several transfers couldn't do, each said as if the command had been for that transfer alone
    private static async Task<IReadOnlyList<TransferFailure>> FailuresOfAsync(Func<Task<IReadOnlyDictionary<string, Exception>>> command)
    {
        var failed = await Errors.Guard(command).ConfigureAwait(false);
        return [.. failed.Select(failure => new TransferFailure(failure.Key, NaqelError.Of(Errors.Of(failure.Value))))];
    }

    public Task SetLimitsAsync(string transferId, TransferLimits limits, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.SetTransferLimitsAsync(transferId, limits, cancellationToken));

    public Task SetLabelsAsync(string transferId, IReadOnlyCollection<string> labels, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.SetLabelsAsync(transferId, labels, cancellationToken));

    private void CheckSaves(CatalogResolver resolver, Uri destination)
    {
        if (!app.Manager.CanSaveTo(resolver.Engine, destination))
        {
            throw Errors.Invalid("transfers.cannotSaveThere", ("resolver", resolver.Title));
        }
    }

    private static void CheckSettings(CatalogResolver resolver, IReadOnlyDictionary<string, string> settings)
    {
        foreach (var key in settings.Keys.Where(key => resolver.TransferSettings.All(definition => definition.Key != key)))
        {
            throw Errors.Invalid("settings.unknown", ("key", key));
        }
        foreach (var definition in resolver.TransferSettings)
        {
            SettingRules.Check(definition, settings.GetValueOrDefault(definition.Key));
        }
    }

    // What a magnet link says its torrent is called, if it does: the link itself is nothing to read
    private static string? MagnetNameOf(Uri source) =>
        source.IsAbsoluteUri && source.Scheme == "magnet" ? HttpUtility.ParseQueryString(source.Query)["dn"] : null;

    private CatalogResolver ResolverFor(Uri source, Uri? destination, string? name)
    {
        // What the user wants of a file of their own is that it goes to the destination, whatever else could be made of it
        if (name == null && app.StorageLocations.TryLocate(source, out var storage, out _) && storage is DeviceStorage)
        {
            name = NaqelEngine.EngineName;
        }
        var chosen = name == null ? null : app.Manager.Resolvers.Find(name) ?? throw Errors.Invalid("transfers.noSuchResolver", ("resolver", name));
        try
        {
            return app.Manager.Resolvers.Match(source, destination, name);
        }
        catch (TransferException) when (chosen != null)
        {
            throw ErrorMessages.Create(NaqelErrorCode.UnsupportedLink, "transfers.resolverDoesntTake", ("resolver", chosen.Title), ("link", source));
        }
    }

    public Task SetResolverAsync(string transferId, string resolver, CancellationToken cancellationToken = default) => Errors.Guard(() =>
    {
        ArgumentNullException.ThrowIfNull(resolver);
        var transfer = app.Manager.Find(transferId) ?? throw Errors.NotFound("transfers.notFound", ("id", transferId));
        CheckSaves(ResolverFor(transfer.Source, transfer.Destination, resolver), transfer.Destination);
        return app.Manager.SetResolverAsync(transferId, resolver, cancellationToken);
    });

    public Task<StoredFile> StoreFileAsync(string name, Stream content, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.StoredFiles.StoreAsync(name, content, cancellationToken));
}
