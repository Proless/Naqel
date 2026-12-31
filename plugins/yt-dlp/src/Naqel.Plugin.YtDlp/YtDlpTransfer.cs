using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Naqel.Plugins;

namespace Naqel.Plugin.YtDlp;

/// <summary>
/// One video, or a whole playlist, as a transfer: gets the programs, finds out the quality, runs yt-dlp in the transfer's own
/// folder, and puts each file it made where the transfer goes as soon as it's whole, a playlist's in a folder of its name. Each
/// run is a task of its own, which pausing stops.
/// </summary>
/// <remarks>
/// Naqel keeps what's saved (<see cref="ITransferFiles"/>), and the transfer what yt-dlp made that isn't yet (<see cref="MadeFiles"/>).
/// yt-dlp is told to pass over both, so a playlist goes on with the videos it's missing, after a pause, a restart, or a video
/// that couldn't be had: that one doesn't keep the others from being saved, and the transfer fails once they are, saying how many
/// are missing. One that only failed to save what it has downloads nothing again.
/// </remarks>
internal sealed class YtDlpTransfer : IEngineTransfer, IDisposable
{
    /// <summary>The engine state's key for the quality the user chose when asked, so a transfer doesn't ask again.</summary>
    public const string ChosenQualityKey = "quality";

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

    /// <summary>The key of the error when some of a playlist's videos couldn't be transferred, in the plugin's catalogs.</summary>
    public const string MissingKey = "errors.missing";

    // More open connections than this only make sites suspicious
    private const int MostConnections = 16;

    // As Naqel's setting has it, for a transfer that doesn't say
    private const int DefaultConnections = 4;

    private readonly YtDlpEngine _engine;
    private TransferRequest _request;
    // What yt-dlp ends with when an option of the user's says it has enough
    private const int EnoughExitCode = 101;

    // Files that are only there while it downloads, and those it puts into the video's, which stay beside it only if asked
    private static readonly HashSet<string> Unfinished = [".part", ".ytdl", ".temp", ".tmp"];
    private static readonly HashSet<string> SubtitleFiles = [".vtt", ".srt", ".ass", ".ssa", ".lrc", ".ttml", ".sbv", ".srv1", ".srv2", ".srv3", ".json3"];

    private readonly Lock _lock = new();
    private TransferSnapshot _snapshot = TransferSnapshot.Empty;
    private TransferLimits _limits;
    private CancellationTokenSource? _stopping;
    private Task _running = Task.CompletedTask;
    // What's saved, by this run and those before, and what's made and isn't yet
    private IReadOnlyList<VideoFile> _saved = [];
    private MadeFiles? _made;
    // What the yt-dlp that runs now says, and how much there was when it began
    private YtDlpOutput? _output;
    private long _earlier;
    // Whether yt-dlp waits for others of the transfer's videos to be saved first, as there's no room for the next
    private bool _waitsForRoom;
    // Why the last video that's too large for the work folder was passed over
    private TransferException? _tooLarge;
    // How far the file is that's being saved
    private Delivery _delivery;
    // Stops the yt-dlp that runs now, to run it anew with other limits
    private CancellationTokenSource? _download;
    private (long BytesPerSecond, int Connections) _runningLimits;

    public YtDlpTransfer(YtDlpEngine engine, TransferRequest request)
    {
        _engine = engine;
        _request = request;
        _limits = request.Limits;
    }

    public string Id => _request.TransferId;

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

    private IEngineHost Host => _engine.Host;

    // Whether the transfer is a link's whole playlist, as it was chosen, rather than only the video linked
    private bool Playlist => YtDlpEngine.IsWholePlaylist(_request.Settings);

    public async Task PauseAsync(CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        Report(TransferStatus.Paused);
    }

    public Task ResumeAsync(CancellationToken cancellationToken)
    {
        Start();
        return Task.CompletedTask;
    }

    public async Task RemoveAsync(bool deleteData, CancellationToken cancellationToken)
    {
        // Naqel deletes its folder, and what it saved where that's wanted
        await StopAsync().ConfigureAwait(false);
        _engine.Forget(this);
        Dispose();
    }

