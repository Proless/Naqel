using System.Runtime.CompilerServices;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager.Tests;

/// <summary>
/// Jobs that move files between locations: that no file is ever missing from both places, wherever they're stopped, and that
/// the other jobs find their files where they went.
/// </summary>
public sealed class JobMoveTests : IAsyncDisposable
{
    private static readonly Dictionary<string, string> Trip = new() { ["a.txt"] = "the first", ["deep/b.txt"] = "the second", ["deep/c.txt"] = "the third" };

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelMoveTests", Guid.NewGuid().ToString("N"));
    private readonly List<JobManager> _managers = [];
    private MemoryJobStore _store = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string From => Path.Combine(_temp, "from");

    private string To => Path.Combine(_temp, "to");

    public async ValueTask DisposeAsync()
    {
        foreach (var manager in _managers)
        {
            await manager.DisposeAsync();
        }
        Directory.Delete(_temp, recursive: true);
    }

    // The kinds of moves: file by file, all of a folder at once, and each file by itself into a folder that's there
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Stopped_at_any_step_each_file_is_whole_in_a_place_and_the_next_run_moves_what_is_left(bool renames, bool merges)
    {
        for (var step = 1; ; step++)
        {
            Assert.True(step < 1_000, "It never got to its end");
            Clear();
            Put(From, Trip);
            Directory.CreateDirectory(Path.Combine(From, "trip", "empty"));
            if (merges)
            {
                Put(To, new() { ["a.txt"] = "another" });
            }
            var crash = new Crash(step);
            var stopped = await StartAsync(new StepStorage(From, crash, renames), new StepStorage(To, crash, renames), new StepStore(_store, crash));
            JobInfo? job = null;
            try
            {
                job = await AddAsync(stopped);
                await EventuallyAsync(() => crash.IsOver || stopped.Find(job.Id)!.State is JobState.Completed or JobState.Failed, "the job ends, or the crash does");
            }
            catch (IOException) when (crash.IsOver)
            {
                // Before it was added
            }
            await stopped.DisposeAsync();
            _managers.Remove(stopped);

            foreach (var (path, content) in Trip)
            {
                var places = new[] { From, To }.SelectMany(root => Directory.Exists(root) ? Directory.GetFiles(root, "*.txt", SearchOption.AllDirectories) : []);
                Assert.True(places.Any(file => File.ReadAllText(file) == content), $"{path} is gone after stopping at step {step}");
            }
            if (job == null || (await _store.LoadAsync(Token)).Count == 0)
            {
                continue;
            }

            var again = await StartAsync(new StepStorage(From, null, renames), new StepStorage(To, null, renames), _store);
            var done = await DoneAsync(again, job.Id);
            Assert.True(done.State == JobState.Completed, $"After stopping at step {step}: {done.Error?.Message}");
            Assert.False(Directory.Exists(Path.Combine(From, "trip")), $"The folder is left after stopping at step {step}");
            Assert.True(Directory.Exists(Path.Combine(To, "trip", "empty")));
            // Of what was being written nothing is left, but for a partial file that was only just made, and couldn't be noted
            Assert.All(Files(To).Where(file => StorageFileNames.IsPartial(file.Key)), file => Assert.Empty(file.Value.Trim('\0')));
            var moved = Files(To).Where(file => file.Value != "another" && !StorageFileNames.IsPartial(file.Key)).Select(file => file.Value).Order().ToList();
            Assert.Equal(Trip.Values.Order(), moved.Distinct());
            // What was renamed is there once; a copy that got its name right before it could be noted is made again beside it
            Assert.True(moved.Count == Trip.Count || !renames && moved.Count == Trip.Count + 1);
            Assert.Equal(merges ? "another" : "the first", File.ReadAllText(Path.Combine(To, "trip", "a.txt")));
            Assert.Equal(Trip.Count, done.Progress.Files.Count(file => file is { Done: true, Location: not null }));
            await again.DisposeAsync();
            _managers.Remove(again);
            if (!crash.IsOver)
            {
                return;
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Jobs_find_the_files_they_saved_in_the_other_location_and_removing_the_move_deletes_nothing(bool renames)
    {
        Put(From, Trip);
        var engine = new FakeEngine();
        var manager = await StartAsync(new StepStorage(From, null, renames), new StepStorage(To, null, renames), _store, engine);
        var within = await manager.AddAsync(new Uri("fake:1"), new Uri("location://from/trip/"), cancellationToken: Token);
        var above = await manager.AddAsync(new Uri("fake:2"), new Uri("location://from/"), cancellationToken: Token);
        await EventuallyAsync(() => engine.Jobs.Count == 2, "both run");
        Put(From, new() { ["stays.txt"] = "not moved" }, folder: "");
        await SaveAsync(engine, within, "deep/b.txt", "trip/deep/b.txt");
        await SaveAsync(engine, above, "a.txt", "trip/a.txt");
        await SaveAsync(engine, above, "stays.txt", "stays.txt");
        engine.Job(within.Id).Complete(seeding: true);
        engine.Job(above.Id).Complete();
        await EventuallyAsync(() => manager.Find(within.Id)!.State == JobState.Seeding && manager.Find(above.Id)!.State == JobState.Completed, "both are done");

        var move = await AddAsync(manager);
        Assert.Equal(JobState.Completed, (await DoneAsync(manager, move.Id)).State);

        Assert.Equal(["stays.txt"], Files(From).Keys);
        await EventuallyAsync(() => engine.Job(within.Id).Resumes == 1, "what shared the files goes on");
        Assert.Equal((1, JobState.Seeding), (engine.Job(within.Id).Pauses, manager.Find(within.Id)!.State));
        await EventuallyAsync(() => manager.Find(within.Id)!.Destination == new Uri("location://to/trip/"), "it saves where its folder is");
        Assert.Equal(new Uri("location://from/"), manager.Find(above.Id)!.Destination);
        await manager.RemoveAsync(move.Id, deleteData: true, Token);
        Assert.Equal(Trip.Count, Files(To).Count);

        // Moved on from there, by hand, and then deleted with their jobs
        await manager.MoveFilesAsync(new ItemMove("to", "trip/a.txt", "trip/a2.txt"), deleting: false, () =>
        {
            File.Move(Path.Combine(To, "trip", "a.txt"), Path.Combine(To, "trip", "a2.txt"));
            return Task.FromResult((true, "trip/a2.txt"));
        }, Token);
        await manager.RemoveAsync(above.Id, deleteData: true, Token);
        Assert.Equal(["trip/deep/b.txt", "trip/deep/c.txt"], Files(To).Keys.Order());
        Assert.Empty(Files(From));
        await manager.RemoveAsync(within.Id, deleteData: true, Token);
        Assert.Equal(["trip/deep/c.txt"], Files(To).Keys);
    }

    [Fact]
    public async Task What_another_job_still_uses_isnt_moved()
    {
        Put(From, Trip);
        var engine = new FakeEngine();
        var manager = await StartAsync(new StepStorage(From, null, renames: true), new StepStorage(To, null, renames: true), _store, engine);
        var other = await manager.AddAsync(new Uri("fake:1"), new Uri("location://from/trip/deep/"), cancellationToken: Token);
        await EventuallyAsync(() => engine.Jobs.Count == 1, "it runs");

        var move = await AddAsync(manager);
        var failed = await DoneAsync(manager, move.Id);

        Assert.Equal((JobState.Failed, MoveErrors.InUseKey, "fake:1"), (failed.State, failed.Error!.Key, failed.Error.Arguments["transfers"]));
        Assert.Equal((Trip.Count, 0), (Files(From).Count, Files(To).Count));
        engine.Job(other.Id).Complete();
        await EventuallyAsync(() => manager.Find(other.Id)!.State == JobState.Completed, "it's done");
        await manager.ResumeAsync(move.Id, Token);
        Assert.Equal(JobState.Completed, (await DoneAsync(manager, move.Id)).State);
        Assert.Equal((0, Trip.Count), (Files(From).Count, Files(To).Count));
    }

    [Theory]
    [InlineData(WriteMode.Overwrite, true)]
    [InlineData(WriteMode.KeepBoth, true)]
    [InlineData(WriteMode.Overwrite, false)]
    public async Task A_file_that_is_there_already_by_another_way_is_never_replaced_by_itself(WriteMode mode, bool renames)
    {
        Put(From, Trip);
        // The same folder in two locations, as over the network and on the disk
        var manager = await StartAsync(new StepStorage(From, null, renames), new StepStorage(From, null, renames), _store);

        var move = await AddAsync(manager, mode);

        Assert.Equal(JobState.Completed, (await DoneAsync(manager, move.Id)).State);
        Assert.Equal(Trip.ToDictionary(file => "trip/" + file.Key, file => file.Value), Files(From));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_to_do_with_a_file_that_is_there_holds_for_each_and_one_that_stays_keeps_its_folder(bool renames)
    {
        Put(From, Trip);
        Put(To, new() { ["deep/b.txt"] = "another" });
        var manager = await StartAsync(new StepStorage(From, null, renames), new StepStorage(To, null, renames), _store);

        var failing = await DoneAsync(manager, (await AddAsync(manager, WriteMode.Fail)).Id);
        Assert.Equal((JobState.Failed, TransferErrorKind.AlreadyExists), (failing.State, failing.Error!.Kind));
        Assert.StartsWith("b.txt: ", failing.Error.Message, StringComparison.Ordinal);
        Assert.Equal(new Dictionary<string, string> { ["trip/deep/b.txt"] = "the second" }, Files(From));
        Assert.Equal("another", File.ReadAllText(Path.Combine(To, "trip", "deep", "b.txt")));

        await manager.RemoveAsync(failing.Id, deleteData: true, Token);
        var replacing = await DoneAsync(manager, (await AddAsync(manager, WriteMode.Overwrite)).Id);
        Assert.Equal(JobState.Completed, replacing.State);
        Assert.Equal(Trip.ToDictionary(file => "trip/" + file.Key, file => file.Value), Files(To));
        Assert.False(Directory.Exists(Path.Combine(From, "trip")));
    }

    [Fact]
    public async Task An_original_that_changes_before_its_deleted_is_copied_again()
    {
        Put(From, Trip);
        var changes = 1;
        var store = new StepStore(_store, null)
        {
            // Once the copy is noted
            Setting = (key, value) =>
            {
                if (key == "naqel.saved" && value!.Contains("a.txt", StringComparison.Ordinal) && value.Contains("\"IsUnfinished\":false", StringComparison.Ordinal) && Interlocked.Decrement(ref changes) == 0)
                {
                    File.WriteAllText(Path.Combine(From, "trip", "a.txt"), "changed meanwhile");
                }
            }
        };
        var manager = await StartAsync(new StepStorage(From, null, renames: false), new StepStorage(To, null, renames: false), store);

        var move = await AddAsync(manager, WriteMode.Overwrite);

        Assert.Equal(JobState.Completed, (await DoneAsync(manager, move.Id)).State);
        Assert.True(changes <= 0);
        Assert.Equal("changed meanwhile", File.ReadAllText(Path.Combine(To, "trip", "a.txt")));
        Assert.Empty(Files(From));
    }

    [Fact]
    public async Task A_single_file_leaves_its_folder()
    {
        Put(From, new() { ["a.txt"] = "the first" });
        var manager = await StartAsync(new FileStorage(From), new FileStorage(To), _store);

        var job = await manager.AddAsync(new Uri("location://from/trip/a.txt"), new Uri("location://to/films/"), data: new Dictionary<string, string> { [JobData.Move] = "true" }, cancellationToken: Token);

        Assert.Equal(JobState.Completed, (await DoneAsync(manager, job.Id)).State);
        Assert.Equal(new Dictionary<string, string> { ["films/a.txt"] = "the first" }, Files(To));
        Assert.True(Directory.Exists(Path.Combine(From, "trip")));
        Assert.Empty(Files(From));
    }

    private static async Task SaveAsync(FakeEngine engine, JobInfo job, string path, string storagePath)
    {
        var files = await engine.Host!.OpenFilesAsync(engine.Job(job.Id).Request, Token);
        await files.AddAsync(new SavedFile(path, storagePath, null, 1), Token);
    }

    private static Task<JobInfo> AddAsync(JobManager manager, WriteMode mode = WriteMode.KeepBoth) =>
        manager.AddAsync(new Uri("location://from/trip/"), new Uri("location://to/trip/"), writeMode: mode, data: new Dictionary<string, string> { [JobData.Move] = "true" }, cancellationToken: Token);

    private static async Task<JobInfo> DoneAsync(JobManager manager, string jobId)
    {
        await EventuallyAsync(() => manager.Find(jobId)!.State is JobState.Completed or JobState.Failed, "the job ends");
        return manager.Find(jobId)!;
    }

    private static async Task EventuallyAsync(Func<bool> condition, string because)
    {
        for (var waited = 0; !condition(); waited += 5)
        {
            Assert.True(waited < 20_000, $"Not in time: {because}");
            await Task.Delay(5, Token);
        }
    }

    private void Clear()
    {
        _store = new MemoryJobStore();
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    private static void Put(string root, Dictionary<string, string> files, string folder = "trip")
    {
        foreach (var (path, content) in files)
        {
            var file = Path.Combine(root, folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }
    }

    private static Dictionary<string, string> Files(string root) => !Directory.Exists(root) ? []
        : Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(file => Path.GetRelativePath(root, file).Replace('\\', '/'), File.ReadAllText);

    private async Task<JobManager> StartAsync(IStorage from, IStorage to, IJobStore store, FakeEngine? engine = null)
    {
        var locations = new StorageLocations();
        locations.Add("from", from);
        locations.Add("to", to);
        var engineOptions = new NaqelEngineOptions { TransferOptions = new TransferOptions { Retry = new RetryPolicy { MaxRetries = 0 } } };
        engineOptions.SourceResolvers.Add(locations);
        engineOptions.TargetResolvers.Add(locations);
        var options = new JobManagerOptions { Store = store, Locations = locations };
        if (engine != null)
        {
            options.Engines.Add(engine);
        }
        options.Engines.Add(new NaqelEngine(engineOptions));
        var manager = new JobManager(options);
        _managers.Add(manager);
        await manager.StartAsync(Token);
        return manager;
    }

    // Ends everything at a step: that one isn't done, nor any after it, as when the computer goes off
    private sealed class Crash(int at)
    {
        private int _step;

        public bool IsOver => Volatile.Read(ref _step) >= at;

        public void Step()
        {
            if (Interlocked.Increment(ref _step) >= at)
            {
                throw new IOException("The computer is off");
            }
        }
    }

    private sealed class StepStore(MemoryJobStore store, Crash? crash) : IJobStore
    {
        public Action<string, string?>? Setting { get; init; }

        public Task<IReadOnlyList<StoredJob>> LoadAsync(CancellationToken cancellationToken) => store.LoadAsync(cancellationToken);

        public Task AddAsync(IReadOnlyCollection<StoredJob> jobs, CancellationToken cancellationToken) => Step(() => store.AddAsync(jobs, cancellationToken));

        public Task SaveAsync(IReadOnlyCollection<StoredJob> jobs, CancellationToken cancellationToken) => Step(() => store.SaveAsync(jobs, cancellationToken));

        public Task DeleteAsync(IReadOnlyCollection<string> jobIds, CancellationToken cancellationToken) => Step(() => store.DeleteAsync(jobIds, cancellationToken));

        public Task ClearEngineStateAsync(string jobId, CancellationToken cancellationToken) => Step(() => store.ClearEngineStateAsync(jobId, cancellationToken));

        public Task<string?> GetEngineStateAsync(string jobId, string key, CancellationToken cancellationToken) => store.GetEngineStateAsync(jobId, key, cancellationToken);

        public async Task SetEngineStateAsync(string jobId, string key, string? value, CancellationToken cancellationToken)
        {
            await Step(() => store.SetEngineStateAsync(jobId, key, value, cancellationToken));
            Setting?.Invoke(key, value);
        }

        private Task Step(Func<Task> action)
        {
            crash?.Step();
            return action();
        }
    }

    // Whose partial file stays where it was when the computer went off
    private sealed class CrashingTarget(ITransferTarget target, Crash crash) : ITransferTarget
    {
        public TargetCapabilities Capabilities => target.Capabilities;

        public async Task<ITargetSession> OpenAsync(TargetOpenRequest request, CancellationToken cancellationToken)
        {
            crash.Step();
            return new Session(await target.OpenAsync(request, cancellationToken), crash);
        }

        private sealed class Session(ITargetSession session, Crash crash) : ITargetSession, IVerifiableSession
        {
            public string? ResumeToken => session.ResumeToken;

            public string? Location => session.Location;

            public IReadOnlyDictionary<string, string> Metadata => session.Metadata;

            public Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken)
            {
                crash.Step();
                return session.WritePartAsync(range, content, cancellationToken);
            }

            public Task<Stream> OpenReadAsync(ByteRange range, CancellationToken cancellationToken) => ((IVerifiableSession)session).OpenReadAsync(range, cancellationToken);

            public Task CompleteAsync(CancellationToken cancellationToken)
            {
                crash.Step();
                return session.CompleteAsync(cancellationToken);
            }

            public Task AbortAsync(CancellationToken cancellationToken) => crash.IsOver ? Task.CompletedTask : session.AbortAsync(cancellationToken);

            public ValueTask DisposeAsync() => session.DisposeAsync();
        }
    }

    // A folder as a storage on a server, which renames from another there where it's to
    private sealed class StepStorage(string root, Crash? crash, bool renames) : IStorage, IStorageDelete, IStorageMove, IStorageFolders
    {
        private readonly FileStorage _files = new(root);

        public StorageCapabilities Capabilities => _files.Capabilities;

        public async IAsyncEnumerable<StorageItem> ListAsync(string path, bool recursive, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            crash?.Step();
            await foreach (var item in _files.ListAsync(path, recursive, cancellationToken))
            {
                yield return item;
            }
        }

        public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) => Step(() => _files.GetAsync(path, cancellationToken));

        public ITransferSource OpenRead(StorageItem item)
        {
            crash?.Step();
            return _files.OpenRead(item);
        }

        public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info)
        {
            crash?.Step();
            var target = _files.OpenWrite(path, mode, info);
            return crash == null ? target : new CrashingTarget(target, crash);
        }

        public Task DeleteAsync(StorageItem item, CancellationToken cancellationToken)
        {
            crash?.Step();
            return _files.DeleteAsync(item, cancellationToken);
        }

        public Task<StorageItem> MoveAsync(StorageItem item, string path, CancellationToken cancellationToken) => Step(() => _files.MoveAsync(item, path, cancellationToken));

        public Task<StorageItem?> TryMoveFromAsync(IStorage from, StorageItem item, string path, CancellationToken cancellationToken) =>
            Step(() => renames ? _files.TryMoveFromAsync(((StepStorage)from)._files, item, path, cancellationToken) : Task.FromResult<StorageItem?>(null));

        public Task<StorageItem> CreateFolderAsync(string path, CancellationToken cancellationToken) => Step(() => _files.CreateFolderAsync(path, cancellationToken));

        public Task<bool> DeleteEmptyFolderAsync(string path, CancellationToken cancellationToken) => Step(() => _files.DeleteEmptyFolderAsync(path, cancellationToken));

        private Task<T> Step<T>(Func<Task<T>> action)
        {
            crash?.Step();
            return action();
        }
    }
}
