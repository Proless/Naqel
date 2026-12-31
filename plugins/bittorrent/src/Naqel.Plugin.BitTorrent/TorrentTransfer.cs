using System.Collections.Concurrent;
using System.Globalization;
using MonoTorrent;
using MonoTorrent.Client;
using Naqel.Plugins;

namespace Naqel.Plugin.BitTorrent;

/// <summary>
/// One torrent as a transfer: it runs (<see cref="TorrentRun"/>) from when it's added or resumed until it's paused, has shared
/// enough or fails, and says what it's doing meanwhile, also while MonoTorrent doesn't have it.
/// </summary>
internal sealed class TorrentTransfer : IEngineTransfer, IDisposable
{
    /// <summary>The engine state's key for what the torrent uploaded, for its ratio.</summary>
    public const string UploadedKey = "uploaded";

    private readonly BitTorrentEngine _engine;
    private readonly Lock _lock = new();
    // Pausing, resuming and removing it take turns
    private readonly SemaphoreSlim _control = new(1, 1);
    private readonly ConcurrentDictionary<int, SavedFile> _saved = new();
    private CancellationTokenSource _stopping = new();
    private Task _run = Task.CompletedTask;
    private bool _runs;
    private TransferStatus _phase;
    private TransferError? _error;
    private TransferSnapshot _snapshot = TransferSnapshot.Empty;
    private IReadOnlyList<TransferFile>? _wholeFiles;
    private long _uploaded;
    private long _sentSinceStart;
    private long _checked;

    /// <summary>A torrent's transfer, which doesn't run yet (<see cref="Start"/>).</summary>
    /// <param name="engine">The engine</param>
    /// <param name="request">The transfer</param>
    /// <param name="id">The torrent's info hash</param>
    /// <param name="magnet">The link it's known by</param>
    /// <param name="torrent">The torrent, or <c>null</c> until a peer sent what the link stands for</param>
    /// <param name="progress">What was kept of its pieces</param>
    /// <param name="uploaded">What it uploaded before</param>
    public TorrentTransfer(BitTorrentEngine engine, TransferRequest request, string id, MagnetLink? magnet, Torrent? torrent, string? progress, long uploaded)
    {
        _engine = engine;
        Request = request;
        Limits = request.Limits;
        Id = id;
        Magnet = magnet;
        _uploaded = uploaded;
        if (torrent != null)
        {
            Learned(torrent, progress);
        }
        _phase = Progress?.Complete == true ? TransferStatus.Completed : TransferStatus.Paused;
    }

    public string Id { get; }

    /// <summary>The transfer, with where it goes once that's known.</summary>
    public TransferRequest Request { get; private set; }

    /// <summary>Its limits, as they are now.</summary>
    public TransferLimits Limits { get; private set; }

    /// <summary>The link it was added with, if it was one.</summary>
    public MagnetLink? Magnet { get; }

    /// <summary>The torrent, once it's known.</summary>
    public Torrent? Torrent { get; private set; }

    /// <summary>Where its content goes, once it's known.</summary>
    public TorrentLayout? Layout { get; private set; }

    /// <summary>What it has of it.</summary>
    public TorrentProgress? Progress { get; private set; }

    /// <summary>Whether it's known where it goes, as the user's rules say.</summary>
    public bool Placed { get; private set; }

    /// <summary>MonoTorrent's, while it has the torrent.</summary>
    public TorrentManager? Manager { get; private set; }

    /// <summary>How far it is where its files are written from their start to their end, while it runs.</summary>
    public IInOrderProgress? InOrder { get; set; }

    /// <summary>Whether what it shares can't be read now, as its storage is gone.</summary>
    public bool StorageUnavailable { get; set; }

    /// <summary>What it's doing.</summary>
    public TransferSnapshot Snapshot
    {
        get
        {
            lock (_lock)
            {
                return _snapshot;
            }
        }
    }

    /// <summary>All it uploaded.</summary>
    public long Uploaded
    {
        get
        {
            lock (_lock)
            {
                if (Manager is { } manager)
                {
                    var sent = manager.Monitor.DataBytesSent;
                    // The monitor starts again from 0 when the torrent stops
                    if (sent < _sentSinceStart)
                    {
                        _sentSinceStart = 0;
                    }
                    _uploaded += sent - _sentSinceStart;
                    _sentSinceStart = sent;
                }
                return _uploaded;
            }
        }
    }

    /// <summary>Whether it has uploaded the seed ratio of its size, once all of it is there.</summary>
    public bool SharedEnough => _engine.Options.SeedRatio <= 0 || Layout is { } layout && Uploaded >= _engine.Options.SeedRatio * layout.Total;

