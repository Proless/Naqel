using System.Collections.Concurrent;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager.Tests;

/// <summary>
/// The room jobs have on the disks they save to, which those on the same one share: waiting for it, what never fits, and a
/// disk that fills up.
/// </summary>
public sealed class DiskRoomTests : IAsyncDisposable
{
    private const long Gigabyte = 1_000_000_000;

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "naqel-disk-room-" + Guid.NewGuid().ToString("N"));
    private readonly FakeEngine _engine = new();
    // By the folder's name; two gigabytes stay available
    private readonly ConcurrentDictionary<string, StorageDetails> _disks = new(StringComparer.Ordinal);
    private JobManager? _manager;
    private Action? _looked;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private JobManager Manager => _manager!;

    public async ValueTask DisposeAsync()
    {
        if (_manager != null)
        {
            await _manager.DisposeAsync();
        }
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    [Fact]
    public async Task Jobs_share_the_disk_they_save_to_and_one_that_doesnt_fit_waits_until_it_does()
    {
        Disk("films", available: 52);
        Disk("music", available: 52);
        Disk("other", available: 32, device: "/dev/sdb1");
        await StartAsync();
        var first = await AddAsync("films", size: 30);
        await UntilAsync(first, JobState.Transferring);

        var second = await AddAsync("music", size: 30);

        // It's stopped as soon as it says how much it is
        await UntilAsync(second, JobState.Queued);
        var error = Manager.Find(second)!.Error!;
        Assert.Equal((DiskErrors.FullKey, TransferErrorKind.InsufficientStorage, true, null), (error.Key, error.Kind, error.IsTransient, Manager.Find(second)!.WaitsUntil));
        Assert.Equal("Waiting for disk space: 30 GB needed, 20 GB available", error.Message);
        Assert.Equal(1, _engine.Job(second).Pauses);
        // Neither one on another disk nor one that fits beside it waits
        await UntilAsync(await AddAsync("other", size: 30), JobState.Transferring);
        var small = await AddAsync("music", size: 20);
        await UntilAsync(small, JobState.Transferring);
        await Manager.RemoveAsync(small, deleteData: true, Token);

        // As the first is written, what it still needs becomes less as what's available does
        Disk("films", available: 32);
        Disk("music", available: 32);
        await ReportAsync(first, size: 30, transferred: 20);
        await Manager.CheckQueueAsync(Token);
        Assert.Equal(("20000000000", JobState.Queued), (Manager.Find(second)!.Error!.Arguments["available"], Manager.Find(second)!.State));

        Disk("films", available: 42);
        Disk("music", available: 42);
        await Manager.CheckQueueAsync(Token);
        await UntilRunsAsync(second);
        Assert.Equal((null, 1), (Manager.Find(second)!.Error, _engine.Job(second).Resumes));
        await ReportAsync(second, size: 30);
        await UntilAsync(second, JobState.Transferring);
    }

    [Fact]
    public async Task Of_those_that_wait_only_as_many_start_at_once_as_fit()
    {
        Disk("films", available: 22);
        await StartAsync();
        var jobs = new[] { await AddAsync("films", size: 30), await AddAsync("films", size: 30) };
        await UntilAsync(jobs[0], JobState.Queued);
        await UntilAsync(jobs[1], JobState.Queued);

        Disk("films", available: 52);
        await Manager.CheckQueueAsync(Token);

        await UntilRunsAsync(jobs[0]);
        Assert.Equal((JobState.Queued, "20000000000"), (Manager.Find(jobs[1])!.State, Manager.Find(jobs[1])!.Error!.Arguments["available"]));
    }

    [Fact]
    public async Task One_larger_than_the_disk_fails_saying_so()
    {
        Disk("films", available: 50);
        await StartAsync();

        var job = await AddAsync("films", size: 99);

        await UntilAsync(job, JobState.Failed);
        Assert.Equal((DiskErrors.TooLargeKey, "Not enough disk space: 99 GB needed, 98 GB at most"), (Manager.Find(job)!.Error!.Key, Manager.Find(job)!.Error!.Message));
    }

    [Theory]
    [InlineData(1, JobState.Queued)]
    // There's room, so it was refused for another reason, such as a quota
    [InlineData(50, JobState.Failed)]
    public async Task One_whose_disk_fills_up_waits_and_goes_on_once_theres_room(int available, JobState state)
    {
        Disk("films", available: 50);
        await StartAsync();
        var job = await AddAsync("films", size: 40);
        await UntilAsync(job, JobState.Transferring);
        Disk("films", available);

        _engine.Job(job).Report(new JobSnapshot
        {
            State = JobState.Failed,
            Transferred = 10 * Gigabyte,
            Total = 40 * Gigabyte,
            Error = new JobError(TransferErrorKind.InsufficientStorage, "No space left on device", IsTransient: false)
        });

        await UntilAsync(job, state);
        Assert.Equal(state == JobState.Queued ? "Waiting for disk space: 30 GB needed, 0 B available" : "No space left on device", Manager.Find(job)!.Error!.Message);
        if (state == JobState.Queued)
        {
            Disk("films", available: 32);
            await Manager.CheckQueueAsync(Token);
            await UntilRunsAsync(job);
        }
    }

    [Fact]
    public async Task Where_a_file_takes_its_room_as_its_made_what_a_job_has_left_isnt_counted_twice()
    {
        Disk("films", available: 52, type: "exfat");
        await StartAsync();
        var first = await AddAsync("films", size: 30);
        await UntilAsync(first, JobState.Transferring);
        // Taken already by its files
        Disk("films", available: 22, type: "exfat");

        await Manager.PauseAsync(first, Token);
        await ReportAsync(first, size: 30, transferred: 1);
        await Manager.ResumeAsync(first, Token);

        await UntilRunsAsync(first);
        await UntilAsync(await AddAsync("films", size: 20), JobState.Transferring);
    }

    [Fact]
    public async Task One_written_while_the_disk_is_looked_at_isnt_stopped_for_room_it_has_taken_already()
    {
        Disk("films", available: 12);
        await StartAsync();
        var id = (await Manager.AddAsync(new Uri("fake://host/1"), new Uri("location://films/"), cancellationToken: Token)).Id;
        await EventuallyAsync(() => _engine.Jobs.Any(job => job.Request.JobId == id));
        _looked = () =>
        {
            Disk("films", available: 2);
            _engine.Job(id).SetSilently(new JobSnapshot { State = JobState.Transferring, Transferred = 10 * Gigabyte, Total = 10 * Gigabyte });
        };

        _engine.Job(id).Report(new JobSnapshot { State = JobState.Transferring, Total = 10 * Gigabyte });

        await UntilAsync(id, JobState.Transferring);
        Assert.Equal(0, _engine.Job(id).Pauses);
    }

    [Fact]
    public async Task One_that_goes_on_isnt_stopped_as_its_engine_says_at_first_that_it_has_nothing()
    {
        Disk("films", available: 50);
        await StartAsync();
        var job = await AddAsync("films", size: 40);
        await UntilAsync(job, JobState.Transferring);
        await ReportAsync(job, size: 40, transferred: 30);
        await Manager.PauseAsync(job, Token);
        Disk("films", available: 20);
        _engine.Job(job).SetSilently(new JobSnapshot { State = JobState.Paused, Total = 40 * Gigabyte });

        await Manager.ResumeAsync(job, Token);

        await UntilAsync(job, JobState.Transferring);
        Assert.Equal(1, _engine.Job(job).Pauses);
    }

    private void Disk(string location, int available, string device = "/dev/sda1", string type = "ext4") =>
        _disks[location] = new StorageDetails { Backend = device, BackendType = type, Mount = "/", Available = available * Gigabyte, Total = 100 * Gigabyte };

    private async Task StartAsync()
    {
        var locations = new StorageLocations();
        foreach (var name in _disks.Keys)
        {
            locations.Add(name, new FileStorage(Path.Combine(_temp, name)));
        }
        _manager = new JobManager(new JobManagerOptions
        {
            Locations = locations,
            WorkFolder = Path.Combine(_temp, "work"),
            MaxActiveJobs = 100,
            Engines = { _engine },
            DiskDetailsOf = folder =>
            {
                _looked?.Invoke();
                return Task.FromResult(_disks[Path.GetFileName(folder)]);
            }
        });
        await _manager.StartAsync(Token);
    }

    // One that says how large it is once it's started
    private async Task<string> AddAsync(string location, int size)
    {
        var id = (await Manager.AddAsync(new Uri("fake://host/1"), new Uri($"location://{location}/"), cancellationToken: Token)).Id;
        await EventuallyAsync(() => _engine.Jobs.Any(job => job.Request.JobId == id));
        await ReportAsync(id, size);
        return id;
    }

    // Until the manager has taken it in
    private async Task ReportAsync(string job, int size, int transferred = 0)
    {
        _engine.Job(job).Report(new JobSnapshot { State = JobState.Transferring, Transferred = transferred * Gigabyte, Total = size * Gigabyte });
        await EventuallyAsync(() => Manager.Find(job)!.Progress is { Total: { } total } progress && (total, progress.Transferred) == (size * Gigabyte, transferred * Gigabyte));
    }

    // It's only a moment until the engine says that it goes on, so which of the active states it's in may be either
    private Task UntilRunsAsync(string job) => EventuallyAsync(() => Manager.Find(job)!.State.IsActive());

    private Task UntilAsync(string job, JobState state) => EventuallyAsync(() => Manager.Find(job)!.State == state);

    private static async Task EventuallyAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(5, timeout.Token);
        }
    }
}
