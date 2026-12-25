using Naqel.Plugins;

namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// An engine whose jobs the test drives: they report what the test tells them to. It keeps its jobs when the manager
/// disposes it, so a new manager can attach them again, like an engine that keeps its own state.
/// </summary>
public sealed class FakeEngine(string name = "fake", string scheme = "fake") : ITransferEngine
{
    private readonly Lock _lock = new();
    private readonly List<FakeJob> _jobs = [];
    private int _ids;

    public string Name { get; } = name;

    public EngineCapabilities Capabilities { get; init; } = new() { Pause = true, JobLimits = true, EngineLimits = true, DeleteData = true, Seeding = true };

    public IEngineHost? Host { get; private set; }

    /// <summary>The settings a job of it can have of its own.</summary>
    public IReadOnlyList<SettingDefinition> JobSettings { get; init; } = [];

    public EngineLimits? Limits { get; private set; }

    /// <summary>Makes AddAsync fail with this, if set.</summary>
    public Exception? AddFailure { get; set; }

    /// <summary>What AddAsync waits for, if set, like an engine that fetches a torrent first.</summary>
    public Task? AddGate { get; set; }

    /// <summary>Makes AttachAsync forget every job, like an engine that lost its state.</summary>
    public bool ForgetJobs { get; set; }

    public int Starts { get; private set; }

    public IReadOnlyList<FakeJob> Jobs
    {
        get
        {
            lock (_lock)
            {
                return [.. _jobs];
            }
        }
    }

    public FakeJob Job(string jobId) => Jobs.Single(job => job.Request.JobId == jobId);

    /// <summary>Which links of its scheme it takes, when not all.</summary>
    public Func<Uri, bool>? Handles { get; init; }

    /// <summary>Where its jobs' content comes from, when it says.</summary>
    public Func<Uri, JobHost?>? Hosts { get; init; }

    public JobHost? HostOf(Uri reference) => Hosts?.Invoke(reference);

    public bool CanHandle(Uri reference) => reference.Scheme == scheme && (Handles?.Invoke(reference) ?? true);

    /// <summary>Why it can't save to a destination, if it can't: the destinations it refuses, by scheme.</summary>
    public string? RefusedScheme { get; set; }

    public string? CannotSaveTo(Uri destination) => destination.Scheme == RefusedScheme ? $"It can't save to {destination.Scheme} links" : null;

    public Task StartAsync(IEngineHost host, CancellationToken cancellationToken)
    {
        Host = host;
        Starts++;
        return Task.CompletedTask;
    }

    public async Task<IEngineJob> AddAsync(JobRequest request, CancellationToken cancellationToken)
    {
        if (AddGate != null)
        {
            await AddGate;
        }
        if (AddFailure != null)
        {
            throw AddFailure;
        }
        var job = new FakeJob(this, request, $"{Name}-{Interlocked.Increment(ref _ids)}");
        lock (_lock)
        {
            _jobs.Add(job);
        }
        job.Report(new JobSnapshot { State = JobState.Preparing });
        return job;
    }

    public Task<IEngineJob?> AttachAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken)
    {
        var job = ForgetJobs ? null : Jobs.FirstOrDefault(job => job.Id == engineJobId);
        if (job != null)
        {
            job.Attached++;
            job.Request = request;
            job.SetSilently(job.Snapshot with { State = JobState.Paused });
        }
        return Task.FromResult<IEngineJob?>(job);
    }

    /// <summary>A job's files in its location, by the job's id.</summary>
    public Dictionary<string, string[]> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>What it was told was moved, by the job's id.</summary>
    public List<(string JobId, ItemMove Move)> Moved { get; } = [];

    /// <summary>Makes FilesMovedAsync fail for this job, if set.</summary>
    public string? CantFollow { get; set; }

    public Task<IReadOnlyList<string>> FilesOfAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(Files.GetValueOrDefault(request.JobId) ?? []);

    public Task FilesMovedAsync(JobRequest request, string engineJobId, ItemMove move, CancellationToken cancellationToken)
    {
        Moved.Add((request.JobId, move));
        return request.JobId == CantFollow ? throw new InvalidOperationException("It can't follow") : Task.CompletedTask;
    }

    public Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken)
    {
        Limits = limits;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => default;
}

/// <summary>
/// A job of the fake engine, which reports whatever the test makes it do.
/// </summary>
public sealed class FakeJob(FakeEngine engine, JobRequest request, string id) : IEngineJob
{
    private volatile JobSnapshot _snapshot = JobSnapshot.Empty;

    public string Id { get; } = id;

    public JobRequest Request { get; set; } = request;

    public JobSnapshot Snapshot => _snapshot;

    public int Pauses { get; private set; }

    public int Resumes { get; private set; }

    public int Attached { get; set; }

    public bool? RemovedWithData { get; private set; }

    public JobLimits? Limits { get; private set; }

    public void Report(JobSnapshot snapshot)
    {
        _snapshot = snapshot;
        engine.Host!.Report(Request.JobId, snapshot);
    }

    public void SetSilently(JobSnapshot snapshot) => _snapshot = snapshot;

    public void Transfer(long transferred, long total = 1_000) =>
        Report(new JobSnapshot { State = JobState.Transferring, Transferred = transferred, Total = total });

    public void Complete(bool seeding = false) => Complete("file.bin", seeding);

    /// <summary>Completes as a job of one file, saved under <paramref name="name"/>.</summary>
    public void Complete(string name, bool seeding = false) => Report(new JobSnapshot
    {
        State = seeding ? JobState.Seeding : JobState.Completed,
        Transferred = 1_000,
        Total = 1_000,
        ContentComplete = true,
        Files = [new JobFile("", name, 1_000, 1_000, Done: true, Location: "/downloads/" + name)]
    });

    /// <summary>Fails, asked to come back after <paramref name="retryDelay"/>, if any.</summary>
    public void Fail(TransferErrorKind kind = TransferErrorKind.Network, TimeSpan? retryDelay = null) =>
        Report(_snapshot with { State = JobState.Failed, Error = new JobError(kind, "It broke", IsTransient: true) { RetryDelay = retryDelay } });

    /// <summary>When set, pausing waits for it before it reports, as an engine does that stops a run first.</summary>
    public Task? PauseGate { get; set; }

    /// <summary>When set, pausing fails with it.</summary>
    public Exception? PauseFailure { get; set; }

    public async Task PauseAsync(CancellationToken cancellationToken)
    {
        if (PauseFailure is { } failure)
        {
            throw failure;
        }
        Pauses++;
        if (PauseGate is { } gate)
        {
            await gate;
        }
        Report(_snapshot with { State = JobState.Paused });
    }

    public Task ResumeAsync(CancellationToken cancellationToken)
    {
        Resumes++;
        Report(_snapshot with { State = _snapshot.ContentComplete ? JobState.Seeding : JobState.Transferring, Error = null });
        return Task.CompletedTask;
    }

    public Task RemoveAsync(bool deleteData, CancellationToken cancellationToken)
    {
        RemovedWithData = deleteData;
        return Task.CompletedTask;
    }

    public Task SetLimitsAsync(JobLimits limits, CancellationToken cancellationToken)
    {
        Limits = limits;
        return Task.CompletedTask;
    }
}
