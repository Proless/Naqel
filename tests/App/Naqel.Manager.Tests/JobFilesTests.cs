using Naqel.Core.Tests.Fakes;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager.Tests;

/// <summary>
/// What an engine works in and saves through <see cref="IJobFiles"/>, and what the manager does with it: it keeps it, deletes
/// it with the job, follows the user's moves, and clears the work folders, with the engine or without.
/// </summary>
public sealed class JobFilesTests : IAsyncDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "naqel-job-files-" + Guid.NewGuid().ToString("N"));
    private readonly MemoryJobStore _store = new();
    private readonly FakeEngine _engine = new();
    private readonly StorageLocations _locations = new();
    private readonly List<JobManager> _managers = [];

    public JobFilesTests()
    {
        Directory.CreateDirectory(_temp);
        _locations.Add("folder", new FileStorage(Path.Combine(_temp, "folder")));
        _locations.Add("cloud", new CloudStorage(new FileStorage(Path.Combine(_temp, "cloud"))));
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

    // A manager of the same jobs, as after a restart once the one before is disposed
    private async Task<JobManager> StartAsync(params ITransferEngine[] engines)
    {
        var options = new JobManagerOptions { Store = _store, Locations = _locations, WorkFolder = Work, MaxActiveJobs = 10 };
        foreach (var engine in engines)
        {
            options.Engines.Add(engine);
        }
        var manager = new JobManager(options);
        _managers.Add(manager);
        await manager.StartAsync(Token);
        return manager;
    }

    private static async Task StateAsync(JobManager manager, string jobId, JobState state)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (manager.Find(jobId)?.State != state)
        {
            await Task.Delay(5, timeout.Token);
        }
    }

    private static Task<JobInfo> AddAsync(JobManager manager, string destination, WriteMode mode = WriteMode.KeepBoth) =>
        manager.AddAsync(new Uri("fake://host/1"), new Uri(destination), writeMode: mode, cancellationToken: Token);

    private Task<IJobFiles> OpenAsync(JobInfo job) => _engine.Host!.OpenFilesAsync(_engine.Job(job.Id).Request, Token);

    // A file as an engine makes one, in the job's folder
    private static string Make(IJobFiles files, string name, string content = "content")
    {
        Directory.CreateDirectory(files.WorkFolder);
        var path = Path.Combine(files.WorkFolder, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static async Task<SavedFile> SaveAsync(IJobFiles files, string path, string? tag = null) =>
        await files.SaveAsync(Make(files, Path.GetFileName(path)), path, tag, Token);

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
    public async Task A_whole_file_goes_from_the_jobs_folder_where_the_job_goes_and_is_kept_as_saved(string location)
    {
        var manager = await StartAsync(_engine);
        var job = await AddAsync(manager, $"location://{location}/films/");
        var files = await OpenAsync(job);
        Directory.CreateDirectory(Path.Combine(_temp, location, "films", "list"));
        File.WriteAllText(Path.Combine(_temp, location, "films", "list", "a.mp4"), "another's");

        var first = await SaveAsync(files, "list/a.mp4", "the first");
        await files.AddAsync(new SavedFile("list/b.mp4", "films/list/b.mp4", "shown", 5), Token);

        Assert.Equal(Path.Combine(Work, job.Id), files.WorkFolder);
        Assert.Empty(Directory.GetFiles(files.WorkFolder));
        // Its name was taken, so it got another, as every transfer does that keeps both
        Assert.Equal(("list/a.mp4", "films/list/a (1).mp4", 7, "the first"), (first.Path, first.StoragePath, first.Length, first.Tag));
        Assert.EndsWith("a (1).mp4", first.Location, StringComparison.Ordinal);
        Assert.Equal("content", File.ReadAllText(Path.Combine(_temp, location, "films", "list", "a (1).mp4")));
        Assert.Equal(["films/list/a (1).mp4", "films/list/b.mp4"], (await files.GetSavedAsync(Token)).Select(file => file.StoragePath));
        // Asked for again, as after a restart, they're the same
        Assert.Equal(await files.GetSavedAsync(Token), await (await OpenAsync(job)).GetSavedAsync(Token));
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
    public async Task A_file_thats_there_is_kept_or_replaced_as_the_job_says(string location)
    {
        var manager = await StartAsync(_engine);
        Directory.CreateDirectory(Path.Combine(_temp, location));
        File.WriteAllText(Path.Combine(_temp, location, "a.mp4"), "another's");
        var refusing = await OpenAsync(await AddAsync(manager, $"location://{location}/", WriteMode.Fail));
        var replacing = await OpenAsync(await AddAsync(manager, $"location://{location}/", WriteMode.Overwrite));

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
    public async Task What_a_job_saved_is_deleted_with_it_and_the_folders_made_for_it_also_when_its_engine_is_gone(string location, bool engineGone)
    {
        var manager = await StartAsync(_engine);
        Directory.CreateDirectory(Path.Combine(_temp, location, "films"));
        File.WriteAllText(Path.Combine(_temp, location, "films", "another.mp4"), "another's");
        var job = await AddAsync(manager, $"location://{location}/films/");
        var files = await OpenAsync(job);
        foreach (var path in new[] { "list/a.mp4", "list/more/b.mp4", "c.mp4", "list/gone.mp4" })
        {
            await SaveAsync(files, path);
        }
        // The user deleted one of them
        File.Delete(Path.Combine(_temp, location, "films", "list", "gone.mp4"));
        _engine.Job(job.Id).Complete();
        await StateAsync(manager, job.Id, JobState.Completed);
        await manager.DisposeAsync();
        manager = await StartAsync(engineGone ? new FakeEngine("other") : _engine);
        Assert.Contains("films/list/more/b.mp4", In(location));

        await manager.RemoveAsync(job.Id, deleteData: true, Token);

        Assert.Equal(["films", "films/another.mp4"], In(location));
        Assert.Empty(manager.Jobs);
    }

    [Fact]
    public async Task What_a_job_saved_stays_when_only_the_job_is_removed()
    {
        var manager = await StartAsync(_engine);
        var job = await AddAsync(manager, "location://cloud/films/");
        await SaveAsync(await OpenAsync(job), "a.mp4");

        await manager.RemoveAsync(job.Id, cancellationToken: Token);

        Assert.Equal(["films", "films/a.mp4"], In("cloud"));
    }

    [Fact]
    public async Task A_running_job_whose_files_cant_be_deleted_failed_and_can_be_removed_again()
    {
        var storage = new StubbornStorage(new FileStorage(Path.Combine(_temp, "stubborn")));
        _locations.Add("stubborn", storage);
        var manager = await StartAsync(_engine);
        var job = await AddAsync(manager, "location://stubborn/");
        _engine.Job(job.Id).Transfer(1);
        await StateAsync(manager, job.Id, JobState.Transferring);
        await SaveAsync(await OpenAsync(job), "a.mp4");
        storage.Refuses = true;

        await Assert.ThrowsAsync<TransferException>(() => manager.RemoveAsync(job.Id, deleteData: true, Token));

        // Its engine stopped it, so it doesn't say it transfers
        Assert.Equal((JobState.Failed, "It's read-only"), (manager.Find(job.Id)!.State, manager.Find(job.Id)!.Error!.Message));
        storage.Refuses = false;
        await manager.RemoveAsync(job.Id, deleteData: true, Token);
        Assert.Empty(In("stubborn"));
        Assert.Empty(manager.Jobs);
    }

    [Fact]
    public async Task What_a_job_saved_is_found_where_the_user_moved_it()
    {
        var manager = await StartAsync(_engine);
        var job = await AddAsync(manager, "location://folder/films/");
        var files = await OpenAsync(job);
        await SaveAsync(files, "a.mp4");
        await SaveAsync(files, "list/b.mp4");
        var move = new ItemMove("folder", "films/list", "elsewhere/list");
        Task<string> MoveAsync(bool deleting = false) => manager.MoveFilesAsync(move, deleting, () =>
        {
            Directory.CreateDirectory(Path.Combine(_temp, "folder", "elsewhere"));
            Directory.Move(Path.Combine(_temp, "folder", "films", "list"), Path.Combine(_temp, "folder", "elsewhere", "list"));
            return Task.FromResult(("moved", "elsewhere/list"));
        }, Token);
        // Not while the job runs, which the engine needn't say
        await Assert.ThrowsAsync<FilesInUseException>(() => MoveAsync());
        _engine.Job(job.Id).Complete();
        await StateAsync(manager, job.Id, JobState.Completed);

        await MoveAsync();

        Assert.Equal(["films/a.mp4", "elsewhere/list/b.mp4"], (await files.GetSavedAsync(Token)).Select(file => file.StoragePath));
        Assert.Equal(Path.Combine(_temp, "folder", "elsewhere", "list", "b.mp4"), (await files.GetSavedAsync(Token))[1].Location);
        await manager.RemoveAsync(job.Id, deleteData: true, Token);
        Assert.DoesNotContain(In("folder"), path => path.EndsWith(".mp4", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_jobs_work_folder_goes_once_its_complete_removed_or_another_resolvers()
    {
        var other = new FakeEngine("other");
        var manager = await StartAsync(_engine, other);
        async Task<(JobInfo Job, string Folder)> WorkingAsync()
        {
            var job = await AddAsync(manager, "location://folder/");
            var files = await OpenAsync(job);
            Make(files, "a.part");
            return (job, files.WorkFolder);
        }
        var (completed, ofCompleted) = await WorkingAsync();
        var (removed, ofRemoved) = await WorkingAsync();
        var (changed, ofChanged) = await WorkingAsync();
        var (_, ofRunning) = await WorkingAsync();

        _engine.Job(completed.Id).Complete();
        await StateAsync(manager, completed.Id, JobState.Completed);
        await manager.RemoveAsync(removed.Id, cancellationToken: Token);
        _engine.Job(changed.Id).Fail();
        await StateAsync(manager, changed.Id, JobState.Failed);
        Assert.True(File.Exists(Path.Combine(ofChanged, "a.part")));
        await manager.SetResolverAsync(changed.Id, "other", Token);

        Assert.Equal([false, false, false, true], new[] { ofCompleted, ofRemoved, ofChanged, ofRunning }.Select(Directory.Exists));
    }

    [Fact]
    public async Task Work_folders_of_jobs_that_arent_there_anymore_are_deleted_at_the_start()
    {
        var manager = await StartAsync(_engine);
        var job = await AddAsync(manager, "location://folder/");
        Make(await OpenAsync(job), "a.part");
        await manager.DisposeAsync();
        var left = Path.Combine(Work, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(left);
        File.WriteAllText(Path.Combine(left, "b.part"), "left by a crash");
        // Nothing a job was given, so it isn't Naqel's to delete
        Directory.CreateDirectory(Path.Combine(Work, "photos"));

        await StartAsync(_engine);

        Assert.Equal([job.Id, "photos"], Directory.GetDirectories(Work).Select(Path.GetFileName).OrderBy(name => name == "photos"));
        Assert.True(File.Exists(Path.Combine(Work, job.Id, "a.part")));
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
