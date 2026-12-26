using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Naqel.Files;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// One video, or a whole playlist, as a job: gets the programs, finds out the quality, runs yt-dlp in the job's own
/// folder, and puts each file it made where the job goes as soon as it's whole, a playlist's in a folder of its name. Each
/// run is a task of its own, which pausing stops.
/// </summary>
/// <remarks>
/// What's saved is kept in the engine state, and yt-dlp is told to pass over it, so a playlist goes on with the videos
/// it's missing, after a pause, a restart, or a video that couldn't be had: that one doesn't keep the others from being
/// saved, and the job fails once they are, saying how many are missing.
/// </remarks>
internal sealed class YtDlpJob : IEngineJob, IDisposable
{
    /// <summary>The engine state's key for the quality the user chose when asked, so a job doesn't ask again.</summary>
    public const string ChosenQualityKey = "quality";

    /// <summary>The engine state's key for the files saved so far, as a JSON list (<see cref="SavedFile"/>).</summary>
    public const string SavedKey = "saved";

    /// <summary>
    /// The engine state's key for the preset it started with, as JSON, so it goes on the same way when the user changes or
    /// removes it.
    /// </summary>
    public const string PresetKey = "preset";

    /// <summary>The key of the prompt about the quality, in the plugin's catalogs.</summary>
    public const string PromptKey = "prompts.quality";

    /// <summary>The prompt's button to respond with, downloading the quality chosen.</summary>
    public const string DownloadAction = "download";

    /// <summary>The key of the error when the user didn't choose a quality, in the plugin's catalogs.</summary>
    public const string NoQualityKey = "errors.noQuality";

    /// <summary>The key of the error when some of a playlist's videos couldn't be downloaded, in the plugin's catalogs.</summary>
    public const string MissingKey = "errors.missing";

    // More open connections than this only make sites suspicious
    private const int MostConnections = 16;

    // As Naqel's setting has it, for a job that doesn't say
    private const int DefaultConnections = 4;

    private readonly YtDlpEngine _engine;
    private JobRequest _request;
    // What yt-dlp ends with when an option of the user's says it has enough
    private const int EnoughExitCode = 101;

    // Files that are only there while it downloads, and those it puts into the video's, which stay beside it only if asked
    private static readonly HashSet<string> Unfinished = [".part", ".ytdl", ".temp", ".tmp"];
    private static readonly HashSet<string> SubtitleFiles = [".vtt", ".srt", ".ass", ".ssa", ".lrc", ".ttml", ".sbv", ".srv1", ".srv2", ".srv3", ".json3"];

