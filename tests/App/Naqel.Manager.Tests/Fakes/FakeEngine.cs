using Naqel.Plugins;

namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// An engine whose transfers the test drives: they report what the test tells them to. It keeps its transfers when the manager
/// disposes it, so a new manager can attach them again, like an engine that keeps its own state.
/// </summary>
public sealed class FakeEngine(string name = "fake", string scheme = "fake") : ITransferEngine
{
    private readonly Lock _lock = new();
    private readonly List<FakeTransfer> _transfers = [];
    private int _ids;

    public string Name { get; } = name;

    public EngineCapabilities Capabilities { get; init; } = new() { Pause = true, TransferLimits = true, EngineLimits = true, DeleteData = true, Seeding = true };

    public IEngineHost? Host { get; private set; }

    /// <summary>The settings a transfer of it can have of its own.</summary>
    public IReadOnlyList<SettingDefinition> TransferSettings { get; init; } = [];

    public EngineLimits? Limits { get; private set; }

    /// <summary>Makes AddAsync fail with this, if set.</summary>
    public Exception? AddFailure { get; set; }

    /// <summary>What AddAsync waits for, if set, like an engine that fetches a torrent first.</summary>
    public Task? AddGate { get; set; }

    /// <summary>Makes AttachAsync forget every transfer, like an engine that lost its state.</summary>
    public bool ForgetTransfers { get; set; }

    public int Starts { get; private set; }

    public IReadOnlyList<FakeTransfer> Transfers
    {
        get
        {
            lock (_lock)
            {
                return [.. _transfers];
            }
        }
    }

    public FakeTransfer Transfer(string transferId) => Transfers.Single(transfer => transfer.Request.TransferId == transferId);

    /// <summary>Which links of its scheme it takes, when not all.</summary>
    public Func<Uri, bool>? Handles { get; init; }

    /// <summary>Where its transfers' content comes from, when it says.</summary>
    public Func<Uri, TransferHost?>? Hosts { get; init; }

    public TransferHost? HostOf(Uri reference) => Hosts?.Invoke(reference);

    public bool CanHandle(Uri reference) => reference.Scheme == scheme && (Handles?.Invoke(reference) ?? true);

    public StorageNeeds Needs { get; set; }

    public Task StartAsync(IEngineHost host, CancellationToken cancellationToken)
    {
        Host = host;
        Starts++;
        return Task.CompletedTask;
    }

    public async Task<IEngineTransfer> AddAsync(TransferRequest request, CancellationToken cancellationToken)
    {
        if (AddGate != null)
        {
            await AddGate;
        }
        if (AddFailure != null)
        {
            throw AddFailure;
        }
        var transfer = new FakeTransfer(this, request, $"{Name}-{Interlocked.Increment(ref _ids)}");
        lock (_lock)
        {
            _transfers.Add(transfer);
        }
        transfer.Report(new TransferSnapshot { State = TransferStatus.Preparing });
        return transfer;
    }

    /// <summary>What taking back a transfer waits for, when not for nothing.</summary>
    public Task<IEngineTransfer?>? Attaching { get; init; }

    public int Attaches { get; private set; }

    public Task<IEngineTransfer?> AttachAsync(TransferRequest request, string engineTransferId, CancellationToken cancellationToken)
    {
        Attaches++;
        if (Attaching != null)
        {
            return Attaching;
        }
        var transfer = ForgetTransfers ? null : Transfers.FirstOrDefault(transfer => transfer.Id == engineTransferId);
        if (transfer != null)
        {
            transfer.Attached++;
            transfer.Request = request;
            transfer.SetSilently(transfer.Snapshot with { State = TransferStatus.Paused });
        }
        return Task.FromResult<IEngineTransfer?>(transfer);
    }

    /// <summary>A transfer's files in its location, by the transfer's id.</summary>
    public Dictionary<string, string[]> Files { get; } = new(StringComparer.Ordinal);

    public Task<IReadOnlyList<string>> FilesOfAsync(TransferRequest request, string engineTransferId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(Files.GetValueOrDefault(request.TransferId) ?? []);

    public Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken)
    {
        Limits = limits;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => default;
}

/// <summary>
/// A transfer of the fake engine, which reports whatever the test makes it do.
/// </summary>
public sealed class FakeTransfer(FakeEngine engine, TransferRequest request, string id) : IEngineTransfer
{
    private volatile TransferSnapshot _snapshot = TransferSnapshot.Empty;

    public string Id { get; } = id;

    public TransferRequest Request { get; set; } = request;

    public TransferSnapshot Snapshot => _snapshot;

    public int Pauses { get; private set; }

    public int Resumes { get; private set; }

    public int Attached { get; set; }

    public bool? RemovedWithData { get; private set; }

    public TransferLimits? Limits { get; private set; }

    public void Report(TransferSnapshot snapshot)
    {
        _snapshot = snapshot;
        engine.Host!.Report(Request.TransferId, snapshot);
    }

    public void SetSilently(TransferSnapshot snapshot) => _snapshot = snapshot;

    public void Transfer(long transferred, long total = 1_000) =>
        Report(new TransferSnapshot { State = TransferStatus.Transferring, Transferred = transferred, Total = total });

    public void Complete(bool seeding = false) => Complete("file.bin", seeding);

    /// <summary>Completes as a transfer of one file, saved under <paramref name="name"/>.</summary>
    public void Complete(string name, bool seeding = false) => Report(new TransferSnapshot
    {
        State = seeding ? TransferStatus.Seeding : TransferStatus.Completed,
        Transferred = 1_000,
        Total = 1_000,
        ContentComplete = true,
        Files = [new TransferFile("", name, 1_000, 1_000, Done: true, Location: "/downloads/" + name)]
    });

    /// <summary>Fails, asked to come back after <paramref name="retryDelay"/>, if any.</summary>
    public void Fail(TransferErrorKind kind = TransferErrorKind.Network, TimeSpan? retryDelay = null) =>
        Report(_snapshot with { State = TransferStatus.Failed, Error = new TransferError(kind, "It broke", IsTransient: true) { RetryDelay = retryDelay } });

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
        Report(_snapshot with { State = TransferStatus.Paused });
    }

    public Task ResumeAsync(CancellationToken cancellationToken)
    {
        Resumes++;
        Report(_snapshot with { State = _snapshot.ContentComplete ? TransferStatus.Seeding : TransferStatus.Transferring, Error = null });
        return Task.CompletedTask;
    }

    /// <summary>What it still does as it's removed, like an engine whose run is only stopping.</summary>
    public Func<Task>? Removing { get; set; }

    public async Task RemoveAsync(bool deleteData, CancellationToken cancellationToken)
    {
        if (Removing is { } removing)
        {
            await removing();
        }
        RemovedWithData = deleteData;
    }

    public Task SetLimitsAsync(TransferLimits limits, CancellationToken cancellationToken)
    {
        Limits = limits;
        return Task.CompletedTask;
    }
}
