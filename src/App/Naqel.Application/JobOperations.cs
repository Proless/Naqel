using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed class JobOperations(NaqelApp app) : IJobOperations
{
    public Task<IReadOnlyList<JobInfo>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(app.Manager.Jobs);

    public Task<JobInfo> GetAsync(string jobId, CancellationToken cancellationToken = default) =>
        app.Manager.Find(jobId) is { } job ? Task.FromResult(job) : Task.FromException<JobInfo>(Errors.NotFound("jobs.notFound", ("id", jobId)));

    public Task<JobInfo> AddAsync(AddJobRequest request, CancellationToken cancellationToken = default) => AddAsync(request, addedBy: null, cancellationToken);

    /// <summary>
    /// Adds a job a plugin adds itself, as the user's are, with what's wrong in the plugin contracts' terms.
    /// </summary>
    internal async Task<JobInfo> AddForPluginAsync(string pluginId, JobToAdd job, CancellationToken cancellationToken)
    {
        try
        {
            return await AddAsync(new AddJobRequest(job.Reference)
            {
                Destination = job.Destination,
                Labels = job.Labels,
                WriteMode = job.WriteMode,
                Engine = job.Engine,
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
        // The engine chosen, or else the first that handles the link, which gets only its own settings, checked as a
        // plugin's are
        var engine = EngineFor(request.Reference, request.Engine);
        // Where the rules say, by what's known now, and again once the engine knows what the job holds
        var byRules = request.Destination == null && app.CurrentSettings.Rules.Count > 0;
        var destination = request.Destination
            ?? app.Rules.Find(request.Reference, engine, request.Labels, content: null)
            ?? app.CurrentSettings.DefaultDestination
            ?? throw Errors.Invalid("jobs.noDestination");
        CheckDestination(destination);
        // A job that doesn't say what to do with a file that's there gets the setting's, kept with it
        var writeMode = request.WriteMode ?? app.CurrentSettings.WriteMode;
        if (!Enum.IsDefined(writeMode))
        {
            throw Errors.Invalid("jobs.writeMode");
        }
        // A job that doesn't say how many connections it may use gets the setting's, kept with it
        var limits = request.Limits ?? JobLimits.None;
        if (limits.MaxConnections == null)
        {
            limits = limits with { MaxConnections = app.CurrentSettings.ConnectionsPerJob };
        }
        if (request.Settings.GetValueOrDefault(engine.Name) is { } settings)
        {
            CheckSettings(engine, settings);
        }
        var data = new Dictionary<string, string>();
        if (addedBy != null)
        {
            data[JobData.AddedBy] = addedBy;
        }
        if (byRules)
        {
            data[JobData.ByRules] = "true";
        }
        return app.Manager.Prepare(request.Reference, destination, request.Labels, limits, writeMode, engine.Name, request.Settings, data);
    }

    public Task<InspectedLink> InspectAsync(InspectLinkRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Reference is not { IsAbsoluteUri: true })
        {
            throw Errors.Invalid("jobs.linkNotAbsolute");
        }
        var engine = EngineFor(request.Reference, request.Engine);
        CheckSettings(engine, request.Settings);
        try
        {
            return new InspectedLink(engine.Name, await engine.InspectAsync(request.Reference, request.Settings, cancellationToken).ConfigureAwait(false));
        }
        catch (TransferException ex) when (ex.Kind == TransferErrorKind.Unauthorized && ServiceOf(engine) is { } service)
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

    public Task PauseAsync(string jobId, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.PauseAsync(jobId, cancellationToken));

    public Task ResumeAsync(string jobId, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.ResumeAsync(jobId, cancellationToken));

    public Task RemoveAsync(string jobId, bool deleteData = false, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.RemoveAsync(jobId, deleteData, cancellationToken));

    public Task SetLimitsAsync(string jobId, JobLimits limits, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.SetJobLimitsAsync(jobId, limits, cancellationToken));

    public Task SetLabelsAsync(string jobId, IReadOnlyCollection<string> labels, CancellationToken cancellationToken = default) =>
        Errors.Guard(() => app.Manager.SetLabelsAsync(jobId, labels, cancellationToken));

    private static void CheckSettings(ITransferEngine engine, IReadOnlyDictionary<string, string> settings)
    {
        foreach (var key in settings.Keys.Where(key => engine.JobSettings.All(definition => definition.Key != key)))
        {
            throw Errors.Invalid("settings.unknown", ("key", key));
        }
        foreach (var definition in engine.JobSettings)
        {
            SettingRules.Check(definition, settings.GetValueOrDefault(definition.Key));
        }
    }

    // The service an engine's links may need an account at: the one its plugin signs in to
    private string? ServiceOf(ITransferEngine engine) =>
        app.PluginSet.Plugins.FirstOrDefault(plugin => plugin.Registrations.Engines.Contains(engine))?.Registrations.AccountProviders is [var provider] ? provider.Service : null;

    private ITransferEngine EngineFor(Uri reference, string? name)
    {
        if (name != null && app.Manager.Engines.All(engine => engine.Name != name))
        {
            throw Errors.Invalid("jobs.noSuchEngine", ("engine", name));
        }
        try
        {
            return app.Manager.EngineFor(reference, name);
        }
        catch (TransferException) when (name != null)
        {
            throw ErrorMessages.Create(NaqelErrorCode.UnsupportedLink, "jobs.engineDoesntHandle", ("engine", name), ("link", reference));
        }
    }

    // Saving to a location that isn't there, to a local path where Naqel doesn't save to local paths, or where nothing
    // can save to, such as a link no plugin uploads to, fails now rather than when the job starts. A server uploads to
    // links as the desktop app does; only its own files are out of reach, except through its locations.
    internal void CheckDestination(Uri destination)
    {
        if (!destination.IsAbsoluteUri)
        {
            throw Errors.Invalid("jobs.destinationNotAbsolute", ("destination", destination));
        }
        if (destination.Scheme == StorageLocations.Scheme)
        {
            if (!app.StorageLocations.TryLocate(destination, out _, out _))
            {
                throw Errors.Invalid("jobs.noSuchLocation", ("name", destination.Host));
            }
        }
        else if (destination.IsFile && !app.Options.LocalFiles)
        {
            throw Errors.Invalid("jobs.locationsOnly", ("destination", destination));
        }
        else if (!app.PluginSet.TargetResolvers.Any(resolver => resolver.CanResolve(destination)))
        {
            throw ErrorMessages.Create(NaqelErrorCode.UnsupportedLink, "jobs.nothingUploads", ("destination", destination), ("scheme", destination.Scheme));
        }
    }
}
