using System.Web;
using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Application;

internal sealed class JobOperations(NaqelApp app) : IJobOperations
{
    // A title is only to be read in a list
    private const int LongestTitle = 300;

    public Task<IReadOnlyList<JobInfo>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(app.Manager.Jobs);

    public Task<IReadOnlyList<SpeedSample>> GetSpeedHistoryAsync(CancellationToken cancellationToken = default) => Task.FromResult(app.Speeds.Samples);

    public Task<JobInfo> GetAsync(string jobId, CancellationToken cancellationToken = default) =>
        app.Manager.Find(jobId) is { } job ? Task.FromResult(job) : Task.FromException<JobInfo>(Errors.NotFound("jobs.notFound", ("id", jobId)));

    public Task<JobInfo> AddAsync(AddJobRequest request, CancellationToken cancellationToken = default) => AddAsync(request, addedBy: null, cancellationToken);

    /// <summary>
    /// Adds a job a plugin adds itself, as the user's are, with what's wrong in the plugin contracts' terms.
    /// </summary>
    internal async Task<JobInfo> AddForPluginAsync(string pluginId, NewJob job, CancellationToken cancellationToken)
    {
        try
        {
            return await AddAsync(new AddJobRequest(job.Reference)
            {
                Destination = job.Destination,
                Folder = job.Folder,
                Title = job.Title,
                Labels = job.Labels,
                WriteMode = job.WriteMode,
                Resolver = job.Resolver,
                Settings = job.Settings
            }, pluginId, cancellationToken).ConfigureAwait(false);
        }
        catch (NaqelException ex)
        {
            throw ex.Code switch
            {
                NaqelErrorCode.UnsupportedLink => new TransferException(ex.Message, TransferErrorKind.Unsupported, innerException: ex),
                NaqelErrorCode.InvalidArgument => new ArgumentException(ex.Message, nameof(job), ex),
                _ => new InvalidOperationException(ex.Message, ex)
            };
        }
    }

    private Task<JobInfo> AddAsync(AddJobRequest request, string? addedBy, CancellationToken cancellationToken) =>
        Errors.Guard(() => app.Manager.AddAsync(Prepare(request, addedBy), cancellationToken));

    public async Task<IReadOnlyList<AddJobResult>> AddManyAsync(IReadOnlyList<AddJobRequest> requests, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var errors = new NaqelError?[requests.Count];
        var prepared = new List<PreparedJob>(requests.Count);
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
        var added = new Queue<JobInfo>(await Errors.Guard(() => app.Manager.AddManyAsync(prepared, cancellationToken)).ConfigureAwait(false));
        return [.. errors.Select(error => error == null ? new AddJobResult(added.Dequeue(), null) : new AddJobResult(null, error))];
    }

