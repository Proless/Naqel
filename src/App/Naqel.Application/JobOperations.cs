using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed class JobOperations(NaqelApp app) : IJobOperations
{
    public Task<IReadOnlyList<JobInfo>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(app.Manager.Jobs);

    public Task<JobInfo> GetAsync(string jobId, CancellationToken cancellationToken = default) =>
        app.Manager.Find(jobId) is { } job ? Task.FromResult(job) : Task.FromException<JobInfo>(Errors.NotFound("jobs.notFound", ("id", jobId)));

    public Task<JobInfo> AddAsync(AddJobRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Reference is not { IsAbsoluteUri: true })
        {
            throw Errors.Invalid("jobs.linkNotAbsolute");
        }
        var destination = request.Destination ?? app.CurrentSettings.DefaultDestination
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
        return await app.Manager.AddAsync(request.Reference, destination, request.Labels, limits, writeMode, cancellationToken).ConfigureAwait(false);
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
