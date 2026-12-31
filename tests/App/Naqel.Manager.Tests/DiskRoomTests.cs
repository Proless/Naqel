using System.Collections.Concurrent;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager.Tests;

/// <summary>
/// The room transfers have on the disks they save to, which those on the same one share: waiting for it, what never fits, and a
/// disk that fills up.
/// </summary>
public sealed class DiskRoomTests : IAsyncDisposable
{
    private const long Gigabyte = 1_000_000_000;

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "naqel-disk-room-" + Guid.NewGuid().ToString("N"));
    private readonly FakeEngine _engine = new();
    // By the folder's name; two gigabytes stay available
    private readonly ConcurrentDictionary<string, StorageDetails> _disks = new(StringComparer.Ordinal);
    private TransferManager? _manager;
    private Action? _looked;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private TransferManager Manager => _manager!;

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
    public async Task Transfers_share_the_disk_they_save_to_and_one_that_doesnt_fit_waits_until_it_does()
    {
        Disk("films", available: 52);
        Disk("music", available: 52);
        Disk("other", available: 32, device: "/dev/sdb1");
        await StartAsync();
        var first = await AddAsync("films", size: 30);
        await UntilAsync(first, TransferStatus.Transferring);

        var second = await AddAsync("music", size: 30);

        // It's stopped as soon as it says how much it is
        await UntilAsync(second, TransferStatus.Queued);
        var error = Manager.Find(second)!.Error!;
        Assert.Equal((DiskErrors.FullKey, TransferErrorKind.InsufficientStorage, true, null), (error.Key, error.Kind, error.IsTransient, Manager.Find(second)!.WaitsUntil));
        Assert.Equal("Waiting for disk space: 30 GB needed, 20 GB available", error.Message);
        Assert.Equal(1, _engine.Transfer(second).Pauses);
        // Neither one on another disk nor one that fits beside it waits
        await UntilAsync(await AddAsync("other", size: 30), TransferStatus.Transferring);
        var small = await AddAsync("music", size: 20);
        await UntilAsync(small, TransferStatus.Transferring);
        await Manager.RemoveAsync(small, deleteData: true, Token);

        // As the first is written, what it still needs becomes less as what's available does
        Disk("films", available: 32);
        Disk("music", available: 32);
        await ReportAsync(first, size: 30, transferred: 20);
        await Manager.CheckQueueAsync(Token);
        Assert.Equal(("20000000000", TransferStatus.Queued), (Manager.Find(second)!.Error!.Arguments["available"], Manager.Find(second)!.State));

        Disk("films", available: 42);
        Disk("music", available: 42);
        await Manager.CheckQueueAsync(Token);
        await UntilRunsAsync(second);
        Assert.Equal((null, 1), (Manager.Find(second)!.Error, _engine.Transfer(second).Resumes));
        await ReportAsync(second, size: 30);
        await UntilAsync(second, TransferStatus.Transferring);
    }

    [Fact]
    public async Task Of_those_that_wait_only_as_many_start_at_once_as_fit()
    {
        Disk("films", available: 22);
        await StartAsync();
        var transfers = new[] { await AddAsync("films", size: 30), await AddAsync("films", size: 30) };
        await UntilAsync(transfers[0], TransferStatus.Queued);
        await UntilAsync(transfers[1], TransferStatus.Queued);

        Disk("films", available: 52);
        await Manager.CheckQueueAsync(Token);

        await UntilRunsAsync(transfers[0]);
        Assert.Equal((TransferStatus.Queued, "20000000000"), (Manager.Find(transfers[1])!.State, Manager.Find(transfers[1])!.Error!.Arguments["available"]));
    }

    [Fact]
    public async Task One_larger_than_the_disk_fails_saying_so()
    {
        Disk("films", available: 50);
        await StartAsync();

        var transfer = await AddAsync("films", size: 99);

        await UntilAsync(transfer, TransferStatus.Failed);
        Assert.Equal((DiskErrors.TooLargeKey, "Not enough disk space: 99 GB needed, 98 GB at most"), (Manager.Find(transfer)!.Error!.Key, Manager.Find(transfer)!.Error!.Message));
    }

    [Theory]
    [InlineData(1, TransferStatus.Queued)]
    // There's room, so it was refused for another reason, such as a quota
    [InlineData(50, TransferStatus.Failed)]
    public async Task One_whose_disk_fills_up_waits_and_goes_on_once_theres_room(int available, TransferStatus state)
    {
        Disk("films", available: 50);
        await StartAsync();
        var transfer = await AddAsync("films", size: 40);
        await UntilAsync(transfer, TransferStatus.Transferring);
        Disk("films", available);

        _engine.Transfer(transfer).Report(new TransferSnapshot
        {
            State = TransferStatus.Failed,
            Transferred = 10 * Gigabyte,
            Total = 40 * Gigabyte,
            Error = new TransferError(TransferErrorKind.InsufficientStorage, "No space left on device", IsTransient: false)
        });

        await UntilAsync(transfer, state);
        Assert.Equal(state == TransferStatus.Queued ? "Waiting for disk space: 30 GB needed, 0 B available" : "No space left on device", Manager.Find(transfer)!.Error!.Message);
        if (state == TransferStatus.Queued)
        {
            Disk("films", available: 32);
            await Manager.CheckQueueAsync(Token);
            await UntilRunsAsync(transfer);
        }
    }

    [Fact]
    public async Task Where_a_file_takes_its_room_as_its_made_what_a_transfer_has_left_isnt_counted_twice()
    {
        Disk("films", available: 52, type: "exfat");
        await StartAsync();
        var first = await AddAsync("films", size: 30);
        await UntilAsync(first, TransferStatus.Transferring);
        // Taken already by its files
        Disk("films", available: 22, type: "exfat");

        await Manager.PauseAsync(first, Token);
        await ReportAsync(first, size: 30, transferred: 1);
        await Manager.ResumeAsync(first, Token);

        await UntilRunsAsync(first);
        await UntilAsync(await AddAsync("films", size: 20), TransferStatus.Transferring);
    }

    [Fact]
    public async Task One_written_while_the_disk_is_looked_at_isnt_stopped_for_room_it_has_taken_already()
    {
        Disk("films", available: 12);
        await StartAsync();
        var id = (await Manager.AddAsync(new Uri("fake://host/1"), new Uri("location://films/"), cancellationToken: Token)).Id;
        await EventuallyAsync(() => _engine.Transfers.Any(transfer => transfer.Request.TransferId == id));
        _looked = () =>
        {
            Disk("films", available: 2);
            _engine.Transfer(id).SetSilently(new TransferSnapshot { State = TransferStatus.Transferring, Transferred = 10 * Gigabyte, Total = 10 * Gigabyte });
        };

        _engine.Transfer(id).Report(new TransferSnapshot { State = TransferStatus.Transferring, Total = 10 * Gigabyte });

        await UntilAsync(id, TransferStatus.Transferring);
        Assert.Equal(0, _engine.Transfer(id).Pauses);
    }

    [Fact]
    public async Task One_that_goes_on_isnt_stopped_as_its_engine_says_at_first_that_it_has_nothing()
    {
        Disk("films", available: 50);
        await StartAsync();
        var transfer = await AddAsync("films", size: 40);
        await UntilAsync(transfer, TransferStatus.Transferring);
        await ReportAsync(transfer, size: 40, transferred: 30);
        await Manager.PauseAsync(transfer, Token);
        Disk("films", available: 20);
        _engine.Transfer(transfer).SetSilently(new TransferSnapshot { State = TransferStatus.Paused, Total = 40 * Gigabyte });

        await Manager.ResumeAsync(transfer, Token);

        await UntilAsync(transfer, TransferStatus.Transferring);
        Assert.Equal(1, _engine.Transfer(transfer).Pauses);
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
        _manager = new TransferManager(new TransferManagerOptions
        {
            Locations = locations,
            WorkFolder = Path.Combine(_temp, "work"),
            MaxActiveTransfers = 100,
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
        await EventuallyAsync(() => _engine.Transfers.Any(transfer => transfer.Request.TransferId == id));
        await ReportAsync(id, size);
        return id;
    }

    // Until the manager has taken it in
    private async Task ReportAsync(string transfer, int size, int transferred = 0)
    {
        _engine.Transfer(transfer).Report(new TransferSnapshot { State = TransferStatus.Transferring, Transferred = transferred * Gigabyte, Total = size * Gigabyte });
        await EventuallyAsync(() => Manager.Find(transfer)!.Progress is { Total: { } total } progress && (total, progress.Transferred) == (size * Gigabyte, transferred * Gigabyte));
    }

    // It's only a moment until the engine says that it goes on, so which of the active states it's in may be either
    private Task UntilRunsAsync(string transfer) => EventuallyAsync(() => Manager.Find(transfer)!.State.IsActive());

    private Task UntilAsync(string transfer, TransferStatus state) => EventuallyAsync(() => Manager.Find(transfer)!.State == state);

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
