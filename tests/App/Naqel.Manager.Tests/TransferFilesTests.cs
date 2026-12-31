using System.Collections.Concurrent;
using System.Security.Cryptography;
using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager.Tests;

/// <summary>
/// What an engine works in and saves through <see cref="ITransferFiles"/>, and what the manager does with it: it keeps it, deletes
/// it with the transfer, follows the user's moves, and clears the work folders, with the engine or without.
/// </summary>
public sealed class TransferFilesTests : IAsyncDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "naqel-transfer-files-" + Guid.NewGuid().ToString("N"));
    private readonly MemoryTransferStore _store = new();
    private readonly FakeEngine _engine = new();
    private readonly StorageLocations _locations = new();
    private readonly List<TransferManager> _managers = [];
    private readonly RemoteStorage _server;

    public TransferFilesTests()
    {
        Directory.CreateDirectory(_temp);
        _locations.Add("folder", new FileStorage(Path.Combine(_temp, "folder")));
        _locations.Add("cloud", new CloudStorage(new FileStorage(Path.Combine(_temp, "cloud"))));
        _locations.Add("server", _server = new RemoteStorage(Path.Combine(_temp, "server")));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Work => Path.Combine(_temp, "work");

    public async ValueTask DisposeAsync()
    {
        foreach (var manager in _managers)
        {
            await manager.DisposeAsync();
        }
        Directory.Delete(_temp, recursive: true);
    }

    // A manager of the same transfers, as after a restart once the one before is disposed
    private async Task<TransferManager> StartAsync(params ITransferEngine[] engines)
    {
        var options = new TransferManagerOptions { Store = _store, Locations = _locations, WorkFolder = Work, MaxActiveTransfers = 10, Placement = new Films() };
        foreach (var engine in engines)
        {
            options.Engines.Add(engine);
        }
        var manager = new TransferManager(options);
        _managers.Add(manager);
        await manager.StartAsync(Token);
        return manager;
    }

    private static async Task StateAsync(TransferManager manager, string transferId, TransferStatus state)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (manager.Find(transferId)?.State != state)
        {
            await Task.Delay(5, timeout.Token);
        }
    }

    private static Task<TransferInfo> AddAsync(TransferManager manager, string destination, TransferWriteMode mode = TransferWriteMode.KeepBoth) =>
        manager.AddAsync(new Uri("fake://host/1"), new Uri(destination), writeMode: mode, cancellationToken: Token);

    private Task<ITransferFiles> OpenAsync(TransferInfo transfer) => _engine.Host!.OpenFilesAsync(_engine.Transfer(transfer.Id).Request, Token);

    // A file as an engine makes one, in the transfer's folder
    private static string Make(ITransferFiles files, string name, string content = "content")
    {
        files.ReserveAsync(content.Length, Token).GetAwaiter().GetResult().Dispose();
        var path = Path.Combine(files.WorkFolder, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static async Task<SavedFile> SaveAsync(ITransferFiles files, string path, string? tag = null) =>
        await files.SaveAsync(Make(files, Path.GetFileName(path)), path, tag, null, Token);

    // Hears of progress at once, unlike Progress<T>
    private sealed class Heard(ConcurrentQueue<TransferProgress> progress) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => progress.Enqueue(value);
    }

    // All there is in a location, by its paths there
    private string[] In(string location)
    {
        var root = Path.Combine(_temp, location);
        return Directory.Exists(root)
            ? [.. Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')).Order(StringComparer.Ordinal)]
            : [];
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("cloud")]
    public async Task A_file_thats_there_is_left_and_not_the_transfers_where_its_to_skip_it(string location)
    {
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, $"location://{location}/", TransferWriteMode.Skip);
        var files = await OpenAsync(transfer);
        Directory.CreateDirectory(Path.Combine(_temp, location));
        File.WriteAllText(Path.Combine(_temp, location, "a.mp4"), "another's");

        var left = await SaveAsync(files, "a.mp4", "tag");
        var saved = await SaveAsync(files, "b.mp4");

        Assert.Equal((true, null, "tag"), (left.Skipped, left.StoragePath, left.Tag));
        Assert.Equal((false, "b.mp4"), (saved.Skipped, saved.StoragePath));
        Assert.False(File.Exists(Path.Combine(files.WorkFolder, "a.mp4")));
        Assert.Equal([left, saved], await files.GetSavedAsync(Token));
        await manager.RemoveAsync(transfer.Id, deleteData: true, Token);
        Assert.Equal(["a.mp4"], In(location));
        Assert.Equal("another's", File.ReadAllText(Path.Combine(_temp, location, "a.mp4")));
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("cloud")]
    public async Task A_whole_file_goes_from_the_transfers_folder_where_the_transfer_goes_and_is_kept_as_saved(string location)
    {
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, $"location://{location}/films/");
        var files = await OpenAsync(transfer);
        Directory.CreateDirectory(Path.Combine(_temp, location, "films", "list"));
        File.WriteAllText(Path.Combine(_temp, location, "films", "list", "a.mp4"), "another's");

        var first = await SaveAsync(files, "list/a.mp4", "the first");
        await files.AddAsync(new SavedFile("list/b.mp4", "films/list/b.mp4", "shown", 5), Token);

        Assert.Equal(Path.Combine(Work, transfer.Id), files.WorkFolder);
        Assert.Empty(Directory.GetFiles(files.WorkFolder));
        // Its name was taken, so it got another, as every transfer does that keeps both
        Assert.Equal(("list/a.mp4", "films/list/a (1).mp4", 7, "the first"), (first.Path, first.StoragePath, first.Length, first.Tag));
        Assert.EndsWith("a (1).mp4", first.Location, StringComparison.Ordinal);
        Assert.Equal("content", File.ReadAllText(Path.Combine(_temp, location, "films", "list", "a (1).mp4")));
        Assert.Equal(["films/list/a (1).mp4", "films/list/b.mp4"], (await files.GetSavedAsync(Token)).Select(file => file.StoragePath));
        // Asked for again, as after a restart, they're the same
        Assert.Equal(await files.GetSavedAsync(Token), await (await OpenAsync(transfer)).GetSavedAsync(Token));
    }

    [Fact]
    public async Task A_whole_file_is_uploaded_to_a_link_too()
    {
        var links = new UploadLinks();
        _engine.Needs = StorageNeeds.LocalFolder;
        var files = await OpenAsync(await AddAsync(await StartAsync(_engine, new NaqelEngine(new NaqelEngineOptions { TargetResolvers = { links } })), "https://example.test/clip.mp4"));
        var file = Make(files, "made.mp4", "uploaded");

        var saved = await files.SaveAsync(file, "clip.mp4", "the first", null, Token);

        Assert.Equal("uploaded"u8.ToArray(), Assert.Single(links.Uploads).Value.Session.Data);
        Assert.Equal(("clip.mp4", null, 8, "the first"), (saved.Path, saved.StoragePath, saved.Length, saved.Tag));
        Assert.Equal([saved], await files.GetSavedAsync(Token));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task A_file_that_was_on_its_way_goes_on_after_a_restart_within_the_transfers_limits_as_they_change()
    {
        const int Slow = 1024 * 1024;
        var content = RandomNumberGenerator.GetBytes(20 * Slow);
        var asked = new ConcurrentQueue<string>();
        _server.Asked = (what, path) =>
        {
            if (what == "create")
            {
                asked.Enqueue(path);
            }
        };
        string id, file;
        long before;
        await using (var manager = await StartAsync(_engine))
        {
            id = (await AddAsync(manager, "location://server/films/")).Id;
            await manager.SetTransferLimitsAsync(id, new TransferLimits { MaxBytesPerSecond = Slow }, Token);
            var files = await OpenAsync(manager.Find(id)!);
            file = Make(files, "a.mp4");
            await File.WriteAllBytesAsync(file, content, Token);
            using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var heard = new ConcurrentQueue<TransferProgress>();
            var saving = files.SaveAsync(file, "a.mp4", null, new Heard(heard), stopping.Token);
            await Eventually(() => heard.Any(progress => progress.Transferred > Slow));
            await stopping.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => saving);
            before = heard.Max(progress => progress.Transferred);
            Assert.InRange(before, Slow, content.Length - 1);
            Assert.Empty(await files.GetSavedAsync(Token));
        }

        await using (var manager = await StartAsync(_engine))
        {
            var files = await OpenAsync(manager.Find(id)!);
            var heard = new ConcurrentQueue<TransferProgress>();
            var saving = files.SaveAsync(file, "a.mp4", null, new Heard(heard), Token);
            await Eventually(() => heard.Any(progress => progress.Transferred > before));
            // It would take many seconds more
            Assert.False(saving.IsCompleted);
            await manager.SetTransferLimitsAsync(id, TransferLimits.None, Token);
            var saved = await saving.WaitAsync(TimeSpan.FromSeconds(8), Token);

            Assert.True(heard.Where(progress => progress.Transferred > 0).Min(progress => progress.Transferred) >= Slow, "it began again");
            Assert.Equal(["films/a.mp4", Assert.Single(asked.Distinct(), path => path != "films/a.mp4")], asked);
            Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(_temp, "server", saved.StoragePath!), Token));
            Assert.False(File.Exists(file));
            Assert.Equal(["films", "films/a.mp4"], In("server"));
        }
    }

    [Fact]
    public async Task A_file_on_its_way_when_its_transfer_is_removed_leaves_nothing_where_it_goes()
    {
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, "location://server/films/");
        var files = await OpenAsync(transfer);
        _server.Asked = (what, _) =>
        {
            if (what == "complete")
            {
                throw new TransferException("The server is busy", TransferErrorKind.Unauthorized);
            }
        };
        await Assert.ThrowsAnyAsync<TransferException>(() => SaveAsync(files, "a.mp4"));
        Assert.Equal(2, In("server").Length);

        await manager.RemoveAsync(transfer.Id, deleteData: false, Token);

        Assert.DoesNotContain(In("server"), path => path != "films");
    }

    [Fact]
    public async Task A_file_another_transfer_writes_is_waited_for_by_one_that_replaces_it()
    {
        var manager = await StartAsync(_engine);
        var first = await AddAsync(manager, "location://server/", TransferWriteMode.Overwrite);
        var second = await AddAsync(manager, "location://server/", TransferWriteMode.Overwrite);
        var (writes, waits) = (await OpenAsync(first), await OpenAsync(second));
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.Asked = (what, _) =>
        {
            if (what == "complete" && writing.TrySetResult())
            {
                held.Task.Wait(Token);
            }
        };
        var saving = Task.Run(() => writes.SaveAsync(Make(writes, "a.mp4", "the first"), "a.mp4", null, null, Token), Token);
        await writing.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);

        var refused = await Assert.ThrowsAnyAsync<TransferException>(() => waits.SaveAsync(Make(waits, "a.mp4", "the second"), "a.mp4", null, null, Token));
        var starts = _engine.Transfer(second.Id).Resumes;
        _engine.Transfer(second.Id).Report(new TransferSnapshot { State = TransferStatus.Failed, Error = TransferError.From(refused) });
        await StateAsync(manager, second.Id, TransferStatus.Queued);
        Assert.Equal((FileInUse.Key, null), (manager.Find(second.Id)!.Error!.Key, manager.Find(second.Id)!.WaitsUntil));

        held.SetResult();
        await saving;
        await Eventually(() => _engine.Transfer(second.Id).Resumes > starts);
        await waits.SaveAsync(Path.Combine(waits.WorkFolder, "a.mp4"), "a.mp4", null, null, Token);
        Assert.Equal("the second", File.ReadAllText(Path.Combine(_temp, "server", "a.mp4")));
        Assert.Equal(["a.mp4"], In("server"));
    }

    private static async Task Eventually(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (!condition())
        {
            await Task.Delay(5, timeout.Token);
        }
    }

    [Fact]
    public async Task A_file_copied_into_a_storage_is_read_back_and_compared_when_the_user_wants_that()
    {
        ReadBackTarget? target = null;
        var root = Path.Combine(_temp, "checked");
        _locations.Add("checked", new CloudStorage(new FileStorage(root))
        {
            Wrap = written => target = new ReadBackTarget(written, _ =>
            {
                File.WriteAllText(Assert.Single(Directory.GetFiles(root), file => !file.EndsWith("a.mp4", StringComparison.Ordinal)), "spoiled");
                return null;
            })
        });
        var manager = await StartAsync(_engine);
        var files = await OpenAsync(await AddAsync(manager, "location://checked/"));
        await SaveAsync(files, "a.mp4");
        Assert.Equal(0, target!.Reads);

        manager.CheckSavedFiles = true;
        var differs = await Assert.ThrowsAsync<TransferFailedException>(() => SaveAsync(files, "b.mp4"));

        Assert.Equal(TransferErrorKind.Integrity, differs.Error.Kind);
        Assert.Equal(["a.mp4"], In("checked"));
        Assert.Equal(["a.mp4"], (await files.GetSavedAsync(Token)).Select(file => file.Path));
        // It's there to be saved again
        Assert.Equal(["b.mp4"], Directory.GetFiles(files.WorkFolder).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("cloud")]
    public async Task A_file_thats_there_is_kept_or_replaced_as_the_transfer_says(string location)
    {
        var manager = await StartAsync(_engine);
        Directory.CreateDirectory(Path.Combine(_temp, location));
        File.WriteAllText(Path.Combine(_temp, location, "a.mp4"), "another's");
        var refusing = await OpenAsync(await AddAsync(manager, $"location://{location}/", TransferWriteMode.Fail));
        var replacing = await OpenAsync(await AddAsync(manager, $"location://{location}/", TransferWriteMode.Overwrite));

        var why = await Assert.ThrowsAnyAsync<TransferException>(() => SaveAsync(refusing, "a.mp4"));

        Assert.Equal(TransferErrorKind.AlreadyExists, why.Kind);
        Assert.Equal("another's", File.ReadAllText(Path.Combine(_temp, location, "a.mp4")));
        // It's there to be saved again, and nothing says it was
        Assert.True(File.Exists(Path.Combine(refusing.WorkFolder, "a.mp4")));
        Assert.Empty(await refusing.GetSavedAsync(Token));
        Assert.Equal("a.mp4", (await SaveAsync(replacing, "a.mp4")).StoragePath);
        Assert.Equal(["a.mp4"], In(location));
        Assert.Equal("content", File.ReadAllText(Path.Combine(_temp, location, "a.mp4")));
    }

    [Fact]
    public async Task The_destination_names_the_file_unless_its_a_folder()
    {
        var manager = await StartAsync(_engine);
        Directory.CreateDirectory(Path.Combine(_temp, "folder", "films", "there"));
        async Task<(string? Name, string? Saved)> NameAsync(string destination)
        {
            var files = await OpenAsync(await AddAsync(manager, destination));
            return (files.FileName, (await SaveAsync(files, files.FileName ?? "a.mp4")).StoragePath);
        }

        Assert.Equal((null, "a.mp4"), await NameAsync("location://folder/"));
        Assert.Equal((null, "films/a.mp4"), await NameAsync("location://folder/films/"));
        Assert.Equal(("clip.mp4", "films/clip.mp4"), await NameAsync("location://folder/films/clip.mp4"));
        Assert.Equal(("one.mp4", "one.mp4"), await NameAsync("location://folder/one.mp4"));
        Assert.Equal((null, "films/there/a.mp4"), await NameAsync("location://folder/films/there"));
        // A folder of this computer, in no location
        Assert.Equal("two.mp4", (await NameAsync(new Uri(Path.Combine(_temp, "folder", "two.mp4")).AbsoluteUri)).Name);
        Assert.True(File.Exists(Path.Combine(_temp, "folder", "two.mp4")));
    }

    [Theory]
    [InlineData("folder", false)]
    [InlineData("cloud", false)]
    [InlineData("cloud", true)]
    public async Task What_a_transfer_saved_is_deleted_with_it_and_the_folders_made_for_it_also_when_its_engine_is_gone(string location, bool engineGone)
    {
        var manager = await StartAsync(_engine);
        Directory.CreateDirectory(Path.Combine(_temp, location, "films"));
        File.WriteAllText(Path.Combine(_temp, location, "films", "another.mp4"), "another's");
        var transfer = await AddAsync(manager, $"location://{location}/films/");
        var files = await OpenAsync(transfer);
        foreach (var path in new[] { "list/a.mp4", "list/more/b.mp4", "c.mp4", "list/gone.mp4" })
        {
            await SaveAsync(files, path);
        }
        // The user deleted one of them
        File.Delete(Path.Combine(_temp, location, "films", "list", "gone.mp4"));
        _engine.Transfer(transfer.Id).Complete();
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);
        await manager.DisposeAsync();
        manager = await StartAsync(engineGone ? new FakeEngine("other") : _engine);
        Assert.Contains("films/list/more/b.mp4", In(location));

        await manager.RemoveAsync(transfer.Id, deleteData: true, Token);

        Assert.Equal(["films", "films/another.mp4"], In(location));
        Assert.Empty(manager.Transfers);
    }

    [Fact]
    public async Task What_a_transfer_saved_stays_when_only_the_transfer_is_removed()
    {
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, "location://cloud/films/");
        await SaveAsync(await OpenAsync(transfer), "a.mp4");

        await manager.RemoveAsync(transfer.Id, cancellationToken: Token);

        Assert.Equal(["films", "films/a.mp4"], In("cloud"));
    }

    [Fact]
    public async Task A_running_transfer_whose_files_cant_be_deleted_failed_and_can_be_removed_again()
    {
        var storage = new StubbornStorage(new FileStorage(Path.Combine(_temp, "stubborn")));
        _locations.Add("stubborn", storage);
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, "location://stubborn/");
        _engine.Transfer(transfer.Id).Transfer(1);
        await StateAsync(manager, transfer.Id, TransferStatus.Transferring);
        await SaveAsync(await OpenAsync(transfer), "a.mp4");
        storage.Refuses = true;

        await Assert.ThrowsAsync<TransferException>(() => manager.RemoveAsync(transfer.Id, deleteData: true, Token));

        // Its engine stopped it, so it doesn't say it transfers
        Assert.Equal((TransferStatus.Failed, "It's read-only"), (manager.Find(transfer.Id)!.State, manager.Find(transfer.Id)!.Error!.Message));
        storage.Refuses = false;
        await manager.RemoveAsync(transfer.Id, deleteData: true, Token);
        Assert.Empty(In("stubborn"));
        Assert.Empty(manager.Transfers);
    }

    [Fact]
    public async Task What_a_transfer_saved_is_found_where_the_user_moved_it()
    {
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, "location://folder/films/");
        var files = await OpenAsync(transfer);
        await SaveAsync(files, "a.mp4");
        await SaveAsync(files, "list/b.mp4");
        var move = new ItemMove("folder", "films/list", "elsewhere/list");
        Task<string> MoveAsync(bool deleting = false) => manager.MoveFilesAsync(move, deleting, () =>
        {
            Directory.CreateDirectory(Path.Combine(_temp, "folder", "elsewhere"));
            Directory.Move(Path.Combine(_temp, "folder", "films", "list"), Path.Combine(_temp, "folder", "elsewhere", "list"));
            return Task.FromResult(("moved", "elsewhere/list"));
        }, Token);
        // Not while the transfer runs, which the engine needn't say
        await Assert.ThrowsAsync<FilesInUseException>(() => MoveAsync());
        _engine.Transfer(transfer.Id).Complete();
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);

        await MoveAsync();

        Assert.Equal(["films/a.mp4", "elsewhere/list/b.mp4"], (await files.GetSavedAsync(Token)).Select(file => file.StoragePath));
        Assert.Equal(Path.Combine(_temp, "folder", "elsewhere", "list", "b.mp4"), (await files.GetSavedAsync(Token))[1].Location);
        await manager.RemoveAsync(transfer.Id, deleteData: true, Token);
        Assert.DoesNotContain(In("folder"), path => path.EndsWith(".mp4", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_transfers_work_folder_goes_once_its_complete_removed_or_another_resolvers()
    {
        var other = new FakeEngine("other");
        var manager = await StartAsync(_engine, other);
        async Task<(TransferInfo Transfer, string Folder)> WorkingAsync()
        {
            var transfer = await AddAsync(manager, "location://folder/");
            var files = await OpenAsync(transfer);
            Make(files, "a.part");
            return (transfer, files.WorkFolder);
        }
        var (completed, ofCompleted) = await WorkingAsync();
        var (removed, ofRemoved) = await WorkingAsync();
        var (changed, ofChanged) = await WorkingAsync();
        var (_, ofRunning) = await WorkingAsync();

        _engine.Transfer(completed.Id).Complete();
        await StateAsync(manager, completed.Id, TransferStatus.Completed);
        await manager.RemoveAsync(removed.Id, cancellationToken: Token);
        _engine.Transfer(changed.Id).Fail();
        await StateAsync(manager, changed.Id, TransferStatus.Failed);
        Assert.True(File.Exists(Path.Combine(ofChanged, "a.part")));
        await manager.SetResolverAsync(changed.Id, "other", Token);

        Assert.Equal([false, false, false, true], new[] { ofCompleted, ofRemoved, ofChanged, ofRunning }.Select(Directory.Exists));
    }

    [Fact]
    public async Task Work_folders_of_transfers_that_arent_there_anymore_are_deleted_at_the_start()
    {
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, "location://folder/");
        Make(await OpenAsync(transfer), "a.part");
        await manager.DisposeAsync();
        var left = Path.Combine(Work, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(left);
        File.WriteAllText(Path.Combine(left, "b.part"), "left by a crash");
        // Nothing a transfer was given, so it isn't Naqel's to delete
        Directory.CreateDirectory(Path.Combine(Work, "photos"));

        await StartAsync(_engine);

        Assert.Equal([transfer.Id, "photos"], Directory.GetDirectories(Work).Select(Path.GetFileName).OrderBy(name => name == "photos"));
        Assert.True(File.Exists(Path.Combine(Work, transfer.Id, "a.part")));
    }

    // Writes to a file of the transfer's where it goes, and flushes it
    private static async Task WriteAsync(ITransferFiles files, SavedFile file, string content, long position = 0)
    {
        await using var open = await files.OpenAsync(file, write: true, Token);
        await open.WriteAsync(position, System.Text.Encoding.ASCII.GetBytes(content), Token);
        await open.FlushAsync(Token);
    }

    private static async Task<string> ReadAsync(IStorageFile open)
    {
        await using (open)
        {
            var buffer = new byte[100];
            return System.Text.Encoding.ASCII.GetString(buffer, 0, await open.ReadAsync(0, buffer, Token));
        }
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("server")]
    public async Task An_unfinished_file_is_written_anywhere_where_the_transfer_goes_and_gets_its_name_once_its_whole(string location)
    {
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, $"location://{location}/films/");
        var files = await OpenAsync(transfer);

        var made = await files.CreateAsync("list/a.mp4", "the first", Token);

        Assert.Equal(("list/a.mp4", "the first", null, null), (made.Path, made.Tag, made.Location, made.Length));
        Assert.True(StorageFileNames.IsPartial(made.StoragePath!));
        Assert.Equal(["films", "films/list", made.StoragePath], In(location));
        Assert.Equal([made], await files.GetUnfinishedAsync(Token));
        Assert.Empty(await files.GetSavedAsync(Token));
        await WriteAsync(files, made, "tent", position: 3);
        // After a restart, it goes on where it was
        await manager.DisposeAsync();
        manager = await StartAsync(_engine);
        files = await OpenAsync(manager.Find(transfer.Id)!);
        made = Assert.Single(await files.GetUnfinishedAsync(Token));
        await WriteAsync(files, made, "con");
        Assert.Equal("content", await ReadAsync(await files.OpenAsync(made, write: false, Token)));
        Assert.Equal("content", await ReadAsync(await files.OpenReadBackAsync(made, Token)));
        // Its name was taken meanwhile
        File.WriteAllText(Path.Combine(_temp, location, "films", "list", "a.mp4"), "another's");

        var saved = await files.CompleteAsync(made, 7, Token);

        Assert.Equal(("list/a.mp4", "films/list/a (1).mp4", 7, "the first"), (saved.Path, saved.StoragePath, saved.Length, saved.Tag));
        Assert.EndsWith("a (1).mp4", saved.Location, StringComparison.Ordinal);
        Assert.Equal(["films", "films/list", "films/list/a (1).mp4", "films/list/a.mp4"], In(location));
        Assert.Equal("content", await ReadAsync(await files.OpenAsync(saved, write: false, Token)));
        Assert.Equal([saved], await files.GetSavedAsync(Token));
        Assert.Empty(await files.GetUnfinishedAsync(Token));
    }

    // The user's rules, which only transfers that say so go by
    private sealed class Films : ITransferPlacement
    {
        public Uri? Place(TransferInfo transfer, ITransferEngine engine, TransferContent content) => StorageLocations.UriOf("server", "films");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_a_transfer_wrote_where_the_rules_only_just_placed_it_is_deleted_with_it(bool deleteData)
    {
        var manager = await StartAsync(_engine);
        var transfer = await manager.AddAsync(new Uri("fake://host/1"), new Uri("location://folder/"),
            with: transfer => transfer with { ByRules = true }, cancellationToken: Token);
        await StateAsync(manager, transfer.Id, TransferStatus.Preparing);
        var engineTransfer = _engine.Transfer(transfer.Id);
        // The manager hears of it only once the transfer is removed
        engineTransfer.Removing = async () =>
        {
            var placed = await _engine.Host!.PlaceAsync(engineTransfer.Request, new TransferContent { Files = [new ContentFile("a.mp4", 7)] }, Token);
            await (await _engine.Host.OpenFilesAsync(engineTransfer.Request with { Destination = placed }, Token)).CreateAsync("list/a.mp4", null, Token);
            Assert.Equal(3, In("server").Length);
        };

        await manager.RemoveAsync(transfer.Id, deleteData, Token);

        Assert.DoesNotContain(In("server"), path => path.Contains("a.mp4", StringComparison.Ordinal));
        Assert.DoesNotContain("films/list", In("server"));
    }

    [Fact]
    public async Task One_the_server_made_as_the_connection_broke_off_doesnt_stay_beside_the_one_made_after()
    {
        var transfer = await AddAsync(await StartAsync(_engine), "location://server/");
        var files = await OpenAsync(transfer);
        var breaks = 2;
        _server.Asked = (what, _) =>
        {
            if (what == "created" && breaks-- > 0)
            {
                throw new TransferException("The connection broke off", TransferErrorKind.Network, isTransient: true);
            }
        };
        await Assert.ThrowsAnyAsync<TransferException>(() => files.CreateAsync("a", null, Token));
        await Assert.ThrowsAnyAsync<TransferException>(() => files.CreateAsync("a", null, Token));

        // Also by the transfer's next run
        files = await OpenAsync(transfer);
        var made = await files.CreateAsync("a", null, Token);

        Assert.Equal([made.StoragePath], In("server"));
        await files.CompleteAsync(made, 0, Token);
        Assert.Equal(["a"], In("server"));
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("server")]
    public async Task An_unfinished_file_is_cut_to_its_length_and_one_thats_shorter_isnt_complete(string location)
    {
        var files = await OpenAsync(await AddAsync(await StartAsync(_engine), $"location://{location}/"));
        var longer = await files.CreateAsync("a", null, Token);
        await WriteAsync(files, longer, "content and more");
        var shorter = await files.CreateAsync("b", null, Token);
        await WriteAsync(files, shorter, "con");
        var empty = await files.CreateAsync("c", null, Token);

        await files.CompleteAsync(longer, 7, Token);
        await files.CompleteAsync(empty, 0, Token);
        var why = await Assert.ThrowsAnyAsync<TransferException>(() => files.CompleteAsync(shorter, 7, Token));

        Assert.Equal(TransferErrorKind.Integrity, why.Kind);
        Assert.Equal(("content", ""), (File.ReadAllText(Path.Combine(_temp, location, "a")), File.ReadAllText(Path.Combine(_temp, location, "c"))));
        Assert.False(File.Exists(Path.Combine(_temp, location, "b")));
        Assert.Equal([shorter], await files.GetUnfinishedAsync(Token));
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("server")]
    public async Task An_unfinished_file_thats_gone_isnt_made_anew_and_is_forgotten_when_asked(string location)
    {
        var files = await OpenAsync(await AddAsync(await StartAsync(_engine), $"location://{location}/"));
        var there = await files.CreateAsync("a", null, Token);
        var gone = await files.CreateAsync("b", null, Token);
        await files.AddAsync(new SavedFile("c", "c", null, 1), Token);
        File.Delete(Path.Combine(_temp, location, gone.StoragePath!));

        foreach (var opening in new Func<Task>[] { () => files.OpenAsync(gone, write: true, Token), () => files.OpenAsync(gone, write: false, Token), () => files.OpenReadBackAsync(gone, Token), () => files.CompleteAsync(gone, 0, Token) })
        {
            Assert.Equal(TransferErrorKind.NotFound, (await Assert.ThrowsAnyAsync<TransferException>(opening)).Kind);
        }

        Assert.Equal([there.StoragePath], In(location));
        Assert.Equal(["b", "c"], (await files.ForgetMissingAsync(Token)).Select(file => file.Path).Order());
        Assert.Equal([there], await files.GetUnfinishedAsync(Token));
        Assert.Empty(await files.GetSavedAsync(Token));
    }

    [Fact]
    public async Task Nothing_is_forgotten_while_the_server_is_gone()
    {
        var files = await OpenAsync(await AddAsync(await StartAsync(_engine), "location://server/"));
        await files.CreateAsync("a", null, Token);
        _server.Gone = true;

        Assert.True((await Assert.ThrowsAnyAsync<TransferException>(() => files.ForgetMissingAsync(Token))).IsTransient);

        Assert.Single(await files.GetUnfinishedAsync(Token));
    }

    [Theory]
    [InlineData("folder", false)]
    [InlineData("folder", true)]
    [InlineData("server", false)]
    [InlineData("server", true)]
    public async Task Unfinished_files_go_with_their_transfer_whatever_becomes_of_the_whole_ones(string location, bool deleteData)
    {
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, $"location://{location}/films/");
        var files = await OpenAsync(transfer);
        await files.CompleteAsync(await files.CreateAsync("list/a", null, Token), 0, Token);
        await files.CreateAsync("list/more/b", null, Token);
        await files.CreateAsync("c", null, Token);
        var unneeded = await files.CreateAsync("d", null, Token);
        await files.DeleteAsync(unneeded, Token);
        Assert.Equal(["list/more/b", "c"], (await files.GetUnfinishedAsync(Token)).Select(file => file.Path));
        Assert.DoesNotContain(unneeded.StoragePath, In(location));

        await manager.RemoveAsync(transfer.Id, deleteData, Token);

        Assert.Equal(deleteData ? ["films"] : ["films", "films/list", "films/list/a"], In(location));
    }

    [Fact]
    public async Task A_transfer_whose_server_is_gone_is_removed_without_its_unfinished_files()
    {
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, "location://server/");
        await (await OpenAsync(transfer)).CreateAsync("a", null, Token);
        _server.Gone = true;

        await manager.RemoveAsync(transfer.Id, cancellationToken: Token);

        Assert.Empty(manager.Transfers);
    }

    [Fact]
    public async Task Another_resolver_starts_without_the_files_of_the_one_before()
    {
        var other = new FakeEngine("other");
        var manager = await StartAsync(_engine, other);
        var transfer = await AddAsync(manager, "location://server/");
        var files = await OpenAsync(transfer);
        await files.CreateAsync("a", null, Token);
        await SaveAsync(files, "b");
        _engine.Transfer(transfer.Id).Fail();
        await StateAsync(manager, transfer.Id, TransferStatus.Failed);

        await manager.SetResolverAsync(transfer.Id, "other", Token);

        Assert.Empty(In("server"));
        var anew = await other.Host!.OpenFilesAsync(_engine.Transfer(transfer.Id).Request, Token);
        Assert.Empty(await anew.GetSavedAsync(Token));
        Assert.Empty(await anew.GetUnfinishedAsync(Token));
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("server")]
    public async Task Files_that_are_there_already_are_found_by_the_paths_they_would_get(string location)
    {
        var root = Path.Combine(_temp, location, "films");
        Directory.CreateDirectory(Path.Combine(root, "many"));
        Directory.CreateDirectory(Path.Combine(root, "few", "folder"));
        foreach (var name in new[] { "many/1", "many/3", "many/5", "few/a", "few/con_ here" })
        {
            File.WriteAllText(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)), name);
        }
        var files = await OpenAsync(await AddAsync(await StartAsync(_engine), $"location://{location}/films/"));
        var lists = 0;
        _server.Asked = (what, _) => lists += what == "list" ? 1 : 0;

        // The names other systems don't take are as Naqel would have written them
        var found = await files.FindAsync(["many/5", "many/4", "many/2", "many/3", "few/a", "few/folder", "few/con: here", "none/1", "none/2", "none/3", "none/4"], Token);

        Assert.Equal(["many/5", "many/3", "few/a", "few/con: here"], found.Select(file => file.Path));
        Assert.Equal(["films/many/5", "films/many/3", "films/few/a", "films/few/con_ here"], found.Select(file => file.StoragePath));
        Assert.Equal([6, 6, 5, 13], found.Select(file => file.Length));
        Assert.Equal("many/5", await ReadAsync(await files.OpenAsync(found[0], write: false, Token)));
        // Nothing is the transfer's by being found
        Assert.Empty(await files.GetSavedAsync(Token));
        Assert.Equal(location == "server" ? 2 : 0, lists);
    }

    [Fact]
    public async Task A_file_thats_there_fails_an_unfinished_one_before_anything_is_written_when_the_transfer_says_so()
    {
        Directory.CreateDirectory(Path.Combine(_temp, "server"));
        File.WriteAllText(Path.Combine(_temp, "server", "a"), "another's");
        var files = await OpenAsync(await AddAsync(await StartAsync(_engine), "location://server/", TransferWriteMode.Fail));

        Assert.Equal(TransferErrorKind.AlreadyExists, (await Assert.ThrowsAnyAsync<TransferException>(() => files.CreateAsync("a", null, Token))).Kind);

        Assert.Empty(await files.GetUnfinishedAsync(Token));
        Assert.Equal(["a"], In("server"));
    }

    [Fact]
    public async Task Files_an_engine_writes_itself_are_read_back_on_a_server_and_in_a_folder_when_the_user_wants_that()
    {
        var manager = await StartAsync(_engine);
        var folder = await OpenAsync(await AddAsync(manager, "location://folder/"));
        var server = await OpenAsync(await AddAsync(manager, "location://server/"));

        Assert.Equal((false, true), (folder.ReadsBack, server.ReadsBack));
        manager.CheckSavedFiles = true;
        Assert.Equal((true, true), (folder.ReadsBack, server.ReadsBack));
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("server")]
    [InlineData("cloud")]
    public async Task Content_goes_where_the_transfer_goes_as_it_comes_and_is_kept_as_saved_once_its_whole(string location)
    {
        Directory.CreateDirectory(Path.Combine(_temp, location, "films", "album"));
        File.WriteAllText(Path.Combine(_temp, location, "films", "album", "a.mp4"), "another's");
        var files = await OpenAsync(await AddAsync(await StartAsync(_engine), $"location://{location}/films/"));
        var content = RandomNumberGenerator.GetBytes(100_000);
        var progress = new ConcurrentQueue<TransferProgress>();

        // One that ends early leaves nothing, not even its unfinished file, and isn't kept
        var broken = new MemorySource(content) { IsRepeatable = false, SupportsRanges = false, WrapContent = (_, _, _) => new MemoryStream(content, 0, 50_000) };
        await Assert.ThrowsAsync<TransferFailedException>(() => files.SaveAsync(broken, "album/a.mp4", null, null, Token));
        Assert.Equal(["films", "films/album", "films/album/a.mp4"], In(location));
        Assert.Empty(await files.GetSavedAsync(Token));

        var saved = await files.SaveAsync(new MemorySource(content) { IsRepeatable = false, SupportsRanges = false }, "album/a.mp4", "the first", new Heard(progress), Token);

        Assert.Equal(("album/a.mp4", "films/album/a (1).mp4", 100_000, "the first"), (saved.Path, saved.StoragePath, saved.Length, saved.Tag));
        Assert.Equal(content, File.ReadAllBytes(Path.Combine(_temp, location, saved.StoragePath!)));
        Assert.Equal(["films", "films/album", "films/album/a (1).mp4", "films/album/a.mp4"], In(location));
        Assert.Equal([saved], await files.GetSavedAsync(Token));
        Assert.Equal(100_000, progress.Max(at => at.Transferred));
        // And it's read anywhere, whatever its storage can do
        await using var file = await files.OpenAsync(saved, write: false, Token);
        var read = new byte[1_000];
        Assert.Equal(1_000, await file.ReadAsync(70_000, read, Token));
        Assert.Equal(content[70_000..71_000], read);
        Assert.Equal(500, await file.ReadAsync(99_500, read, Token));
        Assert.Equal(0, await file.ReadAsync(100_000, read, Token));
    }

    // Content that ends before its end
    private static MemorySource Broken(int length) => new(new byte[length]) { IsRepeatable = false, SupportsRanges = false, WrapContent = (_, _, _) => new MemoryStream(new byte[length / 2]) };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_an_upload_that_broke_off_left_is_deleted_once_its_file_is_saved(bool isWhole)
    {
        var writing = () => { };
        _locations.Add("leaving", new CloudStorage(new FileStorage(Path.Combine(_temp, "leaving"))) { Wrap = target => new LeavingTarget(target, () => writing()) });
        var files = await OpenAsync(await AddAsync(await StartAsync(_engine), "location://leaving/"));
        await Assert.ThrowsAsync<TransferFailedException>(() => files.SaveAsync(Broken(5_000), "a.mp4", null, null, Token));
        var left = Assert.Single(In("leaving"));
        await Assert.ThrowsAsync<TransferFailedException>(() => files.SaveAsync(Broken(5_000), "another.mp4", null, null, Token));
        // It's nothing an engine can go on with
        Assert.Empty(await files.GetUnfinishedAsync(Token));
        Assert.Empty(await files.GetSavedAsync(Token));
        Assert.Empty(await files.ForgetMissingAsync(Token));
        // Its server finishes it only now
        string[] meanwhile = [];
        writing = () =>
        {
            meanwhile = In("leaving");
            File.WriteAllText(Path.Combine(_temp, "leaving", left), "late");
        };

        var saved = isWhole ? await SaveAsync(files, "a.mp4") : await files.SaveAsync(new MemorySource(new byte[5_000]), "a.mp4", null, null, Token);

        Assert.Equal(2, meanwhile.Length);
        Assert.DoesNotContain(left, meanwhile);
        // What's left of another file isn't this one's
        Assert.Equal(["a.mp4", "another.mp4"], In("leaving").Select(path => path.EndsWith(".naqel-part", StringComparison.Ordinal) ? path[..^".12345678.naqel-part".Length] : path));
        Assert.Equal([saved], await files.GetSavedAsync(Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_an_upload_that_broke_off_left_is_deleted_with_its_transfer_also_after_a_restart(bool deleteData)
    {
        _locations.Add("leaving", new CloudStorage(new FileStorage(Path.Combine(_temp, "leaving"))) { Wrap = target => new LeavingTarget(target) });
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, "location://leaving/");
        await Assert.ThrowsAsync<TransferFailedException>(async () => await (await OpenAsync(transfer)).SaveAsync(Broken(5_000), "album/a.mp4", null, null, Token));
        Assert.Equal(2, In("leaving").Length);
        await manager.DisposeAsync();

        await (await StartAsync(_engine)).RemoveAsync(transfer.Id, deleteData, Token);

        Assert.Empty(In("leaving"));
    }

    [Fact]
    public async Task A_file_is_saved_also_where_what_an_earlier_upload_left_cant_be_deleted()
    {
        var files = await OpenAsync(await AddAsync(await StartAsync(_engine), "location://server/"));
        await Assert.ThrowsAsync<TransferFailedException>(() => files.SaveAsync(Broken(5_000), "a.mp4", null, null, Token));
        var asked = 0;
        _server.Asked = (what, _) =>
        {
            if (what == "delete")
            {
                asked++;
                throw new TransferException("The server doesn't allow it", TransferErrorKind.AccessDenied, side: TransferSide.Target);
            }
        };

        var saved = await files.SaveAsync(new MemorySource(new byte[5_000]), "a.mp4", null, null, Token);

        Assert.Equal(2, asked);
        Assert.Equal([saved], await files.GetSavedAsync(Token));
        Assert.Equal(["a.mp4"], In("server"));
    }

    [Theory]
    // The link names the transfer's only file, unless it's a folder; anything else isn't that one, and goes beside it at best
    [InlineData("https://example.test/upload", "upload", "upload", "https://example.test/upload")]
    [InlineData("https://example.test/a%20b.mp4?key=1", "a b.mp4", "a b.mp4", "https://example.test/a%20b.mp4?key=1")]
    [InlineData("https://example.test/upload", "upload", "upload.info.json", "https://example.test/upload.info.json")]
    [InlineData("https://example.test/in/", null, "a.mp4", "https://example.test/in/a.mp4")]
    [InlineData("https://example.test/in/", null, "album/a.mp4", "https://example.test/in/album/a.mp4")]
    public async Task Content_is_uploaded_to_a_link_of_which_nothing_can_be_asked(string destination, string? name, string path, string uploadedTo)
    {
        var links = new UploadLinks();
        var uploads = new NaqelEngineOptions { TargetResolvers = { links } };
        _engine.Needs = StorageNeeds.RandomAccess;
        var files = await OpenAsync(await AddAsync(await StartAsync(_engine, new NaqelEngine(uploads)), destination));
        var content = RandomNumberGenerator.GetBytes(10_000);
        Assert.Equal(name, files.FileName);

        var saved = await files.SaveAsync(new MemorySource(content) { IsRepeatable = false, SupportsRanges = false }, path, "the first", null, Token);

        var (link, upload) = Assert.Single(links.Uploads);
        Assert.Equal(new Uri(uploadedTo), link);
        Assert.Equal(content, upload.Session.Data);
        Assert.Equal((path, null, 10_000, "the first"), (saved.Path, saved.StoragePath, saved.Length, saved.Tag));
        Assert.Equal([saved], await files.GetSavedAsync(Token));
        Assert.False(files.RandomAccess);
        Assert.Empty(await files.FindAsync([path], Token));
        Assert.Empty(await files.ForgetMissingAsync(Token));
        Assert.Equal(TransferErrorKind.Unsupported, (await Assert.ThrowsAnyAsync<TransferException>(() => files.CreateAsync("b", null, Token))).Kind);
    }

    [Theory]
    [InlineData("folder", true)]
    [InlineData("server", true)]
    [InlineData("cloud", false)]
    public async Task A_storage_that_cant_be_written_anywhere_in_a_file_says_so(string location, bool canBe)
    {
        var files = await OpenAsync(await AddAsync(await StartAsync(_engine), $"location://{location}/"));
        Assert.Equal(canBe, files.RandomAccess);
        if (canBe)
        {
            return;
        }

        Assert.Equal(TransferErrorKind.Unsupported, (await Assert.ThrowsAnyAsync<TransferException>(() => files.CreateAsync("a", null, Token))).Kind);

        Assert.Empty(In("cloud"));
    }

    [Fact]
    public async Task The_files_of_a_transfer_with_very_many_are_kept_across_restarts_and_moves()
    {
        var manager = await StartAsync(_engine);
        var transfer = await AddAsync(manager, "location://server/films/");
        var files = await OpenAsync(transfer);
        var names = Enumerable.Range(0, 250).Select(number => $"{number:000}").ToList();
        foreach (var name in names)
        {
            await files.AddAsync(new SavedFile(name, "films/" + name, null, 1), Token);
        }
        // One in the middle goes, and one added after it takes no other's place
        var between = await files.CreateAsync("between", null, Token);
        await files.AddAsync(new SavedFile("last", "films/last", null, 1), Token);
        await files.DeleteAsync(between, Token);
        _engine.Transfer(transfer.Id).Complete();
        await StateAsync(manager, transfer.Id, TransferStatus.Completed);

        await manager.MoveFilesAsync(new ItemMove("server", "films", "videos"), deleting: false, () => Task.FromResult((true, "videos")), Token);
        await manager.DisposeAsync();
        manager = await StartAsync(_engine);

        var kept = await (await OpenAsync(transfer)).GetSavedAsync(Token);
        Assert.Equal([.. names, "last"], kept.Select(file => file.Path));
        Assert.All(kept, file => Assert.Equal("videos/" + file.Path, file.StoragePath));
    }

    // A storage that refuses to delete, as one that became read-only
    private sealed class StubbornStorage(FileStorage folder) : IStorage, IStorageDelete
    {
        public bool Refuses { get; set; }

        public StorageCapabilities Capabilities => folder.Capabilities;

        public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) => folder.GetAsync(path, cancellationToken);

        public IAsyncEnumerable<StorageItem> ListAsync(string folderPath, bool recursive, CancellationToken cancellationToken) => folder.ListAsync(folderPath, recursive, cancellationToken);

        public ITransferSource OpenRead(StorageItem file) => folder.OpenRead(file);

        public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => folder.OpenWrite(path, mode, info);

        public Task DeleteAsync(StorageItem item, CancellationToken cancellationToken) =>
            Refuses ? throw new TransferException("It's read-only", TransferErrorKind.AccessDenied) : folder.DeleteAsync(item, cancellationToken);
    }
}
