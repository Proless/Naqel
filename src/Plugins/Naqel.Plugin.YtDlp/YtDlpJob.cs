using System.Globalization;
using System.Text.Json;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// One video, or a whole playlist, as a job: gets the programs, finds out the quality, runs yt-dlp in the job's own
/// folder, and puts the files it made where the job goes, a playlist's in a folder of its name. Each run is a task of its
/// own, which pausing stops.
/// </summary>
internal sealed class YtDlpJob : IEngineJob, IDisposable
{
    /// <summary>The engine state's key for the quality the user chose when asked, so a job doesn't ask again.</summary>
    public const string ChosenQualityKey = "quality";

    /// <summary>
    /// The engine state's key for where the files were saved, as a JSON list: each one's path on disk or in its
    /// location's storage.
    /// </summary>
    public const string SavedKey = "saved";

    /// <summary>The key of the question about the quality, in the plugin's catalogs.</summary>
    public const string QuestionKey = "questions.quality";

    /// <summary>The question's button that answers it, downloading the quality chosen.</summary>
    public const string DownloadAnswer = "download";

    /// <summary>The key of the error when the user didn't choose a quality, in the plugin's catalogs.</summary>
    public const string NoQualityKey = "errors.noQuality";

    private readonly YtDlpEngine _engine;
    private readonly JobRequest _request;
    private readonly Lock _lock = new();
    private JobSnapshot _snapshot = JobSnapshot.Empty;
    private JobLimits _limits;
    private CancellationTokenSource? _stopping;
    private Task _running = Task.CompletedTask;
    private IReadOnlyList<string>? _saved;

    public YtDlpJob(YtDlpEngine engine, JobRequest request)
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

    // Whether the job is a link's whole playlist, as its transfer chose, rather than only the video linked
    private bool Playlist => YtDlpEngine.IsWholePlaylist(_request.Settings);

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
            var saved = _saved ?? (await Host.State.GetAsync(Id, SavedKey, cancellationToken).ConfigureAwait(false) is { } json
                ? JsonSerializer.Deserialize<string[]>(json) ?? []
                : []);
            await DeleteSavedAsync(saved, cancellationToken).ConfigureAwait(false);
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
            var files = await DownloadAsync(quality, cancellationToken).ConfigureAwait(false);
            var saved = new List<string>();
            var done = new List<JobFile>();
            try
            {
                foreach (var file in files)
                {
                    var length = new FileInfo(file).Length;
                    var (path, location) = await SaveAsync(file, files.Count == 1, cancellationToken).ConfigureAwait(false);
                    saved.Add(path);
                    var name = Path.GetFileName(location.TrimEnd('/', '\\'));
                    var within = Path.GetRelativePath(Folder, file).Replace('\\', '/');
                    done.Add(new JobFile(within.Contains('/') ? within : "", name, length, length, Done: true, location));
                }
            }
            finally
            {
                // What was saved before a file that couldn't be is the job's, to delete with it
                _saved = saved;
                await Host.State.SetAsync(Id, SavedKey, JsonSerializer.Serialize(saved), CancellationToken.None).ConfigureAwait(false);
            }
            DeleteFolder();
            JobSnapshot snapshot;
            lock (_lock)
            {
                var total = done.Sum(file => file.Length ?? 0);
                snapshot = _snapshot = new JobSnapshot
                {
                    State = JobState.Completed,
                    Transferred = total,
                    Total = total,
                    ContentComplete = true,
                    Files = done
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
        var quality = _request.Settings.GetValueOrDefault(YtDlpEngine.QualitySetting) is { Length: > 0 } own ? own : _engine.Quality;
        if (quality != VideoQuality.Ask)
        {
            return quality;
        }
        if (await Host.State.GetAsync(Id, ChosenQualityKey, cancellationToken).ConfigureAwait(false) is { } chosen)
        {
            return chosen;
        }

        // The video, with its picture, and its qualities, each with how big it is
        var description = await _engine.DescribeAsync(_request.Reference, Playlist, cancellationToken).ConfigureAwait(false);
        var (image, type) = description.Thumbnail is { } thumbnail ? await _engine.ThumbnailAsync(thumbnail, cancellationToken).ConfigureAwait(false) : default;
        var question = new InteractionRequest(QuestionKey, "Choose a quality", new PluginView
        {
            Title = description.Title,
            Image = image,
            ImageType = type,
            Facts = description.Facts,
            Blocks =
            [
                new FieldsBlock([description.QualityToAsk(_engine.JobSettings.Single(setting => setting.Key == YtDlpEngine.QualitySetting))]),
                new ActionsBlock([new ViewAction(DownloadAnswer, "Download") { Kind = ActionKind.Primary }])
            ]
        })
        { JobId = Id };
        var answer = await Host.InteractionFor(Id).AskAsync(question, cancellationToken).ConfigureAwait(false);
        if (answer.Action != DownloadAnswer || answer.Values.GetValueOrDefault(YtDlpEngine.QualitySetting) is not { } value || !description.Qualities.Contains(value))
        {
            throw new ChoiceDeclinedException();
        }
        await Host.State.SetAsync(Id, ChosenQualityKey, value, cancellationToken).ConfigureAwait(false);
        return value;
    }

    // Runs yt-dlp into the job's folder, reporting as it goes, and answers the files it made, a playlist's in a folder of
    // its name (or its id); a video that isn't in one, at the top
    private async Task<IReadOnlyList<string>> DownloadAsync(string quality, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Folder);
        JobLimits limits;
        lock (_lock)
        {
            limits = _limits;
        }
        // With file names every system and storage takes
        List<string> arguments = [.. _engine.CommonArguments(Playlist), "--windows-filenames", .. DownloadChoices.From(quality, _request.Settings).Arguments];
        if (limits.MaxBytesPerSecond > 0)
        {
            arguments.AddRange(["--limit-rate", limits.MaxBytesPerSecond.ToString(CultureInfo.InvariantCulture)]);
        }
        arguments.AddRange(["--continue", "--no-mtime", "-P", Folder, "-o", "%(playlist_title,playlist_id|.)s/%(title).200B [%(id)s].%(ext)s"]);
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
        var files = output.Files.Where(File.Exists).Distinct(StringComparer.Ordinal).ToList();
        return files.Count > 0
            ? files
            : throw new TransferException("yt-dlp said it was done, but didn't say which file it made", TransferErrorKind.Protocol, side: TransferSide.Engine);
    }

