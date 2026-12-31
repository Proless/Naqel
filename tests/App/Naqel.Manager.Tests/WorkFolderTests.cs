using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager.Tests;

/// <summary>
/// The folders transfers' engines work in: the room they share, waiting for it, and the folder they're in changed, gone, or
/// another after a restart.
/// </summary>
public sealed class WorkFolderTests : IAsyncDisposable
{
    private const long Gigabyte = 1_000_000_000;

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "naqel-work-folder-" + Guid.NewGuid().ToString("N"));
    private readonly MemoryTransferStore _store = new();
    private readonly FakeEngine _engine = new() { Needs = StorageNeeds.LocalFolder };
    private readonly StorageLocations _locations = new();
    private readonly List<TransferManager> _managers = [];
    private (long Available, long Total) _disk = (500 * Gigabyte, 1000 * Gigabyte);
    private string? _gone;

    public WorkFolderTests()
    {
        Directory.CreateDirectory(_temp);
        _locations.Add("folder", new FileStorage(Path.Combine(_temp, "folder")));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Work => Path.Combine(_temp, "work");

    private string Other => Path.Combine(_temp, "other", StorageLocations.WorkFolder);

    public async ValueTask DisposeAsync()
    {
        foreach (var manager in _managers)
        {
            await manager.DisposeAsync();
        }
        Directory.Delete(_temp, recursive: true);
    }

    [Fact]
    public async Task Transfers_share_its_room_and_one_that_finds_none_waits_until_theres_enough()
    {
        var manager = await StartAsync(limit: 1000);
        var (first, second) = (await AddAsync(manager), await AddAsync(manager));
        var taken = await (await OpenAsync(first)).ReserveAsync(600, Token);

        var full = await FailToReserveAsync(second, 500);

        Assert.Equal((WorkFolderErrors.FullKey, TransferErrorKind.InsufficientStorage, true), (full.Key, full.Kind, full.IsTransient));
        Assert.Equal(("500", "400"), (full.Arguments["needed"], full.Arguments["available"]));
        Assert.Equal("Waiting for space in the work folder: 500 B needed, 400 B available", full.Message);
        await UntilAsync(manager, second, TransferStatus.Queued);
        Assert.Equal((full, null), (manager.Find(second)!.Error, manager.Find(second)!.WaitsUntil));
        // It says how much there is now, also while that isn't enough
        using (await (await OpenAsync(first)).ReserveAsync(100, Token))
        {
            await manager.CheckQueueAsync(Token);
            await EventuallyAsync(() => manager.Find(second)!.Error?.Arguments["available"] == "300");
        }
        Assert.Equal(0, _engine.Transfer(second).Resumes);

        taken.Dispose();

        await UntilAsync(manager, second, TransferStatus.Transferring);
        Assert.Equal((null, 1), (manager.Find(second)!.Error, _engine.Transfer(second).Resumes));
        (await (await OpenAsync(second)).ReserveAsync(500, Token)).Dispose();
    }

    [Fact]
    public async Task What_a_transfer_wrote_counts_once_with_what_it_has_room_for_and_until_its_deleted()
    {
        var manager = await StartAsync(limit: 1000);
        var (first, second) = (await AddAsync(manager), await AddAsync(manager));
        var (files, others) = (await OpenAsync(first), await OpenAsync(second));
        var taken = await files.ReserveAsync(600, Token);
        Write(files, 600);
        (await others.ReserveAsync(400, Token)).Dispose();
        await FailToReserveAsync(second, 401, fail: false);

        // More than it said, which is there nonetheless
        Write(files, 700);
        taken.Dispose();
        Assert.Equal(700, manager.MeasureWorkFolder());
        (await others.ReserveAsync(300, Token)).Dispose();
        await FailToReserveAsync(second, 301, fail: false);
        // What it goes on with after a restart needs no room beside it
        (await files.ReserveAsync(1000, Token)).Dispose();

        await manager.RemoveAsync(first, deleteData: false, Token);
        Assert.Equal(0, manager.MeasureWorkFolder());
        (await others.ReserveAsync(1000, Token)).Dispose();
    }

    [Fact]
    public async Task One_that_failed_of_something_else_doesnt_wait_for_the_room_it_didnt_find()
    {
        var manager = await StartAsync(limit: 1000);
        var (first, second) = (await AddAsync(manager), await AddAsync(manager));
        foreach (var transfer in new[] { first, second })
        {
            var files = await OpenAsync(transfer);
            (await files.ReserveAsync(400, Token)).Dispose();
            Write(files, 400);
        }
        // Each lacks what the other has, which it still has to save
        foreach (var transfer in new[] { first, second })
        {
            await FailToReserveAsync(transfer, 700, fail: false);
            _engine.Transfer(transfer).Report(new TransferSnapshot { State = TransferStatus.Failed, Error = new TransferError(TransferErrorKind.Network, "The server is gone", IsTransient: true) });
            await UntilAsync(manager, transfer, TransferStatus.Failed);
        }

        await manager.ResumeAsync(first, Token);

        await UntilAsync(manager, first, TransferStatus.Transferring);
    }

    [Fact]
    public async Task What_a_transfer_wrote_already_is_there_however_large()
    {
        var manager = await StartAsync(limit: 1000);
        var transfer = await AddAsync(manager);
        var files = await OpenAsync(transfer);
        (await files.ReserveAsync(0, Token)).Dispose();
        Write(files, 1500);

        (await files.ReserveAsync(1500, Token)).Dispose();
        Assert.Equal(WorkFolderErrors.TooLargeKey, (await FailToReserveAsync(transfer, 1501, fail: false)).Key);
    }

    [Fact]
    public async Task Transfers_that_ask_at_once_never_get_more_than_there_is()
    {
        var manager = await StartAsync(limit: 1000);
        var files = new List<ITransferFiles>();
        for (var i = 0; i < 20; i++)
        {
            files.Add(await OpenAsync(await AddAsync(manager)));
        }

        var asked = await Task.WhenAll(files.Select(each => Task.Run(async () =>
        {
            try
            {
                await each.ReserveAsync(100, Token);
                return true;
            }
            catch (TransferErrorException)
            {
                return false;
            }
        }, Token)));

        Assert.Equal(10, asked.Count(got => got));
    }

    [Theory]
    [InlineData(100, 1000, null, 98)]
    // Of a small disk, a tenth stays available
    [InlineData(6, 10, null, 5)]
    [InlineData(100, 1000, 10, 10)]
    [InlineData(5, 1000, 10, 3)]
    public async Task The_disk_keeps_some_of_its_space_whatever_the_limit(int available, int total, int? limit, int room)
    {
        _disk = (available * Gigabyte, total * Gigabyte);
        var manager = await StartAsync(limit * Gigabyte);
        var transfer = await AddAsync(manager);

        (await (await OpenAsync(transfer)).ReserveAsync(room * Gigabyte, Token)).Dispose();
        var error = await FailToReserveAsync(transfer, room * Gigabyte + 1, fail: false);

        Assert.Equal(limit == room ? WorkFolderErrors.TooLargeKey : WorkFolderErrors.FullKey, error.Key);
    }

    [Fact]
    public async Task One_that_needs_more_than_there_can_ever_be_fails_saying_so()
    {
        var manager = await StartAsync(limit: 1_500_000);
        var transfer = await AddAsync(manager);

        var error = await FailToReserveAsync(transfer, 2 * Gigabyte);

        Assert.Equal((WorkFolderErrors.TooLargeKey, false), (error.Key, error.IsTransient));
        Assert.Equal("Not enough space in the work folder: 2 GB needed, 1.5 MB at most", error.Message);
        await UntilAsync(manager, transfer, TransferStatus.Failed);
        Assert.Equal(error, manager.Find(transfer)!.Error);
    }

    [Fact]
    public async Task Changed_while_transfers_run_those_with_content_finish_where_it_is_and_others_use_the_new_one()
    {
        var manager = await StartAsync();
        var (running, empty) = (await AddAsync(manager), await AddAsync(manager));
        var files = await OpenAsync(running);
        using var taken = await files.ReserveAsync(0, Token);
        Write(files, 10);

        await manager.SetWorkFolderAsync(Other, limit: 100, Token);

        Assert.Equal(Path.Combine(Work, running), (await OpenAsync(running)).WorkFolder);
        Assert.Equal(Path.Combine(Other, empty), (await OpenAsync(empty)).WorkFolder);
        // The new limit is for the new one
        (await files.ReserveAsync(1000, Token)).Dispose();
        await FailToReserveAsync(empty, 101, fail: false);
        Assert.Equal(0, manager.MeasureWorkFolder());

        _engine.Transfer(running).Complete();
        await UntilAsync(manager, running, TransferStatus.Completed);
        await EventuallyAsync(() => !Directory.Exists(Work));
    }

    [Fact]
    public async Task After_a_restart_transfers_go_on_with_what_they_have_in_the_ones_before_and_what_others_left_is_deleted()
    {
        var before = await StartAsync();
        var transfer = await AddAsync(before);
        var files = await OpenAsync(transfer);
        using (await files.ReserveAsync(0, Token))
        {
            Write(files, 10);
        }
        await before.DisposeAsync();
        var (stranger, users) = (Path.Combine(Work, Guid.NewGuid().ToString("N")), Path.Combine(Work, "films"));
        Directory.CreateDirectory(stranger);
        Directory.CreateDirectory(users);

        var after = await StartAsync(work: Other, formers: [Work]);

        Assert.Equal(files.WorkFolder, (await OpenAsync(transfer)).WorkFolder);
        Assert.Equal((true, false, true), (Directory.Exists(files.WorkFolder), Directory.Exists(stranger), Directory.Exists(users)));
        await after.RemoveAsync(transfer, deleteData: true, Token);
        // The user's folder isn't Naqel's to delete
        Assert.Equal((false, true), (Directory.Exists(files.WorkFolder), Directory.Exists(users)));
    }

    [Fact]
    public async Task What_transfers_have_in_the_same_folder_by_another_path_isnt_taken_for_what_they_left_before()
    {
        var before = await StartAsync();
        var transfer = await AddAsync(before);
        var files = await OpenAsync(transfer);
        using (await files.ReserveAsync(0, Token))
        {
            Write(files, 10);
        }
        await before.DisposeAsync();
        var link = Path.Combine(_temp, "link");
        try
        {
            Directory.CreateSymbolicLink(link, Work);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Links need a right on Windows that this user doesn't have");
        }

        var after = await StartAsync(work: link, formers: [Work]);

        Assert.Equal(Path.Combine(link, transfer), (await OpenAsync(transfer)).WorkFolder);
        Assert.Equal(["video.part"], Directory.EnumerateFiles(Path.Combine(Work, transfer)).Select(Path.GetFileName));
        Assert.Equal([transfer], Directory.EnumerateFileSystemEntries(Work).Select(Path.GetFileName));
        Assert.Equal(10, after.MeasureWorkFolder());
    }

    [Fact]
    public async Task With_what_its_on_gone_nothing_is_written_below_it_and_transfers_wait_until_its_back()
    {
        _gone = Work;
        var manager = await StartAsync();
        var transfer = await AddAsync(manager, start: false);

        await EventuallyAsync(() => manager.Find(transfer)!.Error?.Message == "It's gone");
        Assert.Equal(TransferStatus.Queued, manager.Find(transfer)!.State);
        Assert.Empty(_engine.Transfers);

        // It went while the transfer ran, which had asked for room before
        _gone = null;
        await manager.CheckQueueAsync(Token);
        await EventuallyAsync(() => _engine.Transfers.Count == 1);
        _gone = Work;
        var error = await FailToReserveAsync(transfer, 0);
        Assert.Equal("It's gone", error.Message);
        await UntilAsync(manager, transfer, TransferStatus.Queued);
        Assert.False(Directory.Exists(Work));

        _gone = null;
        await manager.CheckQueueAsync(Token);
        await UntilAsync(manager, transfer, TransferStatus.Transferring);
    }

    [Fact]
    public async Task Transfers_that_dont_work_in_it_run_without_it()
    {
        _gone = Work;
        var direct = new FakeEngine("direct", "direct") { Needs = StorageNeeds.RandomAccess };
        var manager = await StartAsync(engines: [direct]);

        await manager.AddAsync(new Uri("direct://host/1"), new Uri("location://folder/"), cancellationToken: Token);

        await EventuallyAsync(() => direct.Transfers.Count == 1);
    }

    private async Task<TransferManager> StartAsync(long? limit = null, string? work = null, string[]? formers = null, FakeEngine[]? engines = null)
    {
        var options = new TransferManagerOptions
        {
            Store = _store,
            Locations = _locations,
            WorkFolder = work ?? Work,
            WorkFolderLimit = limit,
            FormerWorkFolders = formers ?? [],
            WorkFolderMissing = (root, _, _) => Task.FromResult(root == _gone ? new TransferError(TransferErrorKind.Network, "It's gone", IsTransient: true) : null),
            DiskOf = _ => _disk,
            MaxActiveTransfers = 100,
            Engines = { _engine }
        };
        foreach (var engine in engines ?? [])
        {
            options.Engines.Add(engine);
        }
        var manager = new TransferManager(options);
        _managers.Add(manager);
        await manager.StartAsync(Token);
        return manager;
    }

    // A transfer that's running, unless it can't
    private async Task<string> AddAsync(TransferManager manager, bool start = true)
    {
        var id = (await manager.AddAsync(new Uri("fake://host/1"), new Uri("location://folder/"), cancellationToken: Token)).Id;
        if (start)
        {
            await EventuallyAsync(() => _engine.Transfers.Any(transfer => transfer.Request.TransferId == id));
        }
        return id;
    }

    private Task<ITransferFiles> OpenAsync(string transfer) => _engine.Host!.OpenFilesAsync(_engine.Transfer(transfer).Request, Token);

    // The error an engine's transfer fails with that finds no room, as engines do
    private async Task<TransferError> FailToReserveAsync(string transfer, long length, bool fail = true)
    {
        var files = await OpenAsync(transfer);
        var error = TransferError.From(await Assert.ThrowsAsync<TransferErrorException>(() => files.ReserveAsync(length, Token)));
        if (fail)
        {
            _engine.Transfer(transfer).Report(new TransferSnapshot { State = TransferStatus.Failed, Error = error });
        }
        return error;
    }

    private static void Write(ITransferFiles files, int length) => File.WriteAllBytes(Path.Combine(files.WorkFolder, "video.part"), new byte[length]);

    private static Task UntilAsync(TransferManager manager, string transfer, TransferStatus state) => EventuallyAsync(() => manager.Find(transfer)!.State == state);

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
