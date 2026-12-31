using System.Text.RegularExpressions;
using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager.Tests;

/// <summary>
/// Tests that measure how long something takes run alone, after the others: on a CI runner with a few processors, test
/// classes running alongside can hold the thread pool's threads, with synchronous file work, so a transfer's every
/// step waits for one. Lifting a transfer's limit once took 5.6 s on Windows that way, the pool growing from 5 threads to
/// 10 meanwhile, where it takes about 40 ms.
/// </summary>
[CollectionDefinition(nameof(TimingCollection), DisableParallelization = true)]
public sealed class TimingCollection;

/// <summary>
/// Naqel's own engine behind the manager: transfers of one file or a folder, pausing and resuming, restarts, failures and
/// limits, with real files.
/// </summary>
[Collection(nameof(TimingCollection))]
public sealed class NaqelEngineTests : IAsyncDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelManagerTests", Guid.NewGuid().ToString("N"));
    private readonly List<TransferManager> _managers = [];
    private readonly SlowResolver _slow = new();
    private readonly MemoryTransferStore _store = new();
    private readonly StorageLocations _locations = new();

    public NaqelEngineTests()
    {
        Directory.CreateDirectory(_temp);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Uri Output => new(Path.Combine(_temp, "out") + Path.DirectorySeparatorChar);

    public async ValueTask DisposeAsync()
    {
        foreach (var manager in _managers)
        {
            await manager.DisposeAsync();
        }
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // A file may still be open on a failing test, don't hide the real failure
        }
    }

    private async Task<TransferManager> StartAsync(TransferOptions? transfers = null, int maxActive = 10, ITransferPlacement? placement = null)
    {
        var engineOptions = new NaqelEngineOptions
        {
            TransferOptions = transfers ?? new TransferOptions
            {
                BufferSize = 1_000,
                MinSplitPartSize = 1_000,
                ProgressInterval = TimeSpan.FromMilliseconds(10),
                Retry = new RetryPolicy { MaxRetries = 0 }
            }
        };
        engineOptions.SourceResolvers.Add(_locations);
        engineOptions.SourceResolvers.Add(_slow);
        engineOptions.SourceResolvers.Add(new FileSourceResolver());
        engineOptions.TargetResolvers.Add(_locations);
        engineOptions.TargetResolvers.Add(new FileTargetResolver());
        engineOptions.TargetResolvers.Add(new UploadLinks());
        var options = new TransferManagerOptions { Store = _store, Locations = _locations, MaxActiveTransfers = maxActive, Placement = placement };
        options.Engines.Add(new NaqelEngine(engineOptions));
        var manager = new TransferManager(options);
        _managers.Add(manager);
        await manager.StartAsync(Token);
        return manager;
    }

    private static async Task<TransferInfo> EventuallyAsync(TransferManager manager, string transferId, Func<TransferInfo, bool> condition, string because)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            var transfer = manager.Find(transferId)!;
            if (condition(transfer))
            {
                return transfer;
            }
            try
            {
                await Task.Delay(5, timeout.Token);
            }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested)
            {
                Assert.Fail($"Timed out waiting until {because}; the transfer is {transfer.State} with {transfer.Progress.Transferred} bytes, {transfer.Error?.Message}");
            }
        }
    }

    private static Task<TransferInfo> StateAsync(TransferManager manager, string transferId, TransferStatus state) =>
        EventuallyAsync(manager, transferId, transfer => transfer.State == state, $"the transfer is {state}");

    [Fact]
    public async Task A_transfer_resumed_as_it_says_that_it_failed_runs_again()
    {
        await using var engine = new NaqelEngine(new NaqelEngineOptions());
        var host = new RefusingHost();
        await engine.StartAsync(host, Token);

        host.Transfer.SetResult(await engine.AddAsync(new TransferRequest("1", new Uri("https://example.test/a"), new Uri("location://out/")), Token));

        await host.RanTwice.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
    }

    // Has no transfer do anything, and has the first that failed asked to go on before its run has ended
    private sealed class RefusingHost : IEngineHost
    {
        private int _runs;
        private int _resumed;

        public TaskCompletionSource<IEngineTransfer> Transfer { get; } = new();

        public TaskCompletionSource RanTwice { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IEngineState State => throw new NotSupportedException();

        public IUserPrompt PromptFor(string transferId) => throw new NotSupportedException();

        public Task<ITransferFiles> OpenFilesAsync(TransferRequest request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _runs) == 2)
            {
                RanTwice.SetResult();
            }
            throw new TransferException("Not now", TransferErrorKind.NotFound);
        }

        public void Report(string transferId, TransferSnapshot snapshot)
        {
            if (snapshot.State == TransferStatus.Failed && Interlocked.Exchange(ref _resumed, 1) == 0)
            {
                Transfer.Task.WaitAsync(Token).GetAwaiter().GetResult().ResumeAsync(Token);
            }
        }
    }

    private static byte[] Content(int length, int seed)
    {
        var content = new byte[length];
        new Random(seed).NextBytes(content);
        return content;
    }

    private SlowSource Slow(string name, int length, int seed = 1, int delayMs = 2)
    {
        var source = new SlowSource(Content(length, seed), name, TimeSpan.FromMilliseconds(delayMs));
        _slow.Sources[name] = source;
        return source;
    }

    [Fact]
    public async Task A_folder_is_one_transfer_with_a_file_for_each_of_its_files()
    {
        var folder = Path.Combine(_temp, "in");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.WriteAllBytes(Path.Combine(folder, "a.txt"), Content(100, 1));
        File.WriteAllBytes(Path.Combine(folder, "sub", "b.txt"), Content(2_000, 2));
        var manager = await StartAsync();

        var transfer = await manager.AddAsync(new Uri(folder), Output, cancellationToken: Token);
        var done = await StateAsync(manager, transfer.Id, TransferStatus.Completed);

        Assert.Equal(["a.txt", "sub/b.txt"], done.Progress.Files.Select(file => file.Path).Order(StringComparer.Ordinal));
        Assert.All(done.Progress.Files, file => Assert.True(file.Done));
        Assert.Equal(2_100, done.Progress.Total);
        Assert.Equal(Content(2_000, 2), File.ReadAllBytes(Path.Combine(_temp, "out", "sub", "b.txt")));
    }

    [Fact]
    public async Task A_paused_transfer_continues_where_it_stopped()
    {
        var source = Slow("big.bin", 200_000);
        var manager = await StartAsync();
        var transfer = await manager.AddAsync(new Uri("slow:big.bin"), Output, cancellationToken: Token);
        await EventuallyAsync(manager, transfer.Id, transfer => transfer.Progress.Transferred > 20_000, "some bytes arrived");

        await manager.PauseAsync(transfer.Id, Token);
        await Task.Delay(100, Token);
        Assert.Equal(TransferStatus.Paused, manager.Find(transfer.Id)!.State);

        await manager.ResumeAsync(transfer.Id, Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);

        Assert.Equal(source.Content, File.ReadAllBytes(Path.Combine(_temp, "out", "big.bin")));
        // The second run asked only for what the first hadn't kept: more than 20 KB had arrived before the pause, and
        // the checkpoint trails what arrived by at most one read
        Assert.Equal(2, source.Reads.Count);
        Assert.True(source.Reads[1].Start >= 19_000, $"Continued from {source.Reads[1].Start}");
    }

    [Fact]
    public async Task A_file_moving_over_several_connections_shows_its_parts_until_it_stops()
    {
        Slow("big.bin", 200_000);
        var manager = await StartAsync(new TransferOptions
        {
            MaxConnections = 4,
            BufferSize = 1_000,
            MinSplitPartSize = 1_000,
            ProgressInterval = TimeSpan.FromMilliseconds(10),
            Retry = new RetryPolicy { MaxRetries = 0 }
        });
        var transfer = await manager.AddAsync(new Uri("slow:big.bin"), Output, cancellationToken: Token);

        var running = await EventuallyAsync(manager, transfer.Id, transfer => transfer.Progress.Files is [{ Parts.Count: 4 }], "the file was split into its parts");
        var parts = running.Progress.Files[0].Parts;
        Assert.Equal(0, parts[0].Start);
        Assert.Equal(200_000, parts.Sum(part => part.Length));
        Assert.Contains(parts, part => part.State == PartState.Running);

        await manager.PauseAsync(transfer.Id, Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Paused);
        await Task.Delay(50, Token);
        Assert.Empty(manager.Find(transfer.Id)!.Progress.Files[0].Parts);

        await manager.ResumeAsync(transfer.Id, Token);
        var done = await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        Assert.Empty(done.Progress.Files[0].Parts);
    }

    [Fact]
    public async Task After_a_restart_a_transfer_continues_from_its_checkpoint_and_skips_finished_files()
    {
        var first = Slow("a.bin", 5_000, seed: 1, delayMs: 0);
        var second = Slow("b.bin", 200_000, seed: 2);
        var manager = await StartAsync();
        var transfer = await manager.AddAsync(new Uri("slow:folder/"), Output, cancellationToken: Token);
        await EventuallyAsync(manager, transfer.Id, transfer => transfer.Progress.Files.Count == 2 && transfer.Progress.Files[1].Transferred > 20_000, "the second file is under way");
        var firstReads = first.Reads.Count;
        await manager.DisposeAsync();

        var restarted = await StartAsync();
        await StateAsync(restarted, transfer.Id, TransferStatus.Completed);

        Assert.Equal(first.Content, File.ReadAllBytes(Path.Combine(_temp, "out", "a.bin")));
        Assert.Equal(second.Content, File.ReadAllBytes(Path.Combine(_temp, "out", "b.bin")));
        Assert.Equal(firstReads, first.Reads.Count);
        Assert.Contains(second.Reads, range => range.Start > 0);
    }

    [Fact]
    public async Task A_file_thats_gone_at_its_source_doesnt_keep_the_others_from_moving_and_only_it_is_tried_again()
    {
        var first = Slow("a.bin", 1_000, delayMs: 0);
        var gone = Slow("b.bin", 1_000, delayMs: 0);
        var last = Slow("c.bin", 1_000, delayMs: 0);
        gone.Failure = new TransferException("The host has no such file", TransferErrorKind.NotFound, side: TransferSide.Source);
        var manager = await StartAsync();

        var transfer = await manager.AddAsync(new Uri("slow:folder/"), Output, cancellationToken: Token);
        var failed = await StateAsync(manager, transfer.Id, TransferStatus.Failed);

        Assert.Equal((TransferErrorKind.NotFound, "b.bin: The host has no such file"), (failed.Error!.Kind, failed.Error.Message));
        Assert.Equal([true, false, true], failed.Progress.Files.Select(file => file.Done));
        Assert.Equal(["a.bin", "c.bin"], FilesIn(Path.Combine(_temp, "out")));

        gone.Failure = null;
        await manager.ResumeAsync(transfer.Id, Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        Assert.Equal(["a.bin", "b.bin", "c.bin"], FilesIn(Path.Combine(_temp, "out")));
        Assert.Equal((1, 1), (first.Reads.Count, last.Reads.Count));
    }

    [Theory]
    [InlineData(TransferErrorKind.AccessDenied)]
    [InlineData(TransferErrorKind.QuotaExceeded)]
    public async Task A_failure_thats_about_more_than_one_file_stops_the_transfer_there(TransferErrorKind kind)
    {
        Slow("a.bin", 1_000, delayMs: 0).Failure = new TransferException("Not with this account", kind, side: TransferSide.Source);
        var next = Slow("b.bin", 1_000, delayMs: 0);
        var manager = await StartAsync();

        var transfer = await manager.AddAsync(new Uri("slow:folder/"), Output, cancellationToken: Token);
        var failed = await StateAsync(manager, transfer.Id, TransferStatus.Failed);

        Assert.Equal((kind, "Not with this account"), (failed.Error!.Kind, failed.Error.Message));
        Assert.Empty(next.Reads);
    }

    [Fact]
    public async Task A_folders_file_without_a_name_takes_its_sources_also_after_a_restart_and_is_deleted_by_it()
    {
        var root = Location("media");
        Slow("a.bin", 1_000, delayMs: 0);
        var source = Slow("film.mkv", 200_000);
        _slow.Unnamed.UnionWith(["a.bin", "film.mkv"]);
        var manager = await StartAsync();

        var transfer = await manager.AddAsync(new Uri("slow:folder/"), StorageLocations.UriOf("media"), cancellationToken: Token);
        var running = await EventuallyAsync(manager, transfer.Id, transfer => transfer.Progress.Transferred > 20_000, "some of the second arrived");
        Assert.Equal(["links/a.bin", "links/film.mkv"], running.Progress.Files.Select(file => file.Path));
        Assert.Equal(200_000, running.Progress.Files[1].Length);
        await manager.DisposeAsync();
        manager = await StartAsync();
        var done = await StateAsync(manager, transfer.Id, TransferStatus.Completed);

        Assert.Equal(["links/a.bin", "links/film.mkv"], done.Progress.Files.Select(file => file.Path));
        Assert.Equal(source.Content, File.ReadAllBytes(Path.Combine(root, "links", "film.mkv")));
        Assert.True(source.Reads[^1].Start >= 19_000, $"Continued from {source.Reads[^1].Start}");
        await manager.RemoveAsync(transfer.Id, deleteData: true, Token);
        Assert.Empty(FilesIn(Path.Combine(root, "links")));
    }

    [Fact]
    public async Task Lifting_a_running_transfers_limit_lets_it_finish_at_once()
    {
        Slow("lifted.bin", 200_000, delayMs: 0);
        var manager = await StartAsync();
        // 200 KB at 20 KB/s would take ten seconds
        var transfer = await manager.AddAsync(new Uri("slow:lifted.bin"), Output, limits: new TransferLimits { MaxBytesPerSecond = 20_000 }, cancellationToken: Token);
        var started = await EventuallyAsync(manager, transfer.Id, transfer => transfer.Progress.Transferred > 0, "the transfer started");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var pool = ThreadPoolNow();
        await manager.SetTransferLimitsAsync(transfer.Id, TransferLimits.None, Token);
        var lifted = watch.Elapsed;
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);

        // Say enough to tell where the time went, should it ever be slow again: lifting the limit, the transfer, or a
        // thread pool short of threads (see TimingCollection)
        Assert.True(
            watch.Elapsed < TimeSpan.FromSeconds(4),
            $"Took {watch.Elapsed.TotalMilliseconds} ms after lifting the limit, {lifted.TotalMilliseconds} ms of it to lift it, from "
                + $"{started.Progress.Transferred} bytes; thread pool before: {pool}, after: {ThreadPoolNow()}");
    }

    private static string ThreadPoolNow() =>
        $"{ThreadPool.ThreadCount} threads, {ThreadPool.PendingWorkItemCount} items waiting, {Environment.ProcessorCount} processors";

    #region Storage locations and deleting data

    private string Location(string name)
    {
        var root = Path.Combine(_temp, name);
        _locations.Add(name, new FileStorage(root));
        return root;
    }

    private string Folder(params (string Path, int Length)[] files)
    {
        var folder = Path.Combine(_temp, "in");
        foreach (var (path, length) in files)
        {
            var full = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, Content(length, path.Length));
        }
        return folder;
    }

    // Partial files without the random part of their names
    private static string[] FilesIn(string folder) =>
        Directory.Exists(folder)
            ? [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(file => Regex.Replace(Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/'), @"\.[0-9a-f]{8}(?=\.naqel-part$)", "")).Order(StringComparer.Ordinal)]
            : [];

    [Fact]
    public async Task What_a_transfer_saves_is_read_back_and_compared_when_the_user_wants_that()
    {
        var root = Path.Combine(_temp, "cloud");
        var film = Content(40_000, 1);
        ReadBackTarget? target = null;
        var goOn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // The storage changed a byte of what was written, which the first read finds
        _locations.Add("cloud", new CloudStorage(new FileStorage(root))
        {
            Wrap = written => target = new ReadBackTarget(written, read =>
            {
                if (read > 0)
                {
                    return null;
                }
                var partial = Assert.Single(Directory.GetFiles(root));
                var content = File.ReadAllBytes(partial);
                content[12_345] = (byte)~film[12_345];
                using (var file = new FileStream(partial, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                    file.Write(content);
                }
                return stream => new GatedStream(stream, 5_000, goOn.Task);
            })
        });
        var source = Path.Combine(_temp, "film.mkv");
        File.WriteAllBytes(source, film);
        var manager = await StartAsync();
        manager.CheckSavedFiles = true;

        var transfer = await manager.AddAsync(new Uri(source), StorageLocations.UriOf("cloud"), cancellationToken: Token);
        var checking = await EventuallyAsync(manager, transfer.Id, transfer => transfer is { State: TransferStatus.Checking, Progress.Checked: 5_000 }, "it's checked");

        Assert.Equal((40_000, 40_000, 0), (checking.Progress.Transferred, checking.Progress.Total, checking.Progress.Rate));
        Assert.Empty(Assert.Single(checking.Progress.Files).Parts);
        // Stopped meanwhile, it's checked anew once it goes on
        await manager.PauseAsync(transfer.Id, Token);
        var paused = await EventuallyAsync(manager, transfer.Id, transfer => transfer is { State: TransferStatus.Paused, Progress.Checked: null }, "it's paused");
        Assert.Equal(40_000, paused.Progress.Transferred);
        goOn.SetResult();
        await manager.ResumeAsync(transfer.Id, Token);
        var done = await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        Assert.Null(done.Progress.Checked);
        Assert.Equal(film, File.ReadAllBytes(Path.Combine(root, "film.mkv")));
        Assert.Equal(2, target!.Reads);

        // One that starts once it's turned off isn't
        manager.CheckSavedFiles = false;
        var second = await manager.AddAsync(new Uri(source), StorageLocations.UriOf("cloud"), cancellationToken: Token);
        await StateAsync(manager, second.Id, TransferStatus.Completed);
        Assert.Equal(0, target.Reads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_an_upload_that_was_stopped_left_goes_once_it_starts_over_or_its_transfer_is_removed(bool removed)
    {
        var root = Path.Combine(_temp, "cloud");
        _locations.Add("cloud", new CloudStorage(new FileStorage(root)) { Wrap = target => new LeavingTarget(target) });
        var source = Slow("film.mkv", 20_000, delayMs: 0);
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.Gate = held.Task;
        var manager = await StartAsync(placement: new Placement());
        // The user's rules say that it goes there only once it's known what it is
        var transfer = await manager.AddAsync(new Uri("slow:film.mkv"), new Uri("https://example.test/upload"), with: transfer => transfer with { ByRules = true }, cancellationToken: Token);
        await EventuallyAsync(manager, transfer.Id, _ => Directory.Exists(root) && FilesIn(root).Length > 0, "it's being uploaded");
        await manager.PauseAsync(transfer.Id, Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Paused);
        Assert.EndsWith(".naqel-part", Assert.Single(FilesIn(root)), StringComparison.Ordinal);

        if (removed)
        {
            await manager.RemoveAsync(transfer.Id, cancellationToken: Token);
        }
        else
        {
            held.SetResult();
            await manager.ResumeAsync(transfer.Id, Token);
            await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        }

        Assert.Equal(removed ? [] : ["films/film.mkv"], FilesIn(root));
    }

    private sealed class Placement : ITransferPlacement
    {
        public Uri? Place(TransferInfo transfer, ITransferEngine engine, TransferContent content) => StorageLocations.UriOf("cloud", "films");
    }

    [Fact]
    public async Task Removing_a_completed_transfer_with_its_data_deletes_its_files_from_the_location()
    {
        var root = Location("media");
        var folder = Folder(("a.txt", 100), ("sub/b.txt", 2_000));
        File.WriteAllBytes(Path.Combine(_temp, "media-other.txt"), [1]);
        var manager = await StartAsync();
        var transfer = await manager.AddAsync(new Uri(folder), StorageLocations.UriOf("media"), cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "not-this-transfers.txt"), [1]);

        await manager.RemoveAsync(transfer.Id, deleteData: true, Token);

        Assert.Equal(["not-this-transfers.txt"], FilesIn(root));
        // The folder made for one of them is gone with it
        Assert.Empty(Directory.GetDirectories(root));
        Assert.Null(manager.Find(transfer.Id));
    }

    [Fact]
    public async Task Removing_a_transfer_with_its_data_keeps_the_folder_it_saved_to_and_those_with_something_else_in_them()
    {
        var root = Location("media");
        var folder = Folder(("a/one.txt", 100), ("a/b/two.txt", 100), ("c/d/three.txt", 100));
        var manager = await StartAsync();
        var transfer = await manager.AddAsync(new Uri(folder), StorageLocations.UriOf("media", "backup"), cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        File.WriteAllBytes(Path.Combine(root, "backup", "a", "note.txt"), [1]);

        await manager.RemoveAsync(transfer.Id, deleteData: true, Token);
        Assert.Equal(["backup/a/note.txt"], FilesIn(root));
        Assert.Equal(["backup", "backup/a"], FoldersIn(root));

        File.Delete(Path.Combine(root, "backup", "a", "note.txt"));
        var again = await manager.AddAsync(new Uri(folder), StorageLocations.UriOf("media", "backup"), cancellationToken: Token);
        await StateAsync(manager, again.Id, TransferStatus.Completed);
        await manager.RemoveAsync(again.Id, deleteData: true, Token);
        Assert.Equal(["backup"], FoldersIn(root));
    }

    private static string[] FoldersIn(string folder) =>
        [.. Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).Select(inner => Path.GetRelativePath(folder, inner).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Removing_an_unfinished_transfer_discards_what_its_target_kept_also_without_deleting_its_files(bool located, bool deleteData)
    {
        Slow("a.bin", 1_000, delayMs: 0);
        Slow("sub/big.bin", 200_000);
        var root = located ? Location("media") : Path.Combine(_temp, "out");
        var manager = await StartAsync();
        var transfer = await manager.AddAsync(new Uri("slow:folder/"), located ? StorageLocations.UriOf("media") : Output, cancellationToken: Token);
        await EventuallyAsync(manager, transfer.Id, transfer => transfer.Progress.Transferred > 20_000, "some bytes arrived");
        await manager.PauseAsync(transfer.Id, Token);
        Assert.Equal(["a.bin", "sub/big.bin" + StorageFileNames.PartialExtension], FilesIn(root));

        await manager.RemoveAsync(transfer.Id, deleteData, Token);

        // What finished stays unless it's to go too
        Assert.Equal(deleteData ? [] : ["a.bin"], FilesIn(root));
        Assert.Empty(Directory.GetDirectories(root));
        Assert.Null(await _store.GetEngineStateAsync(transfer.Id, "checkpoint:sub/big.bin", Token));
    }

    [Fact]
    public async Task An_unfinished_transfer_is_removed_also_when_what_its_target_kept_cant_be_reached()
    {
        Slow("big.bin", 200_000);
        var root = Location("media");
        var manager = await StartAsync();
        var transfer = await manager.AddAsync(new Uri("slow:big.bin"), StorageLocations.UriOf("media"), cancellationToken: Token);
        await EventuallyAsync(manager, transfer.Id, transfer => transfer.Progress.Transferred > 20_000, "some bytes arrived");
        await manager.PauseAsync(transfer.Id, Token);
        _locations.Remove("media");

        await manager.RemoveAsync(transfer.Id, cancellationToken: Token);

        Assert.Null(manager.Find(transfer.Id));
        Assert.Equal(["big.bin" + StorageFileNames.PartialExtension], FilesIn(root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_folder_transfers_were_given_of_their_own_goes_with_the_last_of_them(bool located)
    {
        var root = located ? Location("media") : Path.Combine(_temp, "out");
        var into = new Uri((located ? StorageLocations.UriOf("media") : Output).AbsoluteUri + "talks/a%20list/");
        Slow("big.bin", 200_000);
        var manager = await StartAsync();
        var first = await manager.AddAsync(new Uri("slow:big.bin"), into, with: transfer => transfer with { Folder = "a list" }, cancellationToken: Token);
        // One that hasn't saved anything there yet, but may still
        var second = await manager.AddAsync(new Uri("slow:nothing.bin"), into, with: transfer => transfer with { Folder = "a list" }, cancellationToken: Token);
        await StateAsync(manager, second.Id, TransferStatus.Failed);
        await EventuallyAsync(manager, first.Id, transfer => transfer.Progress.Transferred > 20_000, "some bytes arrived");

        await manager.RemoveAsync(first.Id, cancellationToken: Token);
        Assert.Equal(["talks", "talks/a list"], FoldersIn(root));

        await manager.RemoveAsync(second.Id, cancellationToken: Token);
        // Only theirs: the one it's in is where the user had them go
        Assert.Equal(["talks"], FoldersIn(root));
        Assert.Empty(FilesIn(root));
    }

    [Fact]
    public async Task Removing_a_transfer_that_kept_both_files_deletes_only_its_own_in_a_location_and_a_folder()
    {
        var shared = Location("shared");
        var output = Path.Combine(_temp, "out");
        foreach (var there in new[] { shared, output })
        {
            Directory.CreateDirectory(there);
            File.WriteAllBytes(Path.Combine(there, "a.txt"), [42]);
        }
        var folder = Folder(("a.txt", 100));
        var manager = await StartAsync();
        var plain = await manager.AddAsync(new Uri(folder), Output, writeMode: TransferWriteMode.KeepBoth, cancellationToken: Token);
        var beside = await manager.AddAsync(new Uri(folder), StorageLocations.UriOf("shared"), writeMode: TransferWriteMode.KeepBoth, cancellationToken: Token);
        await StateAsync(manager, plain.Id, TransferStatus.Completed);
        await StateAsync(manager, beside.Id, TransferStatus.Completed);
        Assert.Equal(["a (1).txt", "a.txt"], FilesIn(shared));
        Assert.Equal(["a (1).txt", "a.txt"], FilesIn(output));

        await manager.RemoveAsync(plain.Id, deleteData: true, Token);
        await manager.RemoveAsync(beside.Id, deleteData: true, Token);

        // Where each was written, whoever the file under the name asked for belongs to
        foreach (var there in new[] { shared, output })
        {
            Assert.Equal(["a.txt"], FilesIn(there));
            Assert.Equal([42], File.ReadAllBytes(Path.Combine(there, "a.txt")));
        }
    }

    [Fact]
    public async Task Removing_a_transfer_with_its_data_deletes_its_files_from_a_folder_of_the_computer_with_the_folders_made_for_them()
    {
        var output = Path.Combine(_temp, "out");
        var folder = Folder(("a.txt", 100), ("sub/deep/b.txt", 2_000));
        var single = Path.Combine(_temp, "single.txt");
        File.WriteAllBytes(single, [1, 2, 3]);
        var manager = await StartAsync();
        var transfer = await manager.AddAsync(new Uri(folder), Output, cancellationToken: Token);
        // One its destination names itself, beside something else
        var named = await manager.AddAsync(new Uri(single), new Uri(Path.Combine(_temp, "named", "renamed.txt")), cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        await StateAsync(manager, named.Id, TransferStatus.Completed);
        Assert.Equal(["renamed.txt"], FilesIn(Path.Combine(_temp, "named")));
        File.WriteAllBytes(Path.Combine(output, "not-this-transfers.txt"), [1]);
        // One the user deleted already
        File.Delete(Path.Combine(output, "a.txt"));

        await manager.RemoveAsync(transfer.Id, deleteData: true, Token);
        await manager.RemoveAsync(named.Id, deleteData: true, Token);

        Assert.Equal(["not-this-transfers.txt"], FilesIn(output));
        Assert.Empty(Directory.GetDirectories(output));
        Assert.Empty(FilesIn(Path.Combine(_temp, "named")));
        // What they were copied from stays
        Assert.Equal(["a.txt", "sub/deep/b.txt"], FilesIn(folder));
        Assert.True(File.Exists(single));
    }

    [Theory]
    [InlineData(TransferWriteMode.KeepBoth)]
    [InlineData(TransferWriteMode.Overwrite)]
    [InlineData(TransferWriteMode.Fail)]
    public async Task A_transfers_write_mode_decides_what_happens_to_a_file_thats_there_in_a_location_and_a_folder(TransferWriteMode mode)
    {
        var root = Location("media");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "a.txt"), [42]);
        var output = Path.Combine(_temp, "out");
        Directory.CreateDirectory(output);
        File.WriteAllBytes(Path.Combine(output, "a.txt"), [42]);
        var folder = Folder(("a.txt", 100));
        var manager = await StartAsync();

        var located = await manager.AddAsync(new Uri(folder), StorageLocations.UriOf("media"), writeMode: mode, cancellationToken: Token);
        var plain = await manager.AddAsync(new Uri(folder), Output, writeMode: mode, cancellationToken: Token);
        var states = new[] { await StateAsync(manager, located.Id, mode == TransferWriteMode.Fail ? TransferStatus.Failed : TransferStatus.Completed),
            await StateAsync(manager, plain.Id, mode == TransferWriteMode.Fail ? TransferStatus.Failed : TransferStatus.Completed) };

        Assert.All(states, state => Assert.Equal(mode, state.WriteMode));
        foreach (var where in new[] { root, output })
        {
            Assert.Equal(mode == TransferWriteMode.KeepBoth ? ["a (1).txt", "a.txt"] : ["a.txt"], FilesIn(where));
            Assert.Equal(mode == TransferWriteMode.Overwrite ? 100 : 1, new FileInfo(Path.Combine(where, "a.txt")).Length);
        }
        if (mode == TransferWriteMode.Fail)
        {
            Assert.All(states, state => Assert.Equal(TransferErrorKind.AlreadyExists, state.Error!.Kind));
        }
    }

    [Theory]
    [InlineData(TransferWriteMode.Skip)]
    [InlineData(TransferWriteMode.SkipUnchanged)]
    public async Task Files_that_are_there_are_skipped_and_stay_when_the_transfer_goes(TransferWriteMode mode)
    {
        var root = Location("media");
        var folder = Folder(("same.txt", 100), ("changed.txt", 100), ("larger.txt", 100), ("new.txt", 100));
        var changed = new DateTime(2024, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        foreach (var file in Directory.GetFiles(folder))
        {
            File.SetLastWriteTimeUtc(file, changed);
        }
        foreach (var where in new[] { root, Path.Combine(_temp, "out") })
        {
            Directory.CreateDirectory(where);
            foreach (var (name, length, time) in new[] { ("same.txt", 100, changed.AddSeconds(1)), ("changed.txt", 100, changed.AddDays(-1)), ("larger.txt", 1, changed) })
            {
                File.WriteAllBytes(Path.Combine(where, name), new byte[length]);
                File.SetLastWriteTimeUtc(Path.Combine(where, name), time);
            }
        }
        var manager = await StartAsync();

        foreach (var (where, destination) in new[] { (root, StorageLocations.UriOf("media")), (Path.Combine(_temp, "out"), Output) })
        {
            var transfer = await StateAsync(manager, (await manager.AddAsync(new Uri(folder), destination, writeMode: mode, cancellationToken: Token)).Id, TransferStatus.Completed);

            string[] left = mode == TransferWriteMode.Skip ? ["changed.txt", "larger.txt", "same.txt"] : ["same.txt"];
            Assert.Equal(left, transfer.Progress.Files.Where(file => file.Skipped).Select(file => file.Name).Order(StringComparer.Ordinal));
            Assert.All(transfer.Progress.Files, file => Assert.Equal((true, Path.Combine(where, file.Name)), (file.Done, file.Location)));
            Assert.Equal(transfer.Progress.Total, transfer.Progress.Transferred);
            Assert.Equal(["changed.txt", "larger.txt", "new.txt", "same.txt"], FilesIn(where));
            foreach (var name in new[] { "same.txt", "changed.txt", "larger.txt", "new.txt" })
            {
                var content = File.ReadAllBytes(Path.Combine(where, name));
                Assert.Equal(left.Contains(name) ? new byte[name == "larger.txt" ? 1 : 100] : File.ReadAllBytes(Path.Combine(folder, name)), content);
            }
            // What it wrote has its source's time, so the next run leaves all of it
            Assert.Equal(changed, File.GetLastWriteTimeUtc(Path.Combine(where, "new.txt")));
            var again = await StateAsync(manager, (await manager.AddAsync(new Uri(folder), destination, writeMode: mode, cancellationToken: Token)).Id, TransferStatus.Completed);
            Assert.All(again.Progress.Files, file => Assert.True(file.Skipped));

            // They aren't the transfer's
            await manager.RemoveAsync(again.Id, deleteData: true, Token);
            Assert.Equal(4, FilesIn(where).Length);
            await manager.RemoveAsync(transfer.Id, deleteData: true, Token);
            Assert.Equal(left, FilesIn(where));
        }
    }

    [Fact]
    public async Task One_that_skips_waits_for_another_that_writes_the_file_and_then_leaves_it()
    {
        var root = Location("media");
        var written = Slow("one", 60_000);
        Slow("two", 100, seed: 2, delayMs: 0);
        var manager = await StartAsync();
        var destination = new Uri("location://media/a.bin");

        var first = await manager.AddAsync(new Uri("slow:one"), destination, writeMode: TransferWriteMode.Overwrite, cancellationToken: Token);
        await StateAsync(manager, first.Id, TransferStatus.Transferring);
        var second = await manager.AddAsync(new Uri("slow:two"), destination, writeMode: TransferWriteMode.Skip, cancellationToken: Token);
        var skipped = await StateAsync(manager, second.Id, TransferStatus.Completed);

        Assert.True(Assert.Single(skipped.Progress.Files).Skipped);
        Assert.Equal(TransferStatus.Completed, manager.Find(first.Id)!.State);
        Assert.Equal(written.Content, File.ReadAllBytes(Path.Combine(root, "a.bin")));
    }

    [Fact]
    public async Task A_single_file_its_resolver_didnt_describe_goes_into_a_location_under_its_own_name()
    {
        var root = Location("media");
        var source = Slow("named.bin", 3_000, delayMs: 0);
        _slow.Describe = false;
        var manager = await StartAsync();

        var transfer = await manager.AddAsync(new Uri("slow:named.bin"), StorageLocations.UriOf("media"), cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);

        Assert.Equal(source.Content, File.ReadAllBytes(Path.Combine(root, "named.bin")));
    }

    [Fact]
    public async Task A_storage_is_asked_to_copy_a_file_of_a_transfer_by_itself()
    {
        var root = Path.Combine(_temp, "cloud");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "a.bin"), Content(5_000, 1));
        var asked = new List<string>();
        _locations.Add("cloud", new CloudStorage(new FileStorage(root)) { Wrap = target => new AskedTarget(target, asked) });
        await using var manager = await StartAsync();

        var transfer = await manager.AddAsync(new Uri("location://cloud/a.bin"), new Uri("location://cloud/copy.bin"), cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);

        Assert.Equal([Path.Combine(root, "a.bin")], asked);
        Assert.Equal(Content(5_000, 1), File.ReadAllBytes(Path.Combine(root, "copy.bin")));
    }

    private sealed class AskedTarget(ITransferTarget target, List<string> asked) : ICopyingTarget
    {
        public TargetCapabilities Capabilities => target.Capabilities;

        public bool CanCopy(ITransferSource source)
        {
            asked.Add(((FileSource)source).Path);
            return ((ICopyingTarget)target).CanCopy(source);
        }

        public Task<ITargetSession> OpenAsync(TargetOpenRequest request, CancellationToken cancellationToken) => target.OpenAsync(request, cancellationToken);
    }

    [Fact]
    public async Task A_folder_goes_from_one_location_to_another_with_its_empty_folders_and_they_go_with_its_files()
    {
        var from = new FileStorage(Path.Combine(_temp, "from"));
        _locations.Add("from", from);
        _locations.Add("to", new FileStorage(Path.Combine(_temp, "to")));
        foreach (var folder in new[] { "trip/days/one", "trip/none/deep", "trip/there", "other" })
        {
            await from.CreateFolderAsync(folder, Token);
        }
        File.WriteAllBytes(Path.Combine(from.Root, "trip", "days", "one", "a.jpg"), Content(5_000, 1));
        Directory.CreateDirectory(Path.Combine(_temp, "to", "trip", "there"));
        await using var manager = await StartAsync();
        string[] Folders() => [.. Directory.GetDirectories(Path.Combine(_temp, "to"), "*", SearchOption.AllDirectories).Select(folder => Path.GetRelativePath(Path.Combine(_temp, "to"), folder).Replace('\\', '/')).Order(StringComparer.Ordinal)];

        var transfer = await manager.AddAsync(new Uri("location://from/trip/"), new Uri("location://to/trip/"), cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);

        Assert.Equal(["trip", "trip/days", "trip/days/one", "trip/none", "trip/none/deep", "trip/there"], Folders());
        Assert.Equal(Content(5_000, 1), File.ReadAllBytes(Path.Combine(_temp, "to", "trip", "days", "one", "a.jpg")));

        // Not the one that was there before
        await manager.RemoveAsync(transfer.Id, deleteData: true, Token);
        Assert.Equal(["trip", "trip/there"], Folders());
    }

    #endregion

    #region The same file

    // The same folder, as a location and as one of the computer
    private (Uri Located, Uri Plain, string Root) SameFile(string name)
    {
        var root = Location("media");
        return (new Uri($"location://media/{name}"), new Uri(Path.Combine(root, name)), root);
    }

    private SlowSource Gated(string name, int seed, out TaskCompletionSource gate)
    {
        var source = Slow(name, 5_000, seed, delayMs: 0);
        gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.Gate = gate.Task;
        return source;
    }

    private static Task<TransferInfo> WaitsAsync(TransferManager manager, string transferId) =>
        EventuallyAsync(manager, transferId, transfer => transfer is { State: TransferStatus.Queued, WaitsUntil: null, Error.Key: "naqel.transfers.fileInUse" }, "it waits for the file");

    [Fact]
    public async Task A_transfer_that_replaces_a_file_another_writes_waits_for_it_without_holding_a_place()
    {
        var (located, plain, root) = SameFile("film.bin");
        Gated("one", 1, out var gate);
        var two = Slow("two", 6_000, 2, delayMs: 0);
        var other = Slow("other", 4_000, 3, delayMs: 0);
        var manager = await StartAsync(maxActive: 2);

        var first = await manager.AddAsync(new Uri("slow:one"), located, writeMode: TransferWriteMode.Overwrite, cancellationToken: Token);
        await StateAsync(manager, first.Id, TransferStatus.Transferring);
        var second = await manager.AddAsync(new Uri("slow:two"), plain, writeMode: TransferWriteMode.Overwrite, cancellationToken: Token);
        var waiting = await WaitsAsync(manager, second.Id);
        var third = await manager.AddAsync(new Uri("slow:other"), new Uri("location://media/other.bin"), writeMode: TransferWriteMode.Overwrite, cancellationToken: Token);
        await StateAsync(manager, third.Id, TransferStatus.Completed);

        Assert.Equal("Another transfer is saving film.bin. This transfer continues when the other one finishes.", waiting.Error!.Message);
        Assert.Equal("film.bin", waiting.Error.Arguments["name"]);
        Assert.Empty(two.Reads);
        Assert.Equal(TransferStatus.Queued, manager.Find(second.Id)!.State);
        gate.SetResult();
        await StateAsync(manager, first.Id, TransferStatus.Completed);
        Assert.Null((await StateAsync(manager, second.Id, TransferStatus.Completed)).Error);
        Assert.Equal(["film.bin", "other.bin"], FilesIn(root));
        Assert.Equal(two.Content, File.ReadAllBytes(Path.Combine(root, "film.bin")));
        Assert.Equal(other.Content, File.ReadAllBytes(Path.Combine(root, "other.bin")));
    }

    [Fact]
    public async Task Transfers_that_replace_the_same_file_do_so_in_the_order_they_were_added()
    {
        var (located, plain, root) = SameFile("film.bin");
        Gated("one", 1, out var gate);
        var sources = Enumerable.Range(2, 5).Select(number => Slow($"number{number}", 3_000, number)).ToList();
        var manager = await StartAsync();

        var transfers = new List<TransferInfo> { await manager.AddAsync(new Uri("slow:one"), located, writeMode: TransferWriteMode.Overwrite, cancellationToken: Token) };
        await StateAsync(manager, transfers[0].Id, TransferStatus.Transferring);
        for (var number = 2; number < 7; number++)
        {
            transfers.Add(await manager.AddAsync(new Uri($"slow:number{number}"), number % 2 == 0 ? plain : located, writeMode: TransferWriteMode.Overwrite, cancellationToken: Token));
            await WaitsAsync(manager, transfers[^1].Id);
        }
        // One that's removed doesn't keep those after it waiting
        await manager.RemoveAsync(transfers[2].Id, cancellationToken: Token);
        transfers.RemoveAt(2);
        gate.SetResult();

        var done = new List<DateTimeOffset>();
        foreach (var transfer in transfers)
        {
            done.Add((await StateAsync(manager, transfer.Id, TransferStatus.Completed)).Completed!.Value);
        }
        Assert.Equal(done.Order(), done);
        Assert.Equal(sources[^1].Content, File.ReadAllBytes(Path.Combine(root, "film.bin")));
        Assert.Equal(["film.bin"], FilesIn(root));
    }

    [Fact]
    public async Task A_transfer_that_waits_for_a_file_goes_on_when_the_one_that_wrote_it_is_paused()
    {
        var (located, plain, root) = SameFile("film.bin");
        var one = Gated("one", 1, out var gate);
        var two = Slow("two", 3_000, 2, delayMs: 0);
        var manager = await StartAsync();
        var first = await manager.AddAsync(new Uri("slow:one"), located, writeMode: TransferWriteMode.Overwrite, cancellationToken: Token);
        await StateAsync(manager, first.Id, TransferStatus.Transferring);
        var second = await manager.AddAsync(new Uri("slow:two"), plain, writeMode: TransferWriteMode.Overwrite, cancellationToken: Token);
        await WaitsAsync(manager, second.Id);

        await manager.PauseAsync(first.Id, Token);
        await StateAsync(manager, second.Id, TransferStatus.Completed);
        Assert.Equal(two.Content, File.ReadAllBytes(Path.Combine(root, "film.bin")));

        gate.SetResult();
        await manager.ResumeAsync(first.Id, Token);
        await StateAsync(manager, first.Id, TransferStatus.Completed);
        Assert.Equal(one.Content, File.ReadAllBytes(Path.Combine(root, "film.bin")));
        Assert.Equal(["film.bin"], FilesIn(root));
    }

    [Fact]
    public async Task A_transfer_that_waits_for_a_file_goes_on_once_its_written_though_the_other_has_more_to_write()
    {
        var (_, plain, root) = SameFile("a.bin");
        Gated("a.bin", 1, out var writesA);
        var b = Gated("b.bin", 2, out var writesB);
        var manager = await StartAsync();
        var first = await manager.AddAsync(new Uri("slow:folder/"), StorageLocations.UriOf("media"), writeMode: TransferWriteMode.Overwrite, cancellationToken: Token);
        await StateAsync(manager, first.Id, TransferStatus.Transferring);
        var two = Slow("two", 3_000, 3, delayMs: 0);
        var second = await manager.AddAsync(new Uri("slow:two"), plain, writeMode: TransferWriteMode.Overwrite, cancellationToken: Token);
        await WaitsAsync(manager, second.Id);

        writesA.SetResult();
        await StateAsync(manager, second.Id, TransferStatus.Completed);
        Assert.Equal(TransferStatus.Transferring, manager.Find(first.Id)!.State);
        writesB.SetResult();
        await StateAsync(manager, first.Id, TransferStatus.Completed);

        Assert.Equal(two.Content, File.ReadAllBytes(Path.Combine(root, "a.bin")));
        Assert.Equal(b.Content, File.ReadAllBytes(Path.Combine(root, "b.bin")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_transfer_that_keeps_both_takes_the_next_name_while_another_replaces_the_file(bool asLocation)
    {
        var (located, plain, root) = SameFile("film.bin");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "film (1).bin"), [1]);
        var one = Gated("one", 1, out var gate);
        var two = Slow("two", 3_000, 2, delayMs: 0);
        var manager = await StartAsync();
        var first = await manager.AddAsync(new Uri("slow:one"), located, writeMode: TransferWriteMode.Overwrite, cancellationToken: Token);
        await StateAsync(manager, first.Id, TransferStatus.Transferring);

        var second = await manager.AddAsync(new Uri("slow:two"), asLocation ? located : plain, writeMode: TransferWriteMode.KeepBoth, cancellationToken: Token);
        await StateAsync(manager, second.Id, TransferStatus.Completed);
        gate.SetResult();
        await StateAsync(manager, first.Id, TransferStatus.Completed);

        Assert.Equal(["film (1).bin", "film (2).bin", "film.bin"], FilesIn(root));
        Assert.Equal(one.Content, File.ReadAllBytes(Path.Combine(root, "film.bin")));
        Assert.Equal(two.Content, File.ReadAllBytes(Path.Combine(root, "film (2).bin")));
    }

    [Fact]
    public async Task A_transfer_thats_to_fail_on_a_file_does_so_at_once_while_another_writes_it()
    {
        var (located, plain, root) = SameFile("film.bin");
        var one = Gated("one", 1, out var gate);
        var two = Slow("two", 3_000, 2, delayMs: 0);
        var manager = await StartAsync();
        var first = await manager.AddAsync(new Uri("slow:one"), located, writeMode: TransferWriteMode.KeepBoth, cancellationToken: Token);
        await StateAsync(manager, first.Id, TransferStatus.Transferring);

        var second = await manager.AddAsync(new Uri("slow:two"), plain, writeMode: TransferWriteMode.Fail, cancellationToken: Token);
        var failed = await StateAsync(manager, second.Id, TransferStatus.Failed);
        gate.SetResult();
        await StateAsync(manager, first.Id, TransferStatus.Completed);

        Assert.Equal(TransferErrorKind.AlreadyExists, failed.Error!.Kind);
        Assert.Empty(two.Reads);
        Assert.Equal(["film.bin"], FilesIn(root));
        Assert.Equal(one.Content, File.ReadAllBytes(Path.Combine(root, "film.bin")));
    }

    #endregion
}
