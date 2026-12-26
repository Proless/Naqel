using System.Globalization;
using MonoTorrent;
using MonoTorrent.Client;
using Naqel.Plugins;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// One torrent as a job: what MonoTorrent's manager does becomes the job's snapshot, and once the content is complete
/// it seeds until it has uploaded the engine's seed ratio of its size, then stops and completes.
/// </summary>
internal sealed class TorrentJob : IEngineJob, IDisposable
{
    /// <summary>The engine state's key for what the torrent uploaded before the engine last started, for its ratio.</summary>
    public const string UploadedKey = "uploaded";

    private readonly BitTorrentEngine _engine;
    private JobRequest _request;
    private readonly Lock _lock = new();
    // MonoTorrent refuses to stop a torrent that's stopping, so starting and stopping it take turns
    private readonly SemaphoreSlim _control = new(1, 1);
    private long _uploaded;
    private long _sentSinceStart;
    private bool _completed;
    private bool _filesChosen;
    private volatile bool _moving;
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

    /// <summary>Its peers, its trackers and the torrent itself, as they are now (<see cref="TorrentView"/>).</summary>
    public async Task<PluginView?> GetViewAsync(CancellationToken cancellationToken) =>
        TorrentView.Of(Manager, await Manager.GetPeersAsync().ConfigureAwait(false));

    public Task SetLimitsAsync(JobLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return Manager.UpdateSettingsAsync(BitTorrentEngine.SettingsOf(limits));
    }

    /// <summary>
    /// Leaves out the files the job didn't choose, once the torrent's files are known: at once for a torrent file, and
    /// for a magnet link once a peer has sent what it holds. MonoTorrent doesn't keep the choice, so it's made again
    /// whenever the torrent is added to the engine.
    /// </summary>
    public async Task ChooseFilesAsync()
    {
        if (_filesChosen || !Manager.HasMetadata)
        {
            return;
        }
        _filesChosen = true;
        var chosen = TorrentFiles.ChosenOrAll(_request.Settings, Manager.Files.Count);
        await PlaceAsync(chosen).ConfigureAwait(false);
        if (chosen == null)
        {
            return;
        }
        for (var i = 0; i < Manager.Files.Count; i++)
        {
            if (!chosen.Contains(i))
            {
                await Manager.SetFilePriorityAsync(Manager.Files[i], Priority.DoNotDownload).ConfigureAwait(false);
            }
        }
    }

