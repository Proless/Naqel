using System.Globalization;

namespace Naqel.Plugins.Testing;

/// <summary>
/// The jobs in a test: those a test puts there and those the plugin adds, which stay in the queue.
/// </summary>
public sealed class FakeJobs : IJobs
{
    private readonly List<JobInfo> _jobs = [];
    private readonly List<NewJob> _added = [];

    /// <inheritdoc />
    public IReadOnlyList<JobInfo> All => [.. _jobs];

    /// <summary>What the plugin added, as it said it.</summary>
    public IReadOnlyList<NewJob> Added => [.. _added];

    /// <summary>
    /// Puts a job there, such as one the user added, or in the place of the one with its id, such as one that completed.
    /// </summary>
    public void Set(JobInfo job)
    {
        ArgumentNullException.ThrowIfNull(job);
        var index = _jobs.FindIndex(known => known.Id == job.Id);
        if (index < 0)
        {
            _jobs.Add(job);
        }
        else
        {
            _jobs[index] = job;
        }
    }

    /// <inheritdoc />
    public Task<JobInfo> AddAsync(NewJob job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        cancellationToken.ThrowIfCancellationRequested();
        _added.Add(job);
        var info = new JobInfo
        {
            Id = string.Create(CultureInfo.InvariantCulture, $"added-{_added.Count}"),
            Reference = job.Reference,
            Destination = job.Destination ?? new Uri("location://downloads/"),
            Engine = job.Resolver ?? "naqel",
            Resolver = job.Resolver ?? "naqel",
            Folder = job.Folder,
            GivenTitle = job.Title,
            Labels = job.Labels.ToHashSet(StringComparer.Ordinal),
            WriteMode = job.WriteMode ?? Naqel.Storage.WriteMode.KeepBoth
        };
        _jobs.Add(info);
        return Task.FromResult(info);
    }
}