    private readonly Lock _lock = new();
    private JobSnapshot _snapshot = JobSnapshot.Empty;
    private JobLimits _limits;
    private CancellationTokenSource? _stopping;
    private Task _running = Task.CompletedTask;
    private IReadOnlyList<SavedFile>? _saved;
    // Stops the yt-dlp that runs now, to run it anew with other limits
    private CancellationTokenSource? _download;
    private (long BytesPerSecond, int Connections) _runningLimits;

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
            await DeleteSavedAsync(await SavedAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }
    }

    public Task SetLimitsAsync(JobLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        lock (_lock)
        {
            _limits = limits;
        }
        ApplyLimits();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Has a yt-dlp that runs with other limits than the job has now, its own or its share of the engine's, run anew with
    /// those: yt-dlp takes them only when it starts, and goes on where it stopped.
    /// </summary>
    public void ApplyLimits()
    {
        lock (_lock)
        {
            if (_download != null && LimitsNow() != _runningLimits)
            {
                // Not here, under the lock, which what stops takes too
                _ = _download.CancelAsync();
            }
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
            await _engine.ReadyAsync(cancellationToken).ConfigureAwait(false);
            var preset = await PresetAsync(cancellationToken).ConfigureAwait(false);
            var quality = await QualityAsync(preset, cancellationToken).ConfigureAwait(false);
            Report(JobState.Transferring);
            var done = await DownloadAsync(DownloadChoices.Of(quality, _request.Settings, preset), cancellationToken).ConfigureAwait(false);
            DeleteFolder();
            JobSnapshot snapshot;
            lock (_lock)
            {
                var total = done.Sum(file => file.Length);
                snapshot = _snapshot = new JobSnapshot
                {
                    State = JobState.Completed,
                    Transferred = total,
                    Total = total,
                    ContentComplete = true,
                    Facts = _snapshot.Facts,
                    Files = [.. done.Select(file => file.Shown)]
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
            Report(JobState.Failed, ex switch
            {
                ChoiceDeclinedException => new JobError(TransferErrorKind.Unknown, ex.Message, IsTransient: false) { Key = NoQualityKey },
                SomeMissingException missing => JobError.From(ex) with { Key = MissingKey, Arguments = missing.Arguments },
                TransferException { Kind: TransferErrorKind.Unauthorized } => SignInNeeded(ex),
                RefusedChoiceException refused => JobError.From(ex) with { Key = refused.Key, Arguments = refused.Arguments },
                _ => JobError.From(ex)
            });
        }
    }

    private JobError SignInNeeded(Exception exception)
    {
        var (key, english) = _engine.SignInError(_request.Reference);
        return JobError.From(exception) with
        {
            Message = english.Replace("{reason}", exception.Message, StringComparison.Ordinal),
            Key = "errors." + key,
            Arguments = new Dictionary<string, string> { ["reason"] = exception.Message }
        };
    }

    // The preset it started with, or else the one its settings choose, as it is now
    private async Task<Preset> PresetAsync(CancellationToken cancellationToken)
    {
        if (await Host.State.GetAsync(Id, PresetKey, cancellationToken).ConfigureAwait(false) is { } kept && JsonSerializer.Deserialize<Preset>(kept) is { } started)
        {
            return started;
        }
        var preset = _engine.PresetOf(_request.Reference, _request.Settings);
        await Host.State.SetAsync(Id, PresetKey, JsonSerializer.Serialize(preset), cancellationToken).ConfigureAwait(false);
        return preset;
    }

    // The job's own quality, or else its preset's, or the plugin's; for asking, the one chosen when the job asked before,
    // or else asks now
    private async Task<string> QualityAsync(Preset preset, CancellationToken cancellationToken)
    {
        var quality = _request.Settings.GetValueOrDefault(YtDlpEngine.QualitySetting) is { Length: > 0 } own ? own
            : preset.Quality != Preset.AsSetting ? preset.Quality : _engine.Quality;
        if (quality != VideoQuality.Ask)
        {
            return quality;
        }
        if (await Host.State.GetAsync(Id, ChosenQualityKey, cancellationToken).ConfigureAwait(false) is { } chosen)
        {
            return chosen;
        }

        // The video, with its picture, and its qualities, each with how big it is
        var connection = ExtraOptions.Parse(preset.With(_request.Settings).Options).Connection;
        var description = await _engine.DescribeAsync(_request.Reference, Playlist, connection, cancellationToken).ConfigureAwait(false);
        var (image, type) = description.Thumbnail is { } thumbnail ? await _engine.ThumbnailAsync(thumbnail, cancellationToken).ConfigureAwait(false) : default;
        var prompt = new PromptRequest(PromptKey, "Choose a quality", new PluginView
        {
            Title = description.Title,
            Image = image,
            ImageType = type,
            Facts = description.Facts,
            Blocks =
            [
                new FieldsBlock([description.QualityToAsk(_engine.JobSettings.Single(setting => setting.Key == YtDlpEngine.QualitySetting))]),
                new ActionsBlock([new ViewAction(DownloadAction, "Download") { Kind = ActionKind.Primary }])
            ]
        })
        { JobId = Id };
        var response = await Host.PromptFor(Id).PromptAsync(prompt, cancellationToken).ConfigureAwait(false);
        if (response.Action != DownloadAction || response.Values.GetValueOrDefault(YtDlpEngine.QualitySetting) is not { } value || !description.Qualities.Contains(value))
        {
            throw new ChoiceDeclinedException();
        }
        await Host.State.SetAsync(Id, ChosenQualityKey, value, cancellationToken).ConfigureAwait(false);
        return value;
    }

    // Runs yt-dlp into the job's folder, reporting as it goes and saving each file as it's whole, and answers all that's
    // saved, a playlist's in a folder of its name (or its id); a video that isn't in one, at the top
    private async Task<IReadOnlyList<SavedFile>> DownloadAsync(DownloadChoices choices, CancellationToken cancellationToken)
    {
        var many = YouTube.Is(_request.Reference) && _engine.IsOneOfMany();
        var playlist = PlaylistChoices.Of(_request.Reference, _request.Settings, Playlist, _engine.IsEasy, many);
        // The user's own options last, so they win
        IReadOnlyList<string> arguments = [.. playlist.Arguments, .. choices.Arguments];
        if (choices.Extra.LeftOut.Count > 0)
        {
            lock (_lock)
            {
                _snapshot = _snapshot with { Facts = [EngineFact.TextOf("leftOut", "Ignored options", string.Join(", ", choices.Extra.LeftOut.Select(option => option.Option)))] };
            }
        }
        Directory.CreateDirectory(Folder);
        using var _ = _engine.Downloading(this);
        while (true)
        {
            var before = await SavedAsync(cancellationToken).ConfigureAwait(false);
            var output = new YtDlpOutput(before.Count(file => file.Last), choices.IsPart);
            using var run = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            (long BytesPerSecond, int Connections) limits;
            lock (_lock)
            {
                _download = run;
                limits = _runningLimits = LimitsNow();
            }
            // Saving goes on beside yt-dlp, which is at the next video meanwhile
            var files = Channel.CreateUnbounded<YtDlpFile>();
            var saving = SaveEachAsync(files.Reader, choices, output, before, run, cancellationToken);
            var taken = 0;
            try
            {
                var exit = await _engine.RunAsync(await ArgumentsAsync(arguments, playlist.Links, before, limits, cancellationToken).ConfigureAwait(false), line =>
                {
                    if (!output.Take(line))
                    {
                        return;
                    }
                    ReportProgress(output, before);
                    foreach (var file in output.Files.Skip(taken))
                    {
                        taken++;
                        files.Writer.TryWrite(file);
                    }
                }, output.TakeError, run.Token).ConfigureAwait(false);
                files.Writer.Complete();
                await saving.ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                var saved = await SavedAsync(cancellationToken).ConfigureAwait(false);
                if (saved.Count == 0 && playlist.IsFiltered && (exit == EnoughExitCode || exit == 0 && output.Errors.Count == 0))
                {
                    throw new RefusedChoiceException("noneLeft", "No videos match the selection");
                }
                // It ends that way too once an option of the user's says it has enough, such as --max-downloads
                if (exit != 0 && !(exit == EnoughExitCode && saved.Count > 0))
                {
                    throw Failure(output, exit, saved.Count(file => file.Last));
                }
                return saved.Count > 0
                    ? saved
                    : throw new TransferException("yt-dlp said it was done, but didn't say which file it made", TransferErrorKind.Protocol, side: TransferSide.Engine);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // A file that couldn't be saved stopped yt-dlp, which this throws; or its limits changed, so it goes on with those
                files.Writer.TryComplete();
                await saving.ConfigureAwait(false);
            }
            finally
            {
                files.Writer.TryComplete();
                lock (_lock)
                {
                    _download = null;
                }
                await saving.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).ConfigureAwait(false);
            }
        }
    }

    // How fast it may download now, its own limit or its share of the engine's, whichever is lower, and over how many
    // connections; read under the lock
    private (long BytesPerSecond, int Connections) LimitsNow()
    {
        var share = _engine.Share;
        var rate = _limits.MaxBytesPerSecond;
        return (rate > 0 && share > 0 ? Math.Min(rate, share) : Math.Max(rate, share), Math.Clamp(_limits.MaxConnections ?? DefaultConnections, 1, MostConnections));
    }

    private async Task<IReadOnlyList<string>> ArgumentsAsync(IReadOnlyList<string> choices, IReadOnlyList<Uri> links, IReadOnlyList<SavedFile> before, (long BytesPerSecond, int Connections) limits, CancellationToken cancellationToken)
    {
        // What's saved is passed over, by yt-dlp's own archive of what it downloaded, made anew from what really was
        var archive = Path.Combine(Folder, ".saved");
        await File.WriteAllLinesAsync(archive, before.Where(file => file.Last).Select(file => file.Id).OfType<string>().Distinct(StringComparer.Ordinal), cancellationToken).ConfigureAwait(false);
        // With file names every system and storage takes
        List<string> arguments = [.. _engine.CommonArguments(Playlist), "--windows-filenames", .. choices, "--download-archive", archive];
        // A stream's pieces, several at once; a file in one piece is read over one connection whatever this says
        arguments.AddRange(["--concurrent-fragments", limits.Connections.ToString(CultureInfo.InvariantCulture)]);
        if (limits.BytesPerSecond > 0)
        {
            // yt-dlp limits each connection
            arguments.AddRange(["--limit-rate", Math.Max(1, limits.BytesPerSecond / limits.Connections).ToString(CultureInfo.InvariantCulture)]);
        }
        arguments.AddRange(["--continue", "--no-mtime", "-P", Folder, "-o", "%(playlist_title,playlist_id|.)s/%(title).200B [%(id)s].%(ext)s",
            // In a folder of the video's file name, where SaveEachAsync finds them
            "-o", "chapter:%(playlist_title,playlist_id|.)s/%(title).200B [%(id)s]/%(section_number)03d %(section_title,section_number)s.%(ext)s"]);
        arguments.AddRange(YtDlpOutput.Arguments);
        arguments.AddRange(["--", .. links.Select(link => link.AbsoluteUri)]);
        return arguments;
    }

    // Saves each file yt-dlp ends with, one after another, keeping each once it's there; one that can't be saved stops yt-dlp
    private async Task SaveEachAsync(ChannelReader<YtDlpFile> files, DownloadChoices choices, YtDlpOutput output, IReadOnlyList<SavedFile> before, CancellationTokenSource run, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var file in files.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                // Only what's in the job's folder, whatever an option of the user's has yt-dlp say
                if (!File.Exists(file.Path) || !Path.GetFullPath(file.Path).StartsWith(Path.GetFullPath(Folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    continue;
                }
                await PlaceAsync(file, cancellationToken).ConfigureAwait(false);
                var folder = Path.GetRelativePath(Folder, Path.GetDirectoryName(file.Path)!).Replace('\\', '/');
                var name = VideoName.PathOf(choices.Preset.Name, file.Video.GetValueOrDefault, "") ?? Path.GetFileNameWithoutExtension(file.Path);
                // In its playlist's folder all the same; the job's only video as the destination names it, where it does
                var parts = PartsOf(file.Path, choices.KeepsSubtitles);
                for (var i = 0; i < parts.Count; i++)
                {
                    var (path, ending) = parts[i];
                    var within = (folder == "." ? "" : folder + "/") + name + ending;
                    if ((await SavedAsync(CancellationToken.None).ConfigureAwait(false)).Any(known => known.Id == file.Id && known.Within == within && !known.Last))
                    {
                        // Before it was paused in the middle of a video's files
                        continue;
                    }
                    var length = new FileInfo(path).Length;
                    var (saved, location) = await SaveAsync(path, within, ending, only: !Playlist && !output.IsPlaylist, cancellationToken).ConfigureAwait(false);
                    IReadOnlyList<SavedFile> all = [.. await SavedAsync(CancellationToken.None).ConfigureAwait(false), new SavedFile(file.Id, saved, location, within, length, i == parts.Count - 1)];
                    lock (_lock)
                    {
                        _saved = all;
                    }
                    await Host.State.SetAsync(Id, SavedKey, JsonSerializer.Serialize(all), CancellationToken.None).ConfigureAwait(false);
                    ReportProgress(output, before);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await run.CancelAsync().ConfigureAwait(false);
            throw;
        }
        catch (OperationCanceledException)
        {
            // Paused: what isn't saved yet is still in the job's folder, where yt-dlp finds it again
        }
    }

    // Where the user's rules say the video goes, if they say: what the first of a playlist's is says for all of them
    private async Task PlaceAsync(YtDlpFile file, CancellationToken cancellationToken)
    {
        var content = new JobContent { Files = [new ContentFile(Path.GetFileName(file.Path), new FileInfo(file.Path).Length)], Values = file.Video };
        var destination = await Host.PlaceAsync(_request, content, cancellationToken).ConfigureAwait(false);
        _request = _request with { Destination = destination };
    }

    // The files yt-dlp ended a video with, each with what its name has after the video's: what's kept beside it, such as
    // ".info.json", then the video's own, or instead one for each of its chapters, in a folder of its name
    private static List<(string Path, string Ending)> PartsOf(string file, bool withSubtitles)
    {
        var folder = Path.GetDirectoryName(file)!;
        var name = Path.GetFileNameWithoutExtension(file);
        List<(string, string)> parts =
        [
            .. Directory.EnumerateFiles(folder).Where(other => other != file && Path.GetFileName(other).StartsWith(name + ".", StringComparison.Ordinal)
                    && !Unfinished.Contains(Path.GetExtension(other)) && (withSubtitles || !SubtitleFiles.Contains(Path.GetExtension(other))))
                .Order(StringComparer.Ordinal).Select(other => (other, Path.GetFileName(other)[name.Length..]))
        ];
        var chapters = Path.Combine(folder, name);
        if (Directory.Exists(chapters) && Directory.GetFiles(chapters).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } each)
        {
            parts.AddRange(each.Select(chapter => (chapter, "/" + Path.GetFileName(chapter))));
        }
        else
        {
            parts.Add((file, Path.GetExtension(file)));
        }
        return parts;
    }

    // What's saved so far, by this run and those before, also before a restart
    private async Task<IReadOnlyList<SavedFile>> SavedAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_saved is { } known)
            {
                return known;
            }
        }
        var saved = await Host.State.GetAsync(Id, SavedKey, cancellationToken).ConfigureAwait(false) is { } json ? JsonSerializer.Deserialize<List<SavedFile>>(json) ?? [] : [];
        lock (_lock)
        {
            return _saved ??= saved;
        }
    }

    /// <summary>Where the files it saved are in the location it saves to; it keeps those not saved yet in a folder of its own.</summary>
    public async Task<IReadOnlyList<string>> FilesAsync(CancellationToken cancellationToken)
    {
        var root = LocationFolder;
        return [.. (await SavedAsync(cancellationToken).ConfigureAwait(false)).Select(file => PathIn(root, file))];
    }

    /// <summary>Finds its files where the user moved them, from now on.</summary>
    public async Task MovedAsync(ItemMove move, CancellationToken cancellationToken)
    {
        var root = LocationFolder;
        IReadOnlyList<SavedFile> saved = [.. (await SavedAsync(cancellationToken).ConfigureAwait(false)).Select(file =>
        {
            var before = PathIn(root, file);
            var now = move.Of(before);
            return now == before ? file : file with { Path = root == null ? now : Path.Combine(root, now.Replace('/', Path.DirectorySeparatorChar)), Location = move.Shown(file.Location, before)! };
        })];
        lock (_lock)
        {
            _saved = saved;
        }
        _request = _request with { Destination = move.Of(_request.Destination) };
        await Host.State.SetAsync(Id, SavedKey, JsonSerializer.Serialize(saved), cancellationToken).ConfigureAwait(false);
    }

    // The folder on disk the location it saves to is, or null for one that isn't, whose storage's paths it keeps
    private string? LocationFolder => LocalPathOf(new Uri(_request.Destination, "/"));

    private string? LocalPathOf(Uri reference) => Host.TryLocate(reference, out var storage, out var path) && storage is ILocalStorage folder ? folder.LocalPathOf(path) : null;

    private static string PathIn(string? root, SavedFile file) => root == null ? file.Path : Path.GetRelativePath(root, file.Path).Replace('\\', '/');

    // What went wrong: with a video what yt-dlp says, with a playlist how many of its videos are missing, and why
    private static TransferException Failure(YtDlpOutput output, int exit, int saved)
    {
        var failure = output.Failure(exit);
        // It says how many there are only with one it could look at, and passes over what's left out without a word
        var total = Math.Max(output.Count, saved + output.Errors.Count);
        return total > 1 && total > saved ? new SomeMissingException(Math.Clamp(output.Errors.Count, 1, total - saved), total, failure) : failure;
    }

    private void ReportProgress(YtDlpOutput output, IReadOnlyList<SavedFile> before)
    {
        JobSnapshot snapshot;
        lock (_lock)
        {
            // What's saved, then what this run is at: a video by its title; of a playlist's each, the ones before the last
            // started downloaded, if not yet saved
            var saved = _saved ?? [];
            var ids = saved.Where(file => file.Last).Select(file => file.Id).ToHashSet(StringComparer.Ordinal);
            var videos = output.Videos;
            List<JobFile> files = [.. saved.Select(file => file.Shown)];
            files.AddRange(videos.Select((video, i) => (video, i)).Where(entry => entry.video.Id == null || !ids.Contains(entry.video.Id))
                .Select(entry => new JobFile("", entry.video.Title ?? "", entry.video.Size, entry.video.Transferred, Done: false)));
            var earlier = before.Sum(file => file.Length);
            snapshot = _snapshot = _snapshot with
            {
                State = JobState.Transferring,
                Transferred = earlier + output.Transferred,
                Total = output.Total + earlier,
                Rate = output.Rate,
                // Until yt-dlp says what it's at again, what it was at before
                Files = videos.Count > 0 || saved.Count > 0 ? files : _snapshot.Files
            };
        }
        Host.Report(Id, snapshot);
    }

    // Into a folder on disk, moved; into another location, copied through its storage; within the destination by its name,
    // or as the destination names it when it's a file's name and the job's only video, another of its files with that name
    // and the ending of its own. Answers where it was saved, to delete it again, and where it is, to show.
    private async Task<(string Saved, string Location)> SaveAsync(string file, string name, string ending, bool only, CancellationToken cancellationToken)
    {
        var destination = _request.Destination;
        await Host.CheckStorageAsync(destination, cancellationToken).ConfigureAwait(false);
        var named = only && !destination.AbsoluteUri.EndsWith('/');
        if (LocalPathOf(destination) is { } local)
        {
            var target = named ? Renamed(local) : Path.Combine(local, name.Replace('/', Path.DirectorySeparatorChar));
            var path = Move(file, target, _request.WriteMode);
            return (path, path);
        }
        if (Host.TryLocate(destination, out var storage, out var folder))
        {
            var target = named ? Renamed(folder) : RelativePath.Combine(folder, name);
            var result = await Transfer.From(FileSource.At(file)).To(storage.OpenWrite(target, _request.WriteMode, null))
                .RunAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            var path = result.TargetMetadata.GetValueOrDefault(StorageMetadata.Path) ?? target;
            return (path, result.Location ?? path);
        }
        throw new TransferException($"Can't save to {destination}", TransferErrorKind.Unsupported, side: TransferSide.Target);

        // The video itself exactly as it's named, whatever it is
        string Renamed(string whole) => ending == Path.GetExtension(file) ? whole : whole[..^Path.GetExtension(whole).Length] + ending;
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

    // Each file it saved, and the folders made for them that are empty then, such as a playlist's
    private async Task DeleteSavedAsync(IReadOnlyList<SavedFile> saved, CancellationToken cancellationToken)
    {
        if (LocalPathOf(_request.Destination) is { } local)
        {
            // One the user moved to the trash and deleted there is gone with its folder
            foreach (var path in saved.Select(file => file.Path).Where(File.Exists))
            {
                File.Delete(path);
                DeleteEmptyFolders(Path.GetDirectoryName(path), local);
            }
        }
        else if (Host.TryLocate(_request.Destination, out var storage, out var within) && storage is IStorageDelete deletes)
        {
            foreach (var path in saved.Select(file => file.Path))
            {
                if (await storage.GetAsync(path, cancellationToken).ConfigureAwait(false) is { } item)
                {
                    await deletes.DeleteAsync(item, cancellationToken).ConfigureAwait(false);
                    try
                    {
                        if (storage is IStorageFolders folders && path.LastIndexOf('/') is > 0 and var slash)
                        {
                            await folders.DeleteEmptyFoldersAsync(path[..slash], within, cancellationToken).ConfigureAwait(false);
                        }
                    }
                    catch (TransferException)
                    {
                        // The file is gone, which is what was asked for; it's only a folder
                    }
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

    /// <summary>
    /// A file that's saved: the video it's of (<see cref="YtDlpFile.Id"/>), its path on disk or in its location's storage,
    /// where that is, to show, its path within the job, its length, and whether it's the last of its video's files, so the
    /// video is done.
    /// </summary>
    private sealed record SavedFile(string? Id, string Path, string Location, string Within, long Length, bool Last = true)
    {
        [JsonIgnore]
        public JobFile Shown => new(Within.Contains('/') ? Within : "", System.IO.Path.GetFileName(Location.TrimEnd('/', '\\')), Length, Length, Done: true, Location);
    }

    // Some of a playlist's videos couldn't be had; the others are saved
    private sealed class SomeMissingException(int count, int total, TransferException why)
        : TransferException($"{count} of {total} videos couldn't be downloaded: {why.Message}", why.Kind, why.IsTransient, why.Side, why.RetryDelay, why)
    {
        public IReadOnlyDictionary<string, string> Arguments { get; } = new Dictionary<string, string>
        {
            ["count"] = count.ToString(CultureInfo.InvariantCulture),
            ["total"] = total.ToString(CultureInfo.InvariantCulture),
            ["reason"] = why.Message
        };
    }

    // The user didn't choose a quality when asked
    private sealed class ChoiceDeclinedException() : Exception("No video quality selected");
}