    // Where the user's rules say what it holds goes, if they say, which for a magnet link is known only now, before
    // anything of it is downloaded: MonoTorrent moves only a torrent that's stopped
    private async Task PlaceAsync(IReadOnlySet<int>? chosen)
    {
        var destination = await _engine.Host.PlaceAsync(_request, TorrentFiles.ContentOf(Manager.Torrent!, chosen), CancellationToken.None).ConfigureAwait(false);
        if (destination == _request.Destination || BitTorrentEngine.LocalPathOf(_engine.Host, destination) is not { } folder)
        {
            return;
        }
        var runs = Manager.State is not (TorrentState.Stopped or TorrentState.Paused or TorrentState.Error);
        _moving = true;
        try
        {
            // MonoTorrent takes where the files themselves go, which for several is a folder of the torrent's name
            var files = Path.GetFullPath(Path.Combine(folder, Path.GetRelativePath(Manager.SavePath, Manager.ContainingDirectory)));
            var before = Folders();
            await StopTorrentAsync().ConfigureAwait(false);
            await Manager.MoveFilesAsync(files, overWriteExisting: false).ConfigureAwait(false);
            DeleteEmpty(before);
            _request = _request with { Destination = destination };
            if (runs)
            {
                await Manager.StartAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _moving = false;
        }
    }

    /// <summary>
    /// Goes on with its files where the user moved them, their full paths in the torrent's order. MonoTorrent takes a file
    /// that isn't where it was as moved, and moves only those of a torrent that's stopped, as the manager stopped it.
    /// </summary>
    public async Task MovedAsync(Uri destination, IReadOnlyList<string> files)
    {
        await StopTorrentAsync().ConfigureAwait(false);
        for (var i = 0; i < Manager.Files.Count; i++)
        {
            if (Manager.Files[i].FullPath != files[i])
            {
                await Manager.MoveFileAsync(Manager.Files[i], files[i]).ConfigureAwait(false);
            }
        }
        _request = _request with { Destination = destination };
    }

    /// <summary>
    /// The folders its files are in now, with those they're in, below the one it saves to: the torrent's own, and none for
    /// a file the user moved elsewhere. MonoTorrent leaves them when it moves or deletes the files (<see cref="DeleteEmpty"/>).
    /// </summary>
    public IReadOnlyList<string> Folders()
    {
        if (BitTorrentEngine.LocalPathOf(_engine.Host, _request.Destination) is not { } destination)
        {
            return [];
        }
        var within = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination)) + Path.DirectorySeparatorChar;
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Manager.Files)
        {
            for (var folder = Path.GetDirectoryName(file.FullPath); folder != null && folder.StartsWith(within, StringComparison.Ordinal) && folders.Add(folder);)
            {
                folder = Path.GetDirectoryName(folder);
            }
        }
        return [.. folders];
    }

    /// <summary>Deletes those of its folders nothing is in anymore; one that can't be deleted stays, as it's only a folder.</summary>
    public static void DeleteEmpty(IReadOnlyList<string> folders)
    {
        // The innermost first, which their own may be empty without
        foreach (var folder in folders.OrderByDescending(folder => folder.Length))
        {
            try
            {
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    Directory.Delete(folder);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Reports its progress, and completes a seeding torrent that has uploaded its share, once.</summary>
    public async Task TickAsync(CancellationToken cancellationToken)
    {
        await ChooseFilesAsync().ConfigureAwait(false);
        var shared = Manager.State == TorrentState.Seeding && SharedEnough;
        bool completing;
        lock (_lock)
        {
            completing = shared && !_completed;
            _completed |= shared;
        }
        if (completing)
        {
            try
            {
                await StopTorrentAsync().ConfigureAwait(false);
            }
            catch
            {
                // Still seeding, so the next check stops it
                lock (_lock)
                {
                    _completed = false;
                }
                throw;
            }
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
            // MonoTorrent fails to wait for a torrent to stop that's still starting, such as one paused right after it was
            // resumed, so it's let start first, and asked again where that wasn't seen in time
            for (var tries = 0; Manager.State is not (TorrentState.Stopped or TorrentState.Error); tries++)
            {
                for (var waits = 0; Manager.State == TorrentState.Starting && waits < 100; waits++)
                {
                    await Task.Delay(20).ConfigureAwait(false);
                }
                try
                {
                    await Manager.StopAsync().ConfigureAwait(false);
                    break;
                }
                catch (ObjectDisposedException) when (tries < 5)
                {
                    await Task.Delay(50).ConfigureAwait(false);
                }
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
        // Stopped for a moment, to go on elsewhere, isn't paused
        if (_moving)
        {
            return;
        }
        var snapshot = SnapshotOf();
        lock (_lock)
        {
            _snapshot = snapshot;
        }
        _engine.Host.Report(_request.JobId, snapshot);
    }

    // The files it downloads: those chosen, once they're known
    private IEnumerable<ITorrentManagerFile> Wanted => Manager.Files.Where(file => file.Priority != Priority.DoNotDownload);

    // All it downloads is there: the whole torrent, or every file chosen of it, after which MonoTorrent seeds
    private bool ContentComplete => Manager.HasMetadata && (Manager.Complete || Wanted.All(file => file.BitField.AllTrue));

    private bool SharedEnough
    {
        get
        {
            var size = Manager.HasMetadata ? Wanted.Sum(file => file.Length) : 0;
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
        var files = Wanted.Select(file => new JobFile(
            file.Path.Replace('\\', '/'),
            Path.GetFileName(file.Path),
            file.Length,
            file.BytesDownloaded(),
            file.BitField.AllTrue)).ToList();
        var complete = ContentComplete;
        var uploaded = Uploaded;
        var size = torrent != null ? files.Sum(file => file.Length ?? 0) : 0;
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
            // Until it has stopped, MonoTorrent has its files open, which on Windows keeps others from moving or opening them
            State = !completed ? StateOf(Manager.State, complete)
                : Manager.State is TorrentState.Stopped or TorrentState.Error ? JobState.Completed
                : JobState.Seeding,
            Transferred = files.Sum(file => file.Transferred),
            Total = torrent != null ? size : null,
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