    // What the request asks for, checked, for the manager to add
    private PreparedJob Prepare(AddJobRequest request, string? addedBy)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Reference is not { IsAbsoluteUri: true })
        {
            throw Errors.Invalid("jobs.linkNotAbsolute");
        }
        if (!RelativePath.IsValid(request.Folder) || request.Folder.Contains('\\', StringComparison.Ordinal))
        {
            throw Errors.Invalid("jobs.folder", ("folder", request.Folder));
        }
        // The resolver chosen, or else the first that takes the link, which gets only its own settings, checked as a
        // plugin's are
        var resolver = ResolverFor(request.Reference, request.Destination, request.Move ? NaqelEngine.EngineName : request.Resolver);
        // Where the rules say, by what's known now, and again once the engine knows what the job holds
        var byRules = request.Destination == null && app.AppSettings.Current.Rules.Count > 0;
        var destination = request.Destination
            ?? app.Rules.Find(request.Reference, resolver.Engine, request.Labels, content: null)
            ?? app.AppSettings.Current.DefaultDestination
            ?? throw Errors.Invalid("jobs.noDestination");
        destination = Destinations.FolderIn(destination, request.Folder);
        app.Destinations.Check(destination, resolver);
        CheckSaves(resolver, destination);
        if (request.Move)
        {
            CheckMove(request.Reference, request.Destination == null ? null : destination);
        }
        else if (resolver.Engine is NaqelEngine && app.Manager.SavesIntoItself(request.Reference, destination))
        {
            // What it saved there would be the folder's too, and copied with it by the next run
            throw Errors.Invalid("jobs.copyIntoItself", ("path", Uri.UnescapeDataString(request.Reference.AbsolutePath).Trim('/') is { Length: > 0 } path ? path : request.Reference.Host));
        }
        // A job that doesn't say what to do with a file that's there gets the setting's, kept with it
        var writeMode = request.WriteMode ?? app.AppSettings.Current.WriteMode;
        if (!Enum.IsDefined(writeMode))
        {
            throw Errors.Invalid("jobs.writeMode");
        }
        // A job that doesn't say how many connections it may use gets the setting's, kept with it
        var limits = request.Limits ?? JobLimits.None;
        if (limits.MaxConnections == null)
        {
            limits = limits with { MaxConnections = app.AppSettings.Current.ConnectionsPerJob };
        }
        var settings = request.Settings.GetValueOrDefault(resolver.Name) ?? new Dictionary<string, string>();
        CheckSettings(resolver, settings);
        var data = new Dictionary<string, string>();
        if (addedBy != null)
        {
            data[JobData.AddedBy] = addedBy;
        }
        if (byRules)
        {
            data[JobData.ByRules] = "true";
        }
        if (request.Folder.Length > 0)
        {
            data[JobData.Folder] = request.Folder;
        }
        if (request.Move)
        {
            data[JobData.Move] = "true";
        }
        if ((request.Title ?? MagnetNameOf(request.Reference))?.Trim() is { Length: > 0 } title)
        {
            data[JobData.Title] = title.Length <= LongestTitle ? title : title[..LongestTitle];
        }
        return app.Manager.Prepare(resolver, request.Reference, destination, request.Labels, limits, writeMode, settings, data);
    }

    // What can be moved where: something in a location that can delete, to another place in one, as nothing else can take it back
    private void CheckMove(Uri reference, Uri? destination)
    {
        if (reference.Scheme != StorageLocations.Scheme || reference.Host == StoredFiles.Location || !app.StorageLocations.TryLocate(reference, out var storage, out var from) ||
            storage is DeviceStorage || from.Length == 0 || StorageLocations.IsNaqels(from))
        {
            throw Errors.Invalid("jobs.moveFrom");
        }
        if (storage is not IStorageDelete)
        {
            throw ErrorMessages.Create(NaqelErrorCode.NotSupported, "locations.cantDelete", ("name", app.LocationRegistry.Find(reference.Host)?.Stored.Title ?? reference.Host));
        }
        if (destination?.Scheme != StorageLocations.Scheme || !app.StorageLocations.TryLocate(destination, out _, out var to))
        {
            throw Errors.Invalid("jobs.moveTo");
        }
        if (destination.Host != reference.Host)
        {
            return;
        }
        if (to.StartsWith(from + "/", StringComparison.Ordinal))
        {
            throw Errors.Invalid("locations.intoItself", ("path", from));
        }
        if (to == from || !reference.AbsolutePath.EndsWith('/') && to == (from.LastIndexOf('/') is >= 0 and var slash ? from[..slash] : ""))
        {
            throw Errors.Invalid("jobs.moveNowhere", ("path", from));
        }
    }

    public Task<InspectedLink> InspectAsync(InspectLinkRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Reference is not { IsAbsoluteUri: true })
        {
            throw Errors.Invalid("jobs.linkNotAbsolute");
        }
        var resolver = ResolverFor(request.Reference, destination: null, request.Resolver);
        CheckSettings(resolver, request.Settings);
        try
        {
            return new InspectedLink(resolver.Name, await resolver.InspectAsync(request.Reference, request.Settings, cancellationToken).ConfigureAwait(false));
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.Unauthorized && ServiceOf(resolver) is { } service)
        {
            throw new NaqelException(NaqelErrorCode.SignInNeeded, ex.Message, ex) { Service = service };
        }
    });

    public Task<JobView> GetViewAsync(string jobId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        try
        {
            return new JobView(await app.Manager.GetViewAsync(jobId, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException)
        {
            throw Errors.NotFound("jobs.notFound", ("id", jobId));
        }
    });

    public Task<IReadOnlyList<JobFileLinks>> GetLinksAsync(string jobId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        try
        {
            return await app.Manager.GetLinksAsync(jobId, cancellationToken).ConfigureAwait(false);
        }
        catch (KeyNotFoundException)
        {
            throw Errors.NotFound("jobs.notFound", ("id", jobId));
        }
    });

    public Task PauseAsync(string jobId, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.PauseAsync(jobId, cancellationToken));

    public Task<IReadOnlyList<JobFailure>> PauseManyAsync(IReadOnlyCollection<string> jobIds, CancellationToken cancellationToken = default) =>
        FailuresOfAsync(() => app.Manager.PauseManyAsync(jobIds, cancellationToken));

    public Task ResumeAsync(string jobId, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.ResumeAsync(jobId, cancellationToken));

    public Task<IReadOnlyList<JobFailure>> ResumeManyAsync(IReadOnlyCollection<string> jobIds, CancellationToken cancellationToken = default) =>
        FailuresOfAsync(() => app.Manager.ResumeManyAsync(jobIds, cancellationToken));

    public Task RemoveAsync(string jobId, bool deleteData = false, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.RemoveAsync(jobId, deleteData, cancellationToken));

    public Task<IReadOnlyList<JobFailure>> RemoveManyAsync(IReadOnlyCollection<string> jobIds, bool deleteData = false, CancellationToken cancellationToken = default) =>
        FailuresOfAsync(() => app.Manager.RemoveManyAsync(jobIds, deleteData, cancellationToken));

    // What a command on several jobs couldn't do, each said as if the command had been for that job alone
    private static async Task<IReadOnlyList<JobFailure>> FailuresOfAsync(Func<Task<IReadOnlyDictionary<string, Exception>>> command)
    {
        var failed = await Errors.Guard(command).ConfigureAwait(false);
        return [.. failed.Select(failure => new JobFailure(failure.Key, NaqelError.Of(Errors.Of(failure.Value))))];
    }

    public Task SetLimitsAsync(string jobId, JobLimits limits, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.SetJobLimitsAsync(jobId, limits, cancellationToken));

    public Task SetLabelsAsync(string jobId, IReadOnlyCollection<string> labels, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.SetLabelsAsync(jobId, labels, cancellationToken));

    private void CheckSaves(JobResolver resolver, Uri destination)
    {
        if (!app.Manager.CanSaveTo(resolver.Engine, destination))
        {
            throw Errors.Invalid("jobs.cannotSaveThere", ("resolver", resolver.Title));
        }
    }

    private static void CheckSettings(JobResolver resolver, IReadOnlyDictionary<string, string> settings)
    {
        foreach (var key in settings.Keys.Where(key => resolver.JobSettings.All(definition => definition.Key != key)))
        {
            throw Errors.Invalid("settings.unknown", ("key", key));
        }
        foreach (var definition in resolver.JobSettings)
        {
            SettingRules.Check(definition, settings.GetValueOrDefault(definition.Key));
        }
    }

    // The service a resolver's links may need an account at: the one its plugin signs in to
    private string? ServiceOf(JobResolver resolver) =>
        app.PluginIdOf(resolver.Name) is { } id && app.PluginSet.Plugins.FirstOrDefault(plugin => plugin.Manifest.Id == id)?.Registrations.AccountProviders is [var provider] ? provider.Service : null;

    // What a magnet link says its torrent is called, if it does: the link itself is nothing to read
    private static string? MagnetNameOf(Uri reference) =>
        reference.IsAbsoluteUri && reference.Scheme == "magnet" ? HttpUtility.ParseQueryString(reference.Query)["dn"] : null;

    private JobResolver ResolverFor(Uri reference, Uri? destination, string? name)
    {
        // What the user wants of a file of their own is that it goes to the destination, whatever else could be made of it
        if (name == null && app.StorageLocations.TryLocate(reference, out var storage, out _) && storage is DeviceStorage)
        {
            name = NaqelEngine.EngineName;
        }
        var chosen = name == null ? null : app.Manager.Resolvers.Find(name) ?? throw Errors.Invalid("jobs.noSuchResolver", ("resolver", name));
        try
        {
            return app.Manager.Resolvers.Match(reference, destination, name);
        }
        catch (TransferException) when (chosen != null)
        {
            throw ErrorMessages.Create(NaqelErrorCode.UnsupportedLink, "jobs.resolverDoesntTake", ("resolver", chosen.Title), ("link", reference));
        }
    }

    public Task SetResolverAsync(string jobId, string resolver, CancellationToken cancellationToken = default) => Errors.Guard(() =>
    {
        ArgumentNullException.ThrowIfNull(resolver);
        var job = app.Manager.Find(jobId) ?? throw Errors.NotFound("jobs.notFound", ("id", jobId));
        CheckSaves(ResolverFor(job.Reference, job.Destination, resolver), job.Destination);
        return app.Manager.SetResolverAsync(jobId, resolver, cancellationToken);
    });

    public Task<StoredFile> StoreFileAsync(string name, Stream content, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.StoredFiles.StoreAsync(name, content, cancellationToken));
}
