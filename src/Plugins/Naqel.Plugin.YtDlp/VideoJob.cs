using System.Globalization;
using System.Text;
using System.Text.Json;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// One video as a job: gets the programs, finds out the quality, runs yt-dlp in the job's own folder, and puts the file
/// it made where the job goes. Each run is a task of its own, which pausing stops.
/// </summary>
internal sealed class VideoJob : IEngineJob, IDisposable
{
    /// <summary>The engine state's key for the quality the user chose when asked, so a job doesn't ask again.</summary>
    public const string ChosenQualityKey = "quality";

    /// <summary>The engine state's key for where the file was saved: its path on disk or in its location's storage.</summary>
    public const string SavedKey = "saved";

    /// <summary>The key of the question about the quality, in the plugin's catalogs.</summary>
    public const string QuestionKey = "questions.quality";

    /// <summary>The key of the error when the user didn't choose a quality, in the plugin's catalogs.</summary>
    public const string NoQualityKey = "errors.noQuality";

    private readonly VideoEngine _engine;
    private readonly JobRequest _request;
    private readonly Lock _lock = new();
    private JobSnapshot _snapshot = JobSnapshot.Empty;
    private JobLimits _limits;
    private CancellationTokenSource? _stopping;
    private Task _running = Task.CompletedTask;
    private string? _saved;

    public VideoJob(VideoEngine engine, JobRequest request)
    {
        _engine = engine;
        _request = request;
        _limits = request.Limits;
    }

    public string Id => _request.JobId;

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

    private string Folder => Path.Combine(_engine.Directory, Id);

    private IEngineHost Host => _engine.Host;

    public async Task PauseAsync(CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        Report(JobState.Paused);
    }

    public Task ResumeAsync(CancellationToken cancellationToken)
    {
        Start();
        return Task.CompletedTask;
    }

