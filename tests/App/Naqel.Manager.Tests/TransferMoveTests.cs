using System.Runtime.CompilerServices;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager.Tests;

/// <summary>
/// Transfers that move files between locations: that no file is ever missing from both places, wherever they're stopped, and that
/// the other transfers find their files where they went.
/// </summary>
public sealed class TransferMoveTests : IAsyncDisposable
{
    private static readonly Dictionary<string, string> Trip = new() { ["a.txt"] = "the first", ["deep/b.txt"] = "the second", ["deep/c.txt"] = "the third" };

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelMoveTests", Guid.NewGuid().ToString("N"));
    private readonly List<TransferManager> _managers = [];
    private MemoryTransferStore _store = new();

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
            TransferInfo? transfer = null;
            try
            {
                transfer = await AddAsync(stopped);
                await EventuallyAsync(() => crash.IsOver || stopped.Find(transfer.Id)!.State is TransferStatus.Completed or TransferStatus.Failed, "the transfer ends, or the crash does");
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
            if (transfer == null || (await _store.LoadAsync(Token)).Count == 0)
            {
                continue;
            }

            var again = await StartAsync(new StepStorage(From, null, renames), new StepStorage(To, null, renames), _store);
            var done = await DoneAsync(again, transfer.Id);
            Assert.True(done.State == TransferStatus.Completed, $"After stopping at step {step}: {done.Error?.Message}");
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
    public async Task Transfers_find_the_files_they_saved_in_the_other_location_and_removing_the_move_deletes_nothing(bool renames)
    {
        Put(From, Trip);
        var engine = new FakeEngine();
        var manager = await StartAsync(new StepStorage(From, null, renames), new StepStorage(To, null, renames), _store, engine);
        var within = await manager.AddAsync(new Uri("fake:1"), new Uri("location://from/trip/"), cancellationToken: Token);
        var above = await manager.AddAsync(new Uri("fake:2"), new Uri("location://from/"), cancellationToken: Token);
        await EventuallyAsync(() => engine.Transfers.Count == 2, "both run");
        Put(From, new() { ["stays.txt"] = "not moved" }, folder: "");
        await SaveAsync(engine, within, "deep/b.txt", "trip/deep/b.txt");
        await SaveAsync(engine, above, "a.txt", "trip/a.txt");
        await SaveAsync(engine, above, "stays.txt", "stays.txt");
        engine.Transfer(within.Id).Complete(seeding: true);
        engine.Transfer(above.Id).Complete();
        await EventuallyAsync(() => manager.Find(within.Id)!.State == TransferStatus.Seeding && manager.Find(above.Id)!.State == TransferStatus.Completed, "both are done");

        var move = await AddAsync(manager);
        Assert.Equal(TransferStatus.Completed, (await DoneAsync(manager, move.Id)).State);

        Assert.Equal(["stays.txt"], Files(From).Keys);
        await EventuallyAsync(() => engine.Transfer(within.Id).Resumes == 1, "what shared the files goes on");
        Assert.Equal((1, TransferStatus.Seeding), (engine.Transfer(within.Id).Pauses, manager.Find(within.Id)!.State));
        await EventuallyAsync(() => manager.Find(within.Id)!.Destination == new Uri("location://to/trip/"), "it saves where its folder is");
        Assert.Equal(new Uri("location://from/"), manager.Find(above.Id)!.Destination);
        await manager.RemoveAsync(move.Id, deleteData: true, Token);
        Assert.Equal(Trip.Count, Files(To).Count);

        // Moved on from there, by hand, and then deleted with their transfers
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
    public async Task What_another_transfer_still_uses_isnt_moved()
    {
        Put(From, Trip);
        var engine = new FakeEngine();
        var manager = await StartAsync(new StepStorage(From, null, renames: true), new StepStorage(To, null, renames: true), _store, engine);
        var other = await manager.AddAsync(new Uri("fake:1"), new Uri("location://from/trip/deep/"), cancellationToken: Token);
        await EventuallyAsync(() => engine.Transfers.Count == 1, "it runs");

        var move = await AddAsync(manager);
        var failed = await DoneAsync(manager, move.Id);

        Assert.Equal((TransferStatus.Failed, MoveErrors.InUseKey, "fake:1"), (failed.State, failed.Error!.Key, failed.Error.Arguments["transfers"]));
        Assert.Equal((Trip.Count, 0), (Files(From).Count, Files(To).Count));
        engine.Transfer(other.Id).Complete();
        await EventuallyAsync(() => manager.Find(other.Id)!.State == TransferStatus.Completed, "it's done");
        await manager.ResumeAsync(move.Id, Token);
        Assert.Equal(TransferStatus.Completed, (await DoneAsync(manager, move.Id)).State);
        Assert.Equal((0, Trip.Count), (Files(From).Count, Files(To).Count));
    }

    [Theory]
    [InlineData(TransferWriteMode.Overwrite, true)]
    [InlineData(TransferWriteMode.KeepBoth, true)]
    [InlineData(TransferWriteMode.Overwrite, false)]
    public async Task A_file_that_is_there_already_by_another_way_is_never_replaced_by_itself(TransferWriteMode mode, bool renames)
    {
        Put(From, Trip);
        // The same folder in two locations, as over the network and on the disk
        var manager = await StartAsync(new StepStorage(From, null, renames), new StepStorage(From, null, renames), _store);

        var move = await AddAsync(manager, mode);

        Assert.Equal(TransferStatus.Completed, (await DoneAsync(manager, move.Id)).State);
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

        var failing = await DoneAsync(manager, (await AddAsync(manager, TransferWriteMode.Fail)).Id);
        Assert.Equal((TransferStatus.Failed, TransferErrorKind.AlreadyExists), (failing.State, failing.Error!.Kind));
        Assert.StartsWith("b.txt: ", failing.Error.Message, StringComparison.Ordinal);
        Assert.Equal(new Dictionary<string, string> { ["trip/deep/b.txt"] = "the second" }, Files(From));
        Assert.Equal("another", File.ReadAllText(Path.Combine(To, "trip", "deep", "b.txt")));

        await manager.RemoveAsync(failing.Id, deleteData: true, Token);
        var replacing = await DoneAsync(manager, (await AddAsync(manager, TransferWriteMode.Overwrite)).Id);
        Assert.Equal(TransferStatus.Completed, replacing.State);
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

        var move = await AddAsync(manager, TransferWriteMode.Overwrite);

        Assert.Equal(TransferStatus.Completed, (await DoneAsync(manager, move.Id)).State);
        Assert.True(changes <= 0);
        Assert.Equal("changed meanwhile", File.ReadAllText(Path.Combine(To, "trip", "a.txt")));
        Assert.Empty(Files(From));
    }

    [Theory]
    [InlineData(TransferWriteMode.Skip, true)]
    [InlineData(TransferWriteMode.Skip, false)]
    [InlineData(TransferWriteMode.SkipUnchanged, true)]
    [InlineData(TransferWriteMode.SkipUnchanged, false)]
    public async Task An_original_whose_copy_is_skipped_stays(TransferWriteMode mode, bool renames)
    {
        Put(From, Trip);
        Put(To, new() { ["deep/b.txt"] = Trip["deep/b.txt"] });
        File.SetLastWriteTimeUtc(Path.Combine(To, "trip", "deep", "b.txt"), File.GetLastWriteTimeUtc(Path.Combine(From, "trip", "deep", "b.txt")));
        var manager = await StartAsync(new StepStorage(From, null, renames), new StepStorage(To, null, renames), _store);

        var move = await DoneAsync(manager, (await AddAsync(manager, mode)).Id);

        Assert.Equal(TransferStatus.Completed, move.State);
        Assert.Equal(["b.txt"], move.Progress.Files.Where(file => file.Skipped).Select(file => file.Name));
        Assert.Equal(new Dictionary<string, string> { ["trip/deep/b.txt"] = Trip["deep/b.txt"] }, Files(From));
        Assert.Equal(Trip.ToDictionary(file => "trip/" + file.Key, file => file.Value), Files(To));
        await manager.RemoveAsync(move.Id, deleteData: true, Token);
        Assert.True(File.Exists(Path.Combine(To, "trip", "deep", "b.txt")));
    }

    [Fact]
    public async Task A_single_file_leaves_its_folder()
    {
        Put(From, new() { ["a.txt"] = "the first" });
        var manager = await StartAsync(new FileStorage(From), new FileStorage(To), _store);

        var transfer = await manager.AddAsync(new Uri("location://from/trip/a.txt"), new Uri("location://to/films/"), with: transfer => transfer with { Move = true }, cancellationToken: Token);

        Assert.Equal(TransferStatus.Completed, (await DoneAsync(manager, transfer.Id)).State);
        Assert.Equal(new Dictionary<string, string> { ["films/a.txt"] = "the first" }, Files(To));
        Assert.True(Directory.Exists(Path.Combine(From, "trip")));
        Assert.Empty(Files(From));
    }

    private static async Task SaveAsync(FakeEngine engine, TransferInfo transfer, string path, string storagePath)
    {
        var files = await engine.Host!.OpenFilesAsync(engine.Transfer(transfer.Id).Request, Token);
        await files.AddAsync(new SavedFile(path, storagePath, null, 1), Token);
    }

    private static Task<TransferInfo> AddAsync(TransferManager manager, TransferWriteMode mode = TransferWriteMode.KeepBoth) =>
        manager.AddAsync(new Uri("location://from/trip/"), new Uri("location://to/trip/"), writeMode: mode, with: transfer => transfer with { Move = true }, cancellationToken: Token);

    private static async Task<TransferInfo> DoneAsync(TransferManager manager, string transferId)
    {
        await EventuallyAsync(() => manager.Find(transferId)!.State is TransferStatus.Completed or TransferStatus.Failed, "the transfer ends");
        return manager.Find(transferId)!;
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
        _store = new MemoryTransferStore();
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

    private async Task<TransferManager> StartAsync(IStorage from, IStorage to, ITransferStore store, FakeEngine? engine = null)
    {
        var locations = new StorageLocations();
        locations.Add("from", from);
        locations.Add("to", to);
        var engineOptions = new NaqelEngineOptions { TransferOptions = new TransferOptions { Retry = new RetryPolicy { MaxRetries = 0 } } };
        engineOptions.SourceResolvers.Add(locations);
        engineOptions.TargetResolvers.Add(locations);
        var options = new TransferManagerOptions { Store = store, Locations = locations };
        if (engine != null)
        {
            options.Engines.Add(engine);
        }
        options.Engines.Add(new NaqelEngine(engineOptions));
        var manager = new TransferManager(options);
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

    private sealed class StepStore(MemoryTransferStore store, Crash? crash) : ITransferStore
    {
        public Action<string, string?>? Setting { get; init; }

        public Task<IReadOnlyList<StoredTransfer>> LoadAsync(CancellationToken cancellationToken) => store.LoadAsync(cancellationToken);

        public Task AddAsync(IReadOnlyCollection<StoredTransfer> transfers, CancellationToken cancellationToken) => Step(() => store.AddAsync(transfers, cancellationToken));

        public Task SaveAsync(IReadOnlyCollection<StoredTransfer> transfers, CancellationToken cancellationToken) => Step(() => store.SaveAsync(transfers, cancellationToken));

        public Task DeleteAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken) => Step(() => store.DeleteAsync(transferIds, cancellationToken));

        public Task ClearEngineStateAsync(string transferId, CancellationToken cancellationToken) => Step(() => store.ClearEngineStateAsync(transferId, cancellationToken));

        public Task<string?> GetEngineStateAsync(string transferId, string key, CancellationToken cancellationToken) => store.GetEngineStateAsync(transferId, key, cancellationToken);

        public async Task SetEngineStateAsync(string transferId, string key, string? value, CancellationToken cancellationToken)
        {
            await Step(() => store.SetEngineStateAsync(transferId, key, value, cancellationToken));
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
