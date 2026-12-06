using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed class JobOperations(NaqelApp app) : IJobOperations
{
    public Task<IReadOnlyList<JobInfo>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(app.Manager.Jobs);

    public Task<JobInfo> GetAsync(string jobId, CancellationToken cancellationToken = default) =>
        app.Manager.Find(jobId) is { } job ? Task.FromResult(job) : Task.FromException<JobInfo>(Errors.NotFound($"There's no job {jobId}"));

    public Task<JobInfo> AddAsync(AddJobRequest request, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Reference is not { IsAbsoluteUri: true })
        {
            throw Errors.Invalid("A job needs an absolute link");
        }
        var destination = request.Destination ?? app.CurrentSettings.DefaultDestination
            ?? throw Errors.Invalid("The job has no destination, and there's no default destination");
        CheckDestination(destination);
        // A job that doesn't say how many connections it may use gets the setting's, kept with it
        var limits = request.Limits ?? JobLimits.None;
        if (limits.MaxConnections == null)
        {
            limits = limits with { MaxConnections = app.CurrentSettings.ConnectionsPerJob };
        }
        return await app.Manager.AddAsync(request.Reference, destination, request.Labels, limits, cancellationToken).ConfigureAwait(false);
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
            throw Errors.Invalid($"{destination} isn't an absolute destination");
        }
        if (destination.Scheme == StorageLocations.Scheme)
        {
            if (!app.StorageLocations.TryLocate(destination, out _, out _))
            {
                throw Errors.Invalid($"There's no storage location {destination.Host}");
            }
        }
        else if (destination.IsFile && !app.Options.LocalFiles)
        {
            throw Errors.Invalid($"This Naqel saves only to its storage locations, not to {destination}");
        }
        else if (!app.PluginSet.TargetResolvers.Any(resolver => resolver.CanResolve(destination)))
        {
            throw new NaqelException(NaqelErrorCode.UnsupportedLink, $"Nothing can save to {destination}: no plugin uploads to {destination.Scheme} links");
        }
    }
}