    public async Task RemoveAsync(bool deleteData, CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        _engine.Forget(this);
        Dispose();
        DeleteFolder();
        if (deleteData)
        {
            var saved = _saved ?? await Host.State.GetAsync(Id, SavedKey, cancellationToken).ConfigureAwait(false);
            if (saved != null)
            {
                await DeleteSavedAsync(saved, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task SetLimitsAsync(JobLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        bool running;
        lock (_lock)
        {
            _limits = limits;
            running = _stopping != null;
        }
        // yt-dlp takes its limit when it starts, and continues where it stopped
        if (running)
        {
            await StopAsync().ConfigureAwait(false);
            Start();
        }
    }

    /// <summary>Starts a run, unless one runs.</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_stopping != null)
            {
                return;
            }
            _stopping = new CancellationTokenSource();
            var token = _stopping.Token;
            _running = Task.Run(() => RunAsync(token), CancellationToken.None);
        }
    }

    /// <summary>Stops the run, if one runs, and waits until it has.</summary>
    public async Task StopAsync()
    {
        CancellationTokenSource? stopping;
        Task running;
        lock (_lock)
        {
            (stopping, _stopping) = (_stopping, null);
            running = _running;
        }
        if (stopping == null)
        {
            return;
        }
        await stopping.CancelAsync().ConfigureAwait(false);
        await running.ConfigureAwait(false);
        stopping.Dispose();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _stopping?.Dispose();
            _stopping = null;
        }
    }

    /// <summary>Tells the manager the job's state, with what it knows.</summary>
    public void Report(JobState state, JobError? error = null)
    {
        JobSnapshot snapshot;
        lock (_lock)
        {
            snapshot = _snapshot = _snapshot with { State = state, Rate = state == JobState.Transferring ? _snapshot.Rate : 0, Error = error };
        }
        Host.Report(Id, snapshot);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            Report(JobState.Preparing);
            await _engine.Tools.EnsureAsync(_engine.KeepUpToDate, cancellationToken).ConfigureAwait(false);
            var quality = await QualityAsync(cancellationToken).ConfigureAwait(false);
            Report(JobState.Transferring);
            var file = await DownloadAsync(quality, cancellationToken).ConfigureAwait(false);
            var length = new FileInfo(file).Length;
            var (saved, location) = await SaveAsync(file, cancellationToken).ConfigureAwait(false);
            _saved = saved;
            await Host.State.SetAsync(Id, SavedKey, saved, cancellationToken).ConfigureAwait(false);
            DeleteFolder();
            JobSnapshot snapshot;
            lock (_lock)
            {
                snapshot = _snapshot = new JobSnapshot
                {
                    State = JobState.Completed,
                    Transferred = length,
                    Total = length,
                    ContentComplete = true,
                    Files = [new JobFile("", Path.GetFileName(location.TrimEnd('/', '\\')), length, length, Done: true, location)]
                };
                _stopping?.Dispose();
                _stopping = null;
            }
            Host.Report(Id, snapshot);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Paused, removed, or Naqel stops: what it downloaded stays for the next run
        }
        catch (Exception ex)
        {
            lock (_lock)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    _stopping?.Dispose();
                    _stopping = null;
                }
            }
            Report(JobState.Failed, ex is ChoiceDeclinedException
                ? new JobError(TransferErrorKind.Unknown, ex.Message, IsTransient: false) { Key = NoQualityKey }
                : JobError.From(ex));
        }
    }

    // The job's own quality, or else the plugin's; for asking, the one chosen when the job asked before, or else asks now
    private async Task<string> QualityAsync(CancellationToken cancellationToken)
    {
        var quality = _request.Settings.GetValueOrDefault(VideoEngine.QualitySetting) is { } own && VideoQuality.Choices.Contains(own) ? own : _engine.Quality;
        if (quality != VideoQuality.Ask)
        {
            return quality;
        }
        if (await Host.State.GetAsync(Id, ChosenQualityKey, cancellationToken).ConfigureAwait(false) is { } chosen)
        {
            return chosen;
        }

        var json = new StringBuilder();
        var output = new YtDlpOutput();
        var exit = await _engine.Runner.RunAsync(_engine.Tools.YtDlp, [.. CommonArguments(), "--dump-single-json", "--", _request.Reference.AbsoluteUri],
            line => json.AppendLine(line), output.TakeError, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
        {
            throw output.Failure(exit);
        }
        using var video = JsonDocument.Parse(json.ToString());
        var title = video.RootElement.TryGetProperty("title", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null;
        var choices = VideoQuality.ChoicesFor(video.RootElement);
        var answer = await Host.InteractionFor(Id).AskAsync(new InteractionRequest(InteractionKind.Choice, "Choose a quality")
        {
            Message = title,
            Key = QuestionKey,
            JobId = Id,
            Choices = choices,
            ChoiceTitles = choices.ToDictionary(choice => choice, VideoQuality.TitleOf, StringComparer.Ordinal)
        }, cancellationToken).ConfigureAwait(false);
        if (answer.Value is not { } value || !choices.Contains(value))
        {
            throw new ChoiceDeclinedException();
        }
        await Host.State.SetAsync(Id, ChosenQualityKey, value, cancellationToken).ConfigureAwait(false);
        return value;
    }

    // Runs yt-dlp into the job's folder, reporting as it goes, and answers the file it made
    private async Task<string> DownloadAsync(string quality, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Folder);
        JobLimits limits;
        lock (_lock)
        {
            limits = _limits;
        }
        List<string> arguments = [.. CommonArguments(), "-f", VideoQuality.FormatOf(quality)];
        if (quality == VideoQuality.Audio)
        {
            arguments.Add("--extract-audio");
        }
        if (limits.MaxBytesPerSecond > 0)
        {
            arguments.AddRange(["--limit-rate", limits.MaxBytesPerSecond.ToString(CultureInfo.InvariantCulture)]);
        }
        arguments.AddRange(["--continue", "--no-mtime", "-P", Folder, "-o", "%(title).200B [%(id)s].%(ext)s"]);
        arguments.AddRange(YtDlpOutput.Arguments);
        arguments.AddRange(["--", _request.Reference.AbsoluteUri]);

        var output = new YtDlpOutput();
        var exit = await _engine.Runner.RunAsync(_engine.Tools.YtDlp, arguments, line =>
        {
            if (output.Take(line))
            {
                ReportProgress(output);
            }
        }, output.TakeError, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (exit != 0)
        {
            throw output.Failure(exit);
        }
        ReportProgress(output);
        return output.File is { } file && File.Exists(file)
            ? file
            : throw new TransferException("yt-dlp said it was done, but didn't say which file it made", TransferErrorKind.Protocol, side: TransferSide.Engine);
    }

    private void ReportProgress(YtDlpOutput output)
    {
        JobSnapshot snapshot;
        lock (_lock)
        {
            var name = output.Title ?? (_snapshot.Files.Count > 0 ? _snapshot.Files[0].Name : null);
            snapshot = _snapshot = _snapshot with
            {
                State = JobState.Transferring,
                Transferred = output.Transferred,
                Total = output.Total,
                Rate = output.Rate,
                Files = name == null ? [] : [new JobFile("", name, output.Total, output.Transferred, Done: false)]
            };
        }
        Host.Report(Id, snapshot);
    }

    // The programs, without the user's own yt-dlp configuration, with file names every system and storage takes
    private IEnumerable<string> CommonArguments() =>
    [
        "--ignore-config", "--no-playlist", "--windows-filenames",
        "--js-runtimes", "deno:" + _engine.Tools.Deno,
        "--ffmpeg-location", _engine.Tools.Ffmpeg
    ];

    // Into a folder on disk, moved; into another location, copied through its storage. Answers where it was saved, to
    // delete it again, and where it is, to show.
    private async Task<(string Saved, string Location)> SaveAsync(string file, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(file);
        var destination = _request.Destination;
        var named = !destination.AbsoluteUri.EndsWith('/');
        if (Host.LocalPath(destination) is { } local)
        {
            var target = named ? local : Path.Combine(local, name);
            var path = Move(file, target, _request.WriteMode);
            return (path, path);
        }
        if (Host.TryLocate(destination, out var storage, out var folder))
        {
            var target = named ? folder : RelativePath.Combine(folder, name);
            var result = await Transfer.From(FileSource.At(file)).To(storage.OpenWrite(target, _request.WriteMode, null))
                .RunAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            var path = result.TargetMetadata.GetValueOrDefault(StorageMetadata.Path) ?? target;
            return (path, result.Location ?? path);
        }
        throw new TransferException(_engine.CannotSaveTo(destination) ?? $"Can't save to {destination}", TransferErrorKind.Unsupported, side: TransferSide.Target);
    }

    // Moves the file, doing as the job says with one that's there: replacing it, failing, or taking the next free name
    private static string Move(string file, string target, WriteMode mode)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (mode == WriteMode.Overwrite)
        {
            File.Move(file, target, overwrite: true);
            return target;
        }
        var directory = Path.GetDirectoryName(target)!;
        var stem = Path.GetFileNameWithoutExtension(target);
        var extension = Path.GetExtension(target);
        for (var i = 0; ; i++)
        {
            var candidate = i == 0 ? target : Path.Combine(directory, $"{stem} ({i.ToString(CultureInfo.InvariantCulture)}){extension}");
            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                if (mode == WriteMode.Fail)
                {
                    throw new TransferException($"The file '{target}' already exists", TransferErrorKind.AlreadyExists, side: TransferSide.Target);
                }
                continue;
            }
            try
            {
                File.Move(file, candidate, overwrite: false);
                return candidate;
            }
            catch (IOException) when (mode == WriteMode.KeepBoth && File.Exists(candidate))
            {
                // Made meanwhile: the next name
            }
        }
    }

    private async Task DeleteSavedAsync(string saved, CancellationToken cancellationToken)
    {
        if (Host.LocalPath(_request.Destination) != null)
        {
            File.Delete(saved);
        }
        else if (Host.TryLocate(_request.Destination, out var storage, out _) && storage is IStorageDelete deletes
            && await storage.GetAsync(saved, cancellationToken).ConfigureAwait(false) is { } item)
        {
            await deletes.DeleteAsync(item, cancellationToken).ConfigureAwait(false);
        }
    }

    private void DeleteFolder()
    {
        try
        {
            if (Directory.Exists(Folder))
            {
                Directory.Delete(Folder, recursive: true);
            }
        }
        catch (IOException)
        {
            // A file still open, such as by a program yt-dlp started that hasn't quite exited; it's only room
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    // The user didn't choose a quality when asked
    private sealed class ChoiceDeclinedException() : Exception("No quality was chosen for the video");
}