    public Task SetLimitsAsync(TransferLimits limits, CancellationToken cancellationToken)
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
    /// Has a yt-dlp that runs with other limits than the transfer has now, its own or its share of the engine's, run anew with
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

    /// <summary>Tells the manager the transfer's state, with what it knows.</summary>
    public void Report(TransferStatus state, TransferError? error = null)
    {
        TransferSnapshot snapshot;
        lock (_lock)
        {
            snapshot = _snapshot = _snapshot with { State = state, Rate = state == TransferStatus.Transferring ? _snapshot.Rate : 0, Saved = null, Checked = null, Error = error };
        }
        Host.Report(Id, snapshot);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            Report(TransferStatus.Preparing);
            var files = await Host.OpenFilesAsync(_request, cancellationToken).ConfigureAwait(false);
            await LoadSavedAsync(files, cancellationToken).ConfigureAwait(false);
            using var made = await MadeFiles.LoadAsync(Host.State, Id, files.WorkFolder, IsSaved, cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                _made = made;
            }
            if (!made.IsAll)
            {
                await _engine.ReadyAsync(cancellationToken).ConfigureAwait(false);
            }
            var preset = await PresetAsync(cancellationToken).ConfigureAwait(false);
            var quality = await QualityAsync(preset, cancellationToken).ConfigureAwait(false);
            var done = await DownloadAsync(DownloadChoices.Of(quality, _request.Settings, preset), files, made, cancellationToken).ConfigureAwait(false);
            TransferSnapshot snapshot;
            lock (_lock)
            {
                var total = done.Sum(file => file.Saved.Length ?? 0);
                snapshot = _snapshot = new TransferSnapshot
                {
                    State = TransferStatus.Completed,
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
            Report(TransferStatus.Failed, ex switch
            {
                ChoiceDeclinedException => new TransferError(TransferErrorKind.Unknown, ex.Message, IsTransient: false) { Key = NoQualityKey },
                SomeMissingException missing => TransferError.From(ex) with { Key = MissingKey, Arguments = missing.Arguments },
                // To the site, not where the video goes
                TransferException { Kind: TransferErrorKind.Unauthorized, Side: TransferSide.Source } => await SignInNeededAsync(ex).ConfigureAwait(false),
                RefusedChoiceException refused => TransferError.From(ex) with { Key = refused.Key, Arguments = refused.Arguments },
                _ => TransferError.From(ex)
            });
        }
    }

    private async Task<TransferError> SignInNeededAsync(Exception exception)
    {
        var (key, english) = await _engine.SignInErrorAsync(_request.Reference, CancellationToken.None).ConfigureAwait(false);
        return TransferError.From(exception) with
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

    // The transfer's own quality, or else its preset's, or the plugin's; for asking, the one chosen when the transfer asked before,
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
                new FieldsBlock([description.QualityToAsk(_engine.TransferSettings.Single(setting => setting.Key == YtDlpEngine.QualitySetting))]),
                new ActionsBlock([new ViewAction(DownloadAction, "Continue") { Kind = ActionKind.Primary }])
            ]
        })
        { TransferId = Id };
        var response = await Host.PromptFor(Id).PromptAsync(prompt, cancellationToken).ConfigureAwait(false);
        if (response.Action != DownloadAction || response.Values.GetValueOrDefault(YtDlpEngine.QualitySetting) is not { } value || !description.Qualities.Contains(value))
        {
            throw new ChoiceDeclinedException();
        }
        await Host.State.SetAsync(Id, ChosenQualityKey, value, cancellationToken).ConfigureAwait(false);
        return value;
    }

    // Has yt-dlp download into the transfer's folder, saving each file as it's whole, and answers all that's saved, a playlist's
    // in a folder of its name (or its id); a video that isn't in one, at the top
    private async Task<IReadOnlyList<VideoFile>> DownloadAsync(DownloadChoices choices, ITransferFiles files, MadeFiles made, CancellationToken cancellationToken)
    {
        if (choices.Extra.LeftOut.Count > 0)
        {
            lock (_lock)
            {
                _snapshot = _snapshot with { Facts = [Fact.TextOf("leftOut", "Ignored options", string.Join(", ", choices.Extra.LeftOut.Select(option => option.Option)))] };
            }
        }
        // Makes the transfer's folder; how much each video needs, yt-dlp says before it downloads it
        using var folder = await files.ReserveAsync(0, cancellationToken).ConfigureAwait(false);
        using var room = new VideoRoom(files);
        // What earlier runs made goes first, so no site is asked for more while that still can't be saved
        foreach (var file in made.Files)
        {
            files = await SaveAsync(file, made, files, room, choices, cancellationToken).ConfigureAwait(false);
        }
        if (made.IsAll)
        {
            return Saved;
        }

        var many = YouTube.Is(_request.Reference) && _engine.IsOneOfMany();
        var playlist = PlaylistChoices.Of(_request.Reference, _request.Settings, Playlist, _engine.IsEasy, many);
        Report(TransferStatus.Transferring);
        // Saving goes on beside yt-dlp, which is at the next video meanwhile
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var whole = Channel.CreateUnbounded<MadeFile>();
        var saving = SaveEachAsync(whole.Reader, made, files, room, choices, stopping, cancellationToken);
        try
        {
            var (output, exit) = await RunYtDlpAsync(choices, playlist, files.WorkFolder, made, room, whole.Writer, stopping.Token).ConfigureAwait(false);
            whole.Writer.Complete();
            await saving.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var saved = Saved;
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
            // A file that couldn't be saved stopped yt-dlp, which this throws
            whole.Writer.TryComplete();
            await saving.ConfigureAwait(false);
            throw;
        }
        finally
        {
            whole.Writer.TryComplete();
            await saving.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).ConfigureAwait(false);
        }
    }

    // Runs yt-dlp until it ends, anew where its limits change meanwhile, and hands on each file it ends with
    private async Task<(YtDlpOutput Output, int Exit)> RunYtDlpAsync(DownloadChoices choices, PlaylistChoices playlist, string folder, MadeFiles made, VideoRoom room, ChannelWriter<MadeFile> whole, CancellationToken cancellationToken)
    {
        // The user's own options last, so they win
        IReadOnlyList<string> arguments = [.. playlist.Arguments, .. choices.Arguments];
        using var _ = _engine.Downloading(this);
        while (true)
        {
            using var run = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            (long BytesPerSecond, int Connections) limits;
            YtDlpOutput output;
            IReadOnlyList<string> before;
            lock (_lock)
            {
                before = [.. _saved.Where(file => file.Last).Select(file => file.Id).Concat(made.Files.Select(file => file.Id)).OfType<string>().Distinct(StringComparer.Ordinal)];
                _earlier = _saved.Sum(file => file.Saved.Length ?? 0) + LeftOf(made).Sum(part => part.Length);
                _output = output = new YtDlpOutput(before.Count, choices.IsPart);
                _tooLarge = null;
                _download = run;
                limits = _runningLimits = LimitsNow();
            }
            // Both in the order it says them, so what a video needed is given back before there's a question for the next
            var said = Channel.CreateUnbounded<(YtDlpFile? File, YtDlpQuestion? Question)>();
            var answers = NewAnswers(folder);
            var hearing = HearAsync(said.Reader, folder, answers, choices, output, made, room, whole, run, cancellationToken);
            try
            {
                var taken = 0;
                YtDlpQuestion? asked = null;
                int exit;
                try
                {
                    exit = await _engine.RunAsync(await ArgumentsAsync(folder, arguments, playlist.Links, before, answers, limits, cancellationToken).ConfigureAwait(false), line =>
                    {
                        if (!output.Take(line))
                        {
                            return;
                        }
                        ReportProgress();
                        foreach (var file in output.Files.Skip(taken))
                        {
                            taken++;
                            said.Writer.TryWrite((file, null));
                        }
                        if (output.Question is { } question && question != asked)
                        {
                            asked = question;
                            said.Writer.TryWrite((null, question));
                        }
                    }, output.TakeError, run.Token).ConfigureAwait(false);
                }
                finally
                {
                    // Before another run, which is told to pass over what this one made
                    said.Writer.Complete();
                    try
                    {
                        await hearing.ConfigureAwait(false);
                    }
                    finally
                    {
                        room.GiveBack();
                        lock (_lock)
                        {
                            _download = null;
                            _output = null;
                            _waitsForRoom = false;
                        }
                        // One that still waits for an answer ends without it
                        DeleteAnswers(answers);
                    }
                }
                if (exit is 0 or EnoughExitCode && (made.Files.Count > 0 || Saved.Count > 0))
                {
                    await made.HasAllAsync(CancellationToken.None).ConfigureAwait(false);
                }
                return (output, exit);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Its limits changed, so it goes on with those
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

    private async Task<IReadOnlyList<string>> ArgumentsAsync(string folder, IReadOnlyList<string> choices, IReadOnlyList<Uri> links, IReadOnlyList<string> before, string answers, (long BytesPerSecond, int Connections) limits, CancellationToken cancellationToken)
    {
        // What's there is passed over, by yt-dlp's own archive of what it downloaded, made anew from what really was
        var archive = Path.Combine(folder, ".saved");
        await File.WriteAllLinesAsync(archive, before, cancellationToken).ConfigureAwait(false);
        // With file names every system and storage takes
        List<string> arguments = [.. _engine.CommonArguments(Playlist), "--windows-filenames", .. choices, "--download-archive", archive,
            // Asks for a video's room before it downloads it, by a plugin of yt-dlp's own
            "--plugin-dirs", await _engine.Sites.PluginsAsync(cancellationToken).ConfigureAwait(false), "--use-postprocessor", $"NaqelRoom:when=before_dl;answers={Path.GetFileName(answers)}"];
        // A stream's pieces, several at once; a file in one piece is read over one connection whatever this says
        arguments.AddRange(["--concurrent-fragments", limits.Connections.ToString(CultureInfo.InvariantCulture)]);
        if (limits.BytesPerSecond > 0)
        {
            // yt-dlp limits each connection
            arguments.AddRange(["--limit-rate", Math.Max(1, limits.BytesPerSecond / limits.Connections).ToString(CultureInfo.InvariantCulture)]);
        }
        arguments.AddRange(["--continue", "--no-mtime", "-P", folder, "-o", "%(playlist_title,playlist_id|.)s/%(title).200B [%(id)s].%(ext)s",
            // In a folder of the video's file name, where PartsOf finds them
            "-o", "chapter:%(playlist_title,playlist_id|.)s/%(title).200B [%(id)s]/%(section_number)03d %(section_title,section_number)s.%(ext)s"]);
        arguments.AddRange(YtDlpOutput.Arguments);
        arguments.AddRange(["--", .. links.Select(link => link.AbsoluteUri)]);
        return arguments;
    }

    // Goes by what yt-dlp says, one after another: keeps each file it ends with, also as it's stopped, before it's that one's
    // turn to be saved, which may take longer than the next video; and answers whether there's room for the next
    private async Task HearAsync(ChannelReader<(YtDlpFile? File, YtDlpQuestion? Question)> said, string folder, string answers, DownloadChoices choices, YtDlpOutput output, MadeFiles made, VideoRoom room, ChannelWriter<MadeFile> whole, CancellationTokenSource run, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var (file, question) in said.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
            {
                if (question != null)
                {
                    await AnswerAsync(question, answers, output, room, run.Token).ConfigureAwait(false);
                }
                else if (file != null && MadeOf(file, folder, choices, output) is { } kept)
                {
                    await made.AddAsync(kept, CancellationToken.None).ConfigureAwait(false);
                    try
                    {
                        // Also where only its limits change, as it's saved nonetheless
                        await room.KeepAsync(kept, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        // Then nothing comes after it
                    }
                    whole.TryWrite(kept);
                }
            }
        }
        catch
        {
            // It would wait for an answer that doesn't come
            await run.CancelAsync().ConfigureAwait(false);
            throw;
        }
    }

    // Only what's in the transfer's folder, whatever an option of the user's has yt-dlp say
    private static MadeFile? MadeOf(YtDlpFile file, string folder, DownloadChoices choices, YtDlpOutput output) =>
        File.Exists(file.Path) && Path.GetFullPath(file.Path).StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? new MadeFile(PathIn(folder, file.Path), new FileInfo(file.Path).Length, file.Id, file.Video, output.IsPlaylist, PartsOf(folder, file.Path, choices.KeepsSubtitles))
            : null;

    // Has yt-dlp download its next video once there's room for it, or pass over one there's never enough for, as a playlist's
    // others may fit
    private async Task AnswerAsync(YtDlpQuestion question, string answers, YtDlpOutput output, VideoRoom room, CancellationToken cancellationToken)
    {
        var refusal = "";
        lock (_lock)
        {
            _waitsForRoom = true;
        }
        try
        {
            await room.TakeAsync(question.Needs, cancellationToken).ConfigureAwait(false);
        }
        catch (TransferException ex) when (ex is { Kind: TransferErrorKind.InsufficientStorage, IsTransient: false })
        {
            refusal = ex.Message;
            output.PassOver();
            lock (_lock)
            {
                _tooLarge = ex;
            }
        }
        lock (_lock)
        {
            _waitsForRoom = false;
        }
        // There at once with all it says, as yt-dlp reads it as soon as it finds it
        var answer = Path.Combine(answers, question.Answer.ToString(CultureInfo.InvariantCulture));
        await File.WriteAllTextAsync(answer + ".new", refusal, cancellationToken).ConfigureAwait(false);
        File.Move(answer + ".new", answer);
    }

    // The folder a run's answers go into, of a name of its own: a yt-dlp of before that's still there, as Naqel was stopped
    // without it, ends once its folder is gone, rather than write beside this one
    private static string NewAnswers(string folder)
    {
        const string prefix = ".answers-";
        foreach (var before in Directory.GetDirectories(folder, prefix + "*"))
        {
            DeleteAnswers(before);
        }
        var answers = Path.Combine(folder, prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(answers);
        return answers;
    }

    private static void DeleteAnswers(string answers)
    {
        try
        {
            Directory.Delete(answers, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It goes with the transfer's folder
        }
    }

    // Saves what yt-dlp made, one after another; what can't be saved stops yt-dlp
    private async Task SaveEachAsync(ChannelReader<MadeFile> whole, MadeFiles made, ITransferFiles files, VideoRoom room, DownloadChoices choices, CancellationTokenSource stopping, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var file in whole.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                files = await SaveAsync(file, made, files, room, choices, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Paused: what isn't saved yet is kept for the next run
        }
        catch
        {
            await stopping.CancelAsync().ConfigureAwait(false);
            throw;
        }
    }

    // Saves what's left of a video, keeping each of its files once it's there, and forgets what was made of it
    private async Task<ITransferFiles> SaveAsync(MadeFile file, MadeFiles made, ITransferFiles files, VideoRoom room, DownloadChoices choices, CancellationToken cancellationToken)
    {
        files = await PlaceAsync(file, files, cancellationToken).ConfigureAwait(false);
        var folder = file.Path[..(file.Path.LastIndexOf('/') + 1)];
        var name = VideoName.PathOf(choices.Preset.Name, file.Video.GetValueOrDefault, "") ?? Path.GetFileNameWithoutExtension(file.Path);
        foreach (var part in file.Parts.Where(part => !IsSaved(file, part)))
        {
            // In its playlist's folder all the same; the transfer's only video as the destination names it, where it does, and
            // what's kept beside it by that name with the ending of its own
            var within = folder + name + part.Ending;
            var target = files.FileName is not { } whole ? within
                : Playlist || file.InPlaylist ? $"{whole}/{within}"
                : part.Path == file.Path ? whole : Path.GetFileNameWithoutExtension(whole) + part.Ending;
            var last = part == file.Parts[^1];
            var saved = await files.SaveAsync(Path.Combine(files.WorkFolder, part.Path), target, VideoFile.TagOf(file.Id, last, part.Path), new InlineProgress(Delivering), cancellationToken).ConfigureAwait(false);
            room.Free([part]);
            lock (_lock)
            {
                _saved = [.. _saved, new VideoFile(saved, file.Id, last, part.Path)];
                _delivery = default;
                if (_output == null && !LeftOf(made).Any())
                {
                    // All of it, which what comes next says
                    _snapshot = Delivered();
                    continue;
                }
            }
            ReportProgress();
        }
        await made.ForgetAsync(file, CancellationToken.None).ConfigureAwait(false);
        // Also of those an earlier run had saved
        room.Free(file.Parts);
        return files;
    }

    private void Delivering(TransferProgress progress)
    {
        lock (_lock)
        {
            _delivery = new Delivery(progress.Transferred, progress.CurrentRate, progress.State switch
            {
                TransferState.Verifying => progress.Verified,
                // What differs is written again
                TransferState.Transferring => null,
                _ => _delivery.Checked
            });
            if (_output != null && !_waitsForRoom)
            {
                // It says how far the transfer is while it runs
                return;
            }
        }
        ReportProgress();
    }

    // Where the user's rules say the video goes, if they say: what the first of a playlist's is says for all of them
    private async Task<ITransferFiles> PlaceAsync(MadeFile file, ITransferFiles files, CancellationToken cancellationToken)
    {
        var content = new TransferContent { Files = [new ContentFile(Path.GetFileName(file.Path), file.Length)], Values = file.Video };
        var destination = await Host.PlaceAsync(_request, content, cancellationToken).ConfigureAwait(false);
        if (destination == _request.Destination)
        {
            return files;
        }
        _request = _request with { Destination = destination };
        return await Host.OpenFilesAsync(_request, cancellationToken).ConfigureAwait(false);
    }

    // The files yt-dlp ended a video with, each with what its name has after the video's: what's kept beside it, such as
    // ".info.json", then the video's own, or instead one for each of its chapters, in a folder of its name
    private static List<MadePart> PartsOf(string workFolder, string file, bool withSubtitles)
    {
        var folder = Path.GetDirectoryName(file)!;
        var name = Path.GetFileNameWithoutExtension(file);
        List<(string Path, string Ending)> parts =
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
        return [.. parts.Select(part => new MadePart(PathIn(workFolder, part.Path), part.Ending, new FileInfo(part.Path).Length))];
    }

    private static string PathIn(string folder, string file) => Path.GetRelativePath(folder, file).Replace('\\', '/');

    // By what it was made as, so one that Naqel had just saved when it stopped isn't saved once more
    private bool IsSaved(MadeFile file, MadePart part) => Saved.Any(saved => saved.Id == file.Id && saved.From == part.Path);

    private IEnumerable<MadePart> LeftOf(MadeFiles made) => made.Files.SelectMany(file => file.Parts.Where(part => !IsSaved(file, part)));

    private IReadOnlyList<VideoFile> Saved
    {
        get
        {
            lock (_lock)
            {
                return _saved;
            }
        }
    }

    private async Task LoadSavedAsync(ITransferFiles files, CancellationToken cancellationToken)
    {
        IReadOnlyList<VideoFile> saved = [.. (await files.GetSavedAsync(cancellationToken).ConfigureAwait(false)).Select(VideoFile.Of)];
        lock (_lock)
        {
            _saved = saved;
        }
    }

    // What went wrong: with a video what yt-dlp says, with a playlist how many of its videos are missing, and why
    private TransferException Failure(YtDlpOutput output, int exit, int saved)
    {
        var failure = output.Failure(exit);
        lock (_lock)
        {
            // Which yt-dlp only repeats
            failure = _tooLarge?.Message == failure.Message ? _tooLarge : failure;
        }
        // It says how many there are only with one it could look at, and passes over what's left out without a word
        var total = Math.Max(output.Count, saved + output.Errors.Count);
        return total > 1 && total > saved ? new SomeMissingException(Math.Clamp(output.Errors.Count, 1, total - saved), total, failure) : failure;
    }

    private void ReportProgress()
    {
        TransferSnapshot snapshot;
        lock (_lock)
        {
            snapshot = _snapshot = _output is { } output ? Downloaded(output) : Delivered();
        }
        Host.Report(Id, snapshot);
    }

    // While yt-dlp runs: what's saved, then what's whole and will be, then what this run is at: a video by its title; of a
    // playlist's each, the ones before the last started downloaded, if not yet saved. Read under the lock
    private TransferSnapshot Downloaded(YtDlpOutput output)
    {
        var saved = _saved;
        var ids = saved.Where(file => file.Last).Select(file => file.Id).ToHashSet(StringComparer.Ordinal);
        var videos = output.Videos;
        List<TransferFile> files = [.. saved.Select(file => file.Shown)];
        files.AddRange(_made!.Files.Where(file => !videos.Any(video => video.Id == file.Id) && !ids.Contains(file.Id)).Select(file => file.Shown));
        files.AddRange(videos.Where(video => video.Id == null || !ids.Contains(video.Id))
            .Select(video => new TransferFile("", video.Title ?? "", video.Size, video.Transferred, Done: false)));
        return _snapshot with
        {
            State = TransferStatus.Transferring,
            Transferred = _earlier + output.Transferred,
            Total = output.Total + _earlier,
            // Where it waits for others to be saved first, that's what moves
            Rate = _waitsForRoom ? _delivery.Rate : output.Rate,
            Saved = null,
            Checked = null,
            // Until yt-dlp says what it's at again, what it was at before
            Files = files.Count > 0 ? files : _snapshot.Files
        };
    }

    // Once all of it is in the transfer's folder, or what was when the transfer goes on: how much is where the transfer goes. Read under the
    // lock
    private TransferSnapshot Delivered()
    {
        var saved = _saved.Sum(file => file.Saved.Length ?? 0);
        var total = saved + LeftOf(_made!).Sum(part => part.Length);
        var ids = _saved.Where(file => file.Last).Select(file => file.Id).ToHashSet(StringComparer.Ordinal);
        return _snapshot with
        {
            State = _delivery.Checked == null ? TransferStatus.Saving : TransferStatus.Checking,
            Transferred = total,
            Total = total,
            Rate = _delivery.Checked == null ? _delivery.Rate : 0,
            Saved = _delivery.Checked == null ? saved + _delivery.Transferred : null,
            Checked = saved + _delivery.Checked,
            Files = [.. _saved.Select(file => file.Shown), .. _made!.Files.Where(file => !ids.Contains(file.Id)).Select(file => file.Shown)]
        };
    }

    // How far a file is on its way from the transfer's folder: how much is there, how fast, and how much of it was read back
    private readonly record struct Delivery(long Transferred, double Rate, long? Checked);

    // Told at once, on the transfer's own thread
    private sealed class InlineProgress(Action<TransferProgress> report) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => report(value);
    }

    /// <summary>
    /// A file that's saved, with the video it's of (<see cref="YtDlpFile.Id"/>), whether it's the last of that one's files, so
    /// the video is done, and what it was in the transfer's folder (<see cref="MadePart.Path"/>).
    /// </summary>
    private sealed record VideoFile(SavedFile Saved, string? Id, bool Last, string? From)
    {
        // By the name it has in its storage, which may be another than asked for
        public TransferFile Shown => new(Saved.Path.Contains('/') ? Saved.Path : "", Path.GetFileName(Saved.StoragePath ?? Saved.Path), Saved.Length, Saved.Length ?? 0, Done: true, Saved.Location);

        public static VideoFile Of(SavedFile saved)
        {
            var tag = saved.Tag is { } text ? JsonSerializer.Deserialize<VideoTag>(text) : null;
            return new VideoFile(saved, tag?.Id, tag?.Last ?? true, tag?.From);
        }

        /// <summary>What Naqel keeps with a file of a video (<see cref="SavedFile.Tag"/>).</summary>
        public static string TagOf(string? id, bool last, string from) => JsonSerializer.Serialize(new VideoTag(id, last, from));

        private sealed record VideoTag(string? Id, bool Last, string? From);
    }

    // Some of a playlist's videos couldn't be had; the others are saved
    private sealed class SomeMissingException(int count, int total, TransferException why)
        : TransferException($"{count} of {total} videos couldn't be transferred: {why.Message}", why.Kind, why.IsTransient, why.Side, why.RetryDelay, why)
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