    private void ReportProgress(YtDlpOutput output)
    {
        JobSnapshot snapshot;
        lock (_lock)
        {
            // A video by its title; a playlist's each, the ones before the last started done
            var videos = output.Videos;
            IReadOnlyList<JobFile> files = Playlist || output.IsPlaylist
                ? [.. videos.Select((video, i) => new JobFile("", video.Title ?? "", video.Size, video.Transferred, Done: i + 1 < videos.Count))]
                : (output.Title ?? (_snapshot.Files.Count > 0 ? _snapshot.Files[0].Name : null)) is { } name
                    ? [new JobFile("", name, output.Total, output.Transferred, Done: false)]
                    : [];
            snapshot = _snapshot = _snapshot with
            {
                State = JobState.Transferring,
                Transferred = output.Transferred,
                Total = output.Total,
                Rate = output.Rate,
                Files = files
            };
        }
        Host.Report(Id, snapshot);
    }

    // Into a folder on disk, moved; into another location, copied through its storage; within the destination as within
    // the job's folder, or as the destination names it when it's a file's name and the job's only file. Answers where it
    // was saved, to delete it again, and where it is, to show.
    private async Task<(string Saved, string Location)> SaveAsync(string file, bool only, CancellationToken cancellationToken)
    {
        var name = Path.GetRelativePath(Folder, file).Replace('\\', '/');
        var destination = _request.Destination;
        var named = only && !destination.AbsoluteUri.EndsWith('/');
        if (Host.LocalPath(destination) is { } local)
        {
            var target = named ? local : Path.Combine(local, name.Replace('/', Path.DirectorySeparatorChar));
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

    // Each file it saved, and on disk the folders made for them that are empty then, such as a playlist's
    private async Task DeleteSavedAsync(IReadOnlyList<string> saved, CancellationToken cancellationToken)
    {
        if (Host.LocalPath(_request.Destination) is { } local)
        {
            foreach (var path in saved)
            {
                File.Delete(path);
                DeleteEmptyFolders(Path.GetDirectoryName(path), local);
            }
        }
        else if (Host.TryLocate(_request.Destination, out var storage, out _) && storage is IStorageDelete deletes)
        {
            foreach (var path in saved)
            {
                if (await storage.GetAsync(path, cancellationToken).ConfigureAwait(false) is { } item)
                {
                    await deletes.DeleteAsync(item, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    // The folders from a file's up to the destination's, while each is empty, not the destination itself
    private static void DeleteEmptyFolders(string? folder, string destination)
    {
        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        while (folder != null && Path.GetFullPath(folder) is var full && full.Length > top.Length
            && full.StartsWith(top, StringComparison.Ordinal) && Directory.Exists(full) && !Directory.EnumerateFileSystemEntries(full).Any())
        {
            Directory.Delete(full);
            folder = Path.GetDirectoryName(full);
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
