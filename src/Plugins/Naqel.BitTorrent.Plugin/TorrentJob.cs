using System.Globalization;
using MonoTorrent;
using MonoTorrent.Client;
using Naqel.Plugins;

namespace Naqel.BitTorrent.Plugin;

/// <summary>
/// One torrent as a job: what MonoTorrent's manager does becomes the job's snapshot, and once the content is complete
/// it seeds until it has uploaded the engine's seed ratio of its size, then stops and completes.
/// </summary>
internal sealed class TorrentJob : IEngineJob, IDisposable
{
    /// <summary>The engine state's key for what the torrent uploaded before the engine last started, for its ratio.</summary>
    public const string UploadedKey = "uploaded";

    private readonly BitTorrentEngine _engine;
    private readonly JobRequest _request;
    private readonly Lock _lock = new();
    // MonoTorrent refuses to stop a torrent that's stopping, so starting and stopping it take turns
    private readonly SemaphoreSlim _control = new(1, 1);
    private long _uploaded;
    private long _sentSinceStart;
    private bool _completed;
    private JobSnapshot _snapshot = JobSnapshot.Empty;

    public TorrentJob(BitTorrentEngine engine, JobRequest request, TorrentManager manager, long uploadedBefore)
    {
        _engine = engine;
        _request = request;
        Manager = manager;
        _uploaded = uploadedBefore;
        Id = BitTorrentEngine.IdOf(manager);
        manager.TorrentStateChanged += (_, e) => OnStateChanged(e.NewState);
    }

    public string Id { get; }

    public TorrentManager Manager { get; }

    public JobSnapshot Snapshot
    {
        get
        {
            lock (_lock)
            {
                return _snapshot;
            }
        }
    }

    /// <summary>All it uploaded, across the engine's restarts.</summary>
    public long Uploaded
    {
        get
        {
            lock (_lock)
            {
                var sent = Manager.Monitor.DataBytesSent;
                // The monitor starts again from 0 when the torrent starts again
                if (sent < _sentSinceStart)
                {
                    _sentSinceStart = 0;
                }
                _uploaded += sent - _sentSinceStart;
                _sentSinceStart = sent;
                return _uploaded;
            }
        }
    }

    public async Task PauseAsync(CancellationToken cancellationToken)
    {
        await StopTorrentAsync().ConfigureAwait(false);
        await KeepUploadedAsync(cancellationToken).ConfigureAwait(false);
        Report();
    }

    public async Task ResumeAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _completed = false;
        }
        await _control.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Manager.State is TorrentState.Stopped or TorrentState.Paused or TorrentState.Error)
            {
                await Manager.StartAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _control.Release();
        }
        Report();
    }

    public Task RemoveAsync(bool deleteData, CancellationToken cancellationToken) => _engine.RemoveAsync(this, deleteData);

    public Task SetLimitsAsync(JobLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return Manager.UpdateSettingsAsync(BitTorrentEngine.SettingsOf(limits));
    }

    /// <summary>Reports its progress, and completes a seeding torrent that has uploaded its share, once.</summary>
    public async Task TickAsync(CancellationToken cancellationToken)
    {
        var shared = Manager.State == TorrentState.Seeding && SharedEnough;
        bool completing;
        lock (_lock)
        {
            completing = shared && !_completed;
            _completed |= shared;
        }
        if (completing)
        {
            await StopTorrentAsync().ConfigureAwait(false);
            await KeepUploadedAsync(cancellationToken).ConfigureAwait(false);
        }
        Report();
    }

    /// <summary>Stops the torrent, unless it's stopped already.</summary>
    public async Task StopTorrentAsync()
    {
        await _control.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Manager.State is not (TorrentState.Stopped or TorrentState.Error))
            {
                await Manager.StopAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _control.Release();
        }
    }

    public void Dispose() => _control.Dispose();

    // A torrent that's done seeds only until it has shared enough, which it may have at once, as with a ratio of 0; that
    // waits for no tick, so nobody downloads from a torrent that shouldn't seed
    private void OnStateChanged(TorrentState state)
    {
        Report();
        if (state == TorrentState.Seeding)
        {
            _ = _engine.TickAsync(this);
        }
    }

    /// <summary>Keeps what it uploaded, so its ratio counts it after a restart.</summary>
    public Task KeepUploadedAsync(CancellationToken cancellationToken) =>
        _engine.Host.State.SetAsync(_request.JobId, UploadedKey, Uploaded.ToString(CultureInfo.InvariantCulture), cancellationToken);

    /// <summary>Tells the manager what it's doing now.</summary>
    public void Report()
    {
        var snapshot = SnapshotOf();
        lock (_lock)
        {
            _snapshot = snapshot;
        }
        _engine.Host.Report(_request.JobId, snapshot);
    }

    private bool SharedEnough
    {
        get
        {
            var size = Manager.Torrent?.Size ?? 0;
            return _engine.Options.SeedRatio <= 0 || size > 0 && Uploaded >= _engine.Options.SeedRatio * size;
        }
    }

    private JobSnapshot SnapshotOf()
    {
        bool completed;
        lock (_lock)
        {
            completed = _completed;
        }
        var torrent = Manager.Torrent;
        var files = Manager.Files.Select(file => new JobFile(
            file.Path.Replace('\\', '/'),
            Path.GetFileName(file.Path),
            file.Length,
            file.BytesDownloaded(),
            file.BitField.AllTrue)).ToList();
        var complete = Manager.Complete;
        var uploaded = Uploaded;
        var size = torrent?.Size ?? 0;
        // A row shows the first few: the seeds and peers it's connected to, and its ratio once its size is known
        List<EngineFact> facts =
        [
            EngineFact.NumberOf("seeds", "Seeds", FactKind.Count, Manager.Peers.Seeds),
            EngineFact.NumberOf("peers", "Peers", FactKind.Count, Manager.Peers.Leechs)
        ];
        if (size > 0)
        {
            facts.Add(EngineFact.NumberOf("ratio", "Ratio", FactKind.Ratio, (double)uploaded / size));
        }
        facts.Add(EngineFact.NumberOf("uploaded", "Uploaded", FactKind.Bytes, uploaded));
        facts.Add(EngineFact.NumberOf("uploading", "Uploading", FactKind.Rate, Manager.Monitor.UploadRate));
        return new JobSnapshot
        {
            State = completed ? JobState.Completed : StateOf(Manager.State, complete),
            Transferred = files.Sum(file => file.Transferred),
            Total = torrent?.Size,
            Rate = Manager.State == TorrentState.Seeding ? Manager.Monitor.UploadRate : Manager.Monitor.DownloadRate,
            ContentComplete = complete,
            Files = files,
            Error = Manager.Error is { } error ? new JobError(TransferErrorKind.Unknown, error.Exception.Message, IsTransient: false) : null,
            Facts = facts
        };
    }

    private static JobState StateOf(TorrentState state, bool complete) => state switch
    {
        TorrentState.Starting or TorrentState.Metadata or TorrentState.FetchingHashes => JobState.Preparing,
        TorrentState.Hashing => JobState.Checking,
        TorrentState.Downloading => JobState.Transferring,
        TorrentState.Seeding => JobState.Seeding,
        TorrentState.Error => JobState.Failed,
        // Stopped, paused, stopping, or hashing paused: a torrent that's complete and stopped has done its seeding
        _ => complete ? JobState.Completed : JobState.Paused
    };
}