    /// <summary>Runs it, unless it does already.</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_runs)
            {
                return;
            }
            _runs = true;
            (_phase, _error) = (TransferStatus.Preparing, null);
        }
        _stopping.Dispose();
        _stopping = new CancellationTokenSource();
        var stopping = _stopping.Token;
        Report();
        _run = Task.Run(() => RunAsync(stopping), CancellationToken.None);
    }

    public async Task PauseAsync(CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        Report();
    }

    public async Task ResumeAsync(CancellationToken cancellationToken)
    {
        await _control.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            bool runs;
            lock (_lock)
            {
                runs = _runs;
            }
            if (!runs)
            {
                await _run.ConfigureAwait(false);
                Start();
            }
        }
        finally
        {
            _control.Release();
        }
    }

    /// <summary>Stops its run, if it has one, once its files are closed.</summary>
    public async Task StopAsync()
    {
        await _control.WaitAsync().ConfigureAwait(false);
        try
        {
            await _stopping.CancelAsync().ConfigureAwait(false);
            await _run.ConfigureAwait(false);
        }
        finally
        {
            _control.Release();
        }
    }

    /// <summary>Forgets the torrent; Naqel deletes its files itself, where it's to.</summary>
    public async Task RemoveAsync(bool deleteData, CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        _engine.Forget(this);
    }

    /// <summary>Its peers, its trackers and the torrent itself, as they are now (<see cref="TorrentView"/>).</summary>
    public async Task<PluginView?> GetViewAsync(CancellationToken cancellationToken)
    {
        var manager = Manager;
        return TorrentView.Of(this, manager, manager == null ? [] : await manager.GetPeersAsync().ConfigureAwait(false));
    }

    /// <summary>
    /// The magnet link of one added with a torrent file. A private torrent has none: its trackers' addresses are the user's own,
    /// and without them it leads nowhere.
    /// </summary>
    public Task<IReadOnlyList<TransferFileLinks>> GetLinksAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<TransferFileLinks>>(Magnet == null && Torrent is { IsPrivate: false, InfoHashes.V1: not null } torrent
            ? [new TransferFileLinks("", "", [new SourceLink(new MagnetLink(torrent.InfoHashes, torrent.Name, [.. torrent.AnnounceUrls.SelectMany(tier => tier)]).ToV1Uri(), IsDirect: false)])]
            : []);

    public Task SetLimitsAsync(TransferLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        Limits = limits;
        return Manager?.UpdateSettingsAsync(BitTorrentEngine.SettingsOf(limits)) ?? Task.CompletedTask;
    }

    /// <summary>It's known what the torrent holds, and what's there of it.</summary>
    public void Learned(Torrent torrent, string? progress)
    {
        Layout = LayoutOf(torrent, fileName: null);
        Progress = TorrentProgress.Deserialize(progress, torrent.PieceCount);
        Torrent = torrent;
    }

    /// <summary>It's known where the transfer goes.</summary>
    public void GoesTo(Uri destination)
    {
        Request = Request with { Destination = destination };
        Placed = true;
    }

    /// <summary>It's known what its files are called.</summary>
    /// <param name="fileName">The name the transfer's destination gives a file, if it does</param>
    public TorrentLayout Named(string? fileName) => Layout = LayoutOf(Torrent!, fileName);

    /// <summary>MonoTorrent has the torrent from now on, or doesn't anymore.</summary>
    public void Use(TorrentManager? manager)
    {
        lock (_lock)
        {
            _ = Uploaded;
            Manager = manager;
            _sentSinceStart = 0;
        }
    }

    /// <summary>What it's doing now, which it reports where that changed.</summary>
    public void Enter(TransferStatus phase)
    {
        lock (_lock)
        {
            if (_phase == phase)
            {
                return;
            }
            _phase = phase;
        }
        Report();
    }

    /// <summary>So many bytes were compared.</summary>
    public void AddChecked(long bytes) => Interlocked.Add(ref _checked, bytes);

    /// <summary>So many bytes needn't be compared (anymore).</summary>
    public void SetChecked(long bytes) => Interlocked.Exchange(ref _checked, bytes);

    /// <summary>These are the files it saved, by their places.</summary>
    public void SetSaved(IEnumerable<(int Place, SavedFile File)> files)
    {
        _saved.Clear();
        foreach (var (place, file) in files)
        {
            _saved[place] = file;
        }
        _wholeFiles = null;
    }

    /// <summary>It saved a file.</summary>
    public void AddSaved(int place, SavedFile file)
    {
        _saved[place] = file;
        _wholeFiles = null;
    }

    /// <summary>Tells the manager what it's doing now.</summary>
    public void Report()
    {
        // One after another, so that the manager's is the latest
        lock (_lock)
        {
            _snapshot = SnapshotOf();
            _engine.Host.Report(Request.TransferId, _snapshot);
        }
    }

    public void Dispose()
    {
        _stopping.Dispose();
        _control.Dispose();
    }

    private TorrentLayout LayoutOf(Torrent torrent, string? fileName) =>
        new(torrent, TorrentFiles.ChosenOrAll(Request.Settings, torrent.Files.Count), fileName);

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        TransferStatus ended;
        TransferError? error = null;
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var reporting = ReportAsync(ending.Token);
        try
        {
            await TorrentRun.RunAsync(_engine, this, cancellationToken).ConfigureAwait(false);
            ended = TransferStatus.Completed;
        }
        catch (Exception ex) when (ex is OperationCanceledException && cancellationToken.IsCancellationRequested || Progress?.Complete == true)
        {
            // What's saved is, whatever ended its sharing
            ended = Progress?.Complete == true ? TransferStatus.Completed : TransferStatus.Paused;
        }
        catch (Exception ex)
        {
            ended = TransferStatus.Failed;
            error = TransferError.From(ex);
            if (error is { IsTransient: true, RetryDelay: null })
            {
                error = error with { RetryDelay = _engine.RunOptions.RetryDelay };
            }
        }
        await ending.CancelAsync().ConfigureAwait(false);
        await reporting.ConfigureAwait(false);
        lock (_lock)
        {
            (_phase, _error, _runs) = (ended, error, false);
        }
        Report();
    }

    // Its rates, peers and progress as they go; what it's doing it reports at once
    private async Task ReportAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(BitTorrentEngine.ReportInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                Report();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private TransferSnapshot SnapshotOf()
    {
        var manager = Manager;
        var complete = Progress?.Complete == true;
        var files = FilesNow();
        var uploaded = Uploaded;
        var size = Layout?.Total;
        // A row shows the first few: the seeds and peers it's connected to, and its ratio once its size is known
        List<Fact> facts =
        [
            Fact.NumberOf("seeds", "Seeds", FactKind.Count, manager?.Peers.Seeds ?? 0),
            Fact.NumberOf("peers", "Peers", FactKind.Count, manager?.Peers.Leechs ?? 0)
        ];
        if (size > 0)
        {
            facts.Add(Fact.NumberOf("ratio", "Ratio", FactKind.Ratio, (double)uploaded / size.Value));
        }
        facts.Add(Fact.NumberOf("uploaded", "Uploaded", FactKind.Bytes, uploaded));
        facts.Add(Fact.NumberOf("uploading", "Uploading", FactKind.Rate, manager?.Monitor.UploadRate ?? 0));
        return new TransferSnapshot
        {
            // A magnet link may say one before a peer has sent the torrent, which knows
            Title = (Torrent?.Name ?? Magnet?.Name) is { Length: > 0 } name ? name : null,
            // Until it has stopped its files are open, which on Windows keeps others from moving or opening them
            State = complete && _runs ? TransferStatus.Seeding : _phase,
            Transferred = files.Sum(file => file.Transferred),
            Total = size,
            Saved = _phase == TransferStatus.Saving && !complete ? Layout!.Wanted.Sum(place => _saved.ContainsKey(place) ? Layout.LengthOf(place) : InOrder?.TransferredOf(place) ?? 0) : null,
            Checked = _phase == TransferStatus.Checking && !complete ? Interlocked.Read(ref _checked) : null,
            Rate = manager == null ? 0 : complete ? manager.Monitor.UploadRate : InOrder?.SendingRate ?? manager.Monitor.DownloadRate,
            ContentComplete = complete,
            Files = files,
            Error = _error,
            Facts = facts
        };
    }

    // The files it downloads, once they're known, with what's there of each
    private IReadOnlyList<TransferFile> FilesNow()
    {
        if (Torrent is not { } torrent || Layout is not { } layout || Progress is not { } progress)
        {
            return [];
        }
        if (progress.Complete)
        {
            return _wholeFiles ??= [.. layout.Wanted.Select(place => FileOf(torrent, place, torrent.Files[place].Length, done: true))];
        }
        if (InOrder is { HasAll: false } inOrder)
        {
            return [.. layout.Wanted.Select(place => _saved.ContainsKey(place) ? FileOf(torrent, place, torrent.Files[place].Length, done: true) : FileOf(torrent, place, inOrder.TransferredOf(place), done: false))];
        }
        // MonoTorrent's once it has the torrent, as it knows first, but for what isn't its to offer
        ReadOnlyBitField pieces = Manager is { HasMetadata: true } manager ? manager.Bitfield : progress.All!;
        Func<int, bool> has = InOrder is { } whole ? whole.Has : piece => pieces[piece];
        return
        [
            .. layout.Wanted.Select(place =>
            {
                var file = torrent.Files[place];
                var done = _saved.ContainsKey(place);
                return FileOf(torrent, place, done ? file.Length : file.Length * layout.PiecesOf(place).Count(has) / Math.Max(file.PieceCount, 1), done);
            })
        ];
    }

    private TransferFile FileOf(Torrent torrent, int place, long transferred, bool done)
    {
        var path = torrent.Files[place].Path.ToString().Replace('\\', '/');
        return new TransferFile(path, path[(path.LastIndexOf('/') + 1)..], torrent.Files[place].Length, transferred, done, _saved.GetValueOrDefault(place)?.Location);
    }
}
