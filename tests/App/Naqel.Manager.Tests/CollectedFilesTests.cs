using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Manager.Tests;

/// <summary>
/// Files of Naqel's own engine that are collected in the work folder before they go to a server that takes them only in one go,
/// where the user wants that whenever there's room.
/// </summary>
public sealed class CollectedFilesTests : IAsyncDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "naqel-collected-" + Guid.NewGuid().ToString("N"));
    private readonly MemoryTransferStore _store = new();
    private readonly SlowResolver _slow = new();
    private readonly StorageLocations _locations = new();
    private readonly List<TransferManager> _managers = [];
    private readonly ConcurrentQueue<string> _uploads = new();
    // Breaks an upload off once so much of it was sent
    private volatile int _breaksOffAt;
    private Task _uploading = Task.CompletedTask;

    public CollectedFilesTests()
    {
        Directory.CreateDirectory(Work);
        _locations.Add("cloud", new CloudStorage(new FileStorage(Cloud)) { Wrap = target => new OneGoTarget(this, target) });
        _locations.Add("folder", new FileStorage(Path.Combine(_temp, "folder")));
        _locations.Add("slow", new SlowStorage(_slow));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Cloud => Path.Combine(_temp, "cloud");

    private string Work => Path.Combine(_temp, "work");

    public async ValueTask DisposeAsync()
    {
        foreach (var manager in _managers)
        {
            await manager.DisposeAsync();
        }
        Directory.Delete(_temp, recursive: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_upload_that_broke_off_is_sent_again_without_its_source(bool afterRestart)
    {
        var source = Slow("film.mkv", 50_000);
        _breaksOffAt = 20_000;
        var manager = await StartAsync();
        var transfer = await AddAsync(manager, "slow:film.mkv");
        await UntilAsync(manager, transfer, TransferStatus.Failed);

        Assert.Equal((50_000, 50_000), (manager.Find(transfer)!.Progress.Transferred, manager.Find(transfer)!.Progress.Total));
        Assert.Equal(50_000, manager.MeasureWorkFolder());
        var reads = source.Reads.Count;
        // It's gone since, and the user wants the folder used only where it's needed
        source.Failure = new TransferException("It's gone", TransferErrorKind.NotFound, side: TransferSide.Source);
        _breaksOffAt = 0;
        if (afterRestart)
        {
            await manager.DisposeAsync();
            manager = await StartAsync(prefers: false);
        }
        await manager.ResumeAsync(transfer, Token);
        await UntilAsync(manager, transfer, TransferStatus.Completed);

        Assert.Equal(source.Content, File.ReadAllBytes(Path.Combine(Cloud, "film.mkv")));
        Assert.Equal((reads, 2), (source.Reads.Count, _uploads.Count));
        Assert.Equal(["film.mkv"], Directory.GetFiles(Cloud).Select(Path.GetFileName));
        AssertNothingHere();
    }

    [Fact]
    public async Task While_a_file_is_sent_from_the_work_folder_it_says_how_much_is_there()
    {
        Slow("film.mkv", 50_000);
        var goOn = new TaskCompletionSource();
        _uploading = goOn.Task;
        var manager = await StartAsync();
        var transfer = await AddAsync(manager, "slow:film.mkv");
        await UntilAsync(manager, transfer, TransferStatus.Saving);

        var progress = manager.Find(transfer)!.Progress;
        Assert.Equal((50_000, 50_000), (progress.Transferred, progress.Total));
        Assert.InRange(progress.Saved!.Value, 0, 49_999);
        Assert.False(Assert.Single(progress.Files).Done);
        goOn.SetResult();
        await UntilAsync(manager, transfer, TransferStatus.Completed);
    }

    [Theory]
    // It doesn't fit
    [InlineData("slow:film.mkv", "cloud", 49_999, true, false)]
    // Nobody wants that
    [InlineData("slow:film.mkv", "cloud", null, false, false)]
    // It goes on where it broke off there
    [InlineData("slow:film.mkv", "folder", null, true, false)]
    // It's on this computer already
    [InlineData("location://folder/here.mkv", "cloud", null, true, false)]
    // As it's to be
    [InlineData("slow:film.mkv", "cloud", 50_000, true, true)]
    public async Task Only_what_gains_from_it_and_fits_is_collected(string source, string to, int? limit, bool prefers, bool collected)
    {
        Slow("film.mkv", 50_000);
        Directory.CreateDirectory(Path.Combine(_temp, "folder"));
        File.WriteAllBytes(Path.Combine(_temp, "folder", "here.mkv"), new byte[50_000]);
        var goOn = new TaskCompletionSource();
        _uploading = goOn.Task;
        var manager = await StartAsync(limit: limit, prefers: prefers);
        var transfer = await AddAsync(manager, source, $"location://{to}/in/");

        if (to == "cloud")
        {
            await EventuallyAsync(() => !_uploads.IsEmpty);
        }
        Assert.Equal(collected ? 50_000 : 0, manager.MeasureWorkFolder());
        goOn.SetResult();
        await UntilAsync(manager, transfer, TransferStatus.Completed);
        Assert.Equal(50_000, manager.Find(transfer)!.Progress.Transferred);
        AssertNothingHere();
    }

    [Fact]
    public async Task With_the_work_folder_gone_files_go_straight_there()
    {
        var source = Slow("film.mkv", 50_000);
        var manager = await StartAsync(gone: true);
        var transfer = await AddAsync(manager, "slow:film.mkv");
        await UntilAsync(manager, transfer, TransferStatus.Completed);

        Assert.Equal(source.Content, File.ReadAllBytes(Path.Combine(Cloud, "film.mkv")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Work));
    }

    [Fact]
    public async Task The_files_of_a_folder_take_turns_and_only_one_thats_on_its_way_starts_over()
    {
        foreach (var number in Enumerable.Range(0, 4))
        {
            Slow($"{number}.bin", 30_000, seed: number);
        }
        // Three don't fit at once
        var manager = await StartAsync(limit: 60_000);
        var held = new TaskCompletionSource();
        _slow.Sources["2.bin"].Gate = held.Task;
        var transfer = await AddAsync(manager, "slow:folder/");
        await EventuallyAsync(() => _slow.Sources["2.bin"].Reads.Count > 0);
        // The manager takes in what the engine reports one after another, so it may still be at the file before
        await UntilAsync(manager, transfer, TransferStatus.Transferring);
        await manager.PauseAsync(transfer, Token);
        await UntilAsync(manager, transfer, TransferStatus.Paused);
        held.SetResult();
        await manager.ResumeAsync(transfer, Token);
        await UntilAsync(manager, transfer, TransferStatus.Completed);

        Assert.All(_slow.Sources, file => Assert.Equal(file.Value.Content, File.ReadAllBytes(Path.Combine(Cloud, file.Key))));
        Assert.Equal(["0.bin", "1.bin", "2.bin", "3.bin"], _uploads.Select(Path.GetFileName));
        Assert.All(new[] { "0.bin", "1.bin", "3.bin" }, name => Assert.Single(_slow.Sources[name].Reads));
        AssertNothingHere();
    }

    [Fact]
    public async Task One_thats_here_doesnt_wait_for_the_location_its_from()
    {
        var source = Slow("film.mkv", 50_000);
        var missing = new ConcurrentDictionary<string, bool>();
        _locations.Missing = (location, _, _) => Task.FromResult(missing.ContainsKey(location.Name) ? new TransferError(TransferErrorKind.Network, "It isn't mounted", IsTransient: true) : null);
        _breaksOffAt = 20_000;
        var manager = await StartAsync();
        var transfer = await AddAsync(manager, "location://slow/film.mkv");
        await UntilAsync(manager, transfer, TransferStatus.Failed);
        missing["slow"] = true;
        source.Failure = new TransferException("It's gone", TransferErrorKind.Network, isTransient: true, side: TransferSide.Source);

        // Where it goes is needed all the same
        missing["cloud"] = true;
        await manager.ResumeAsync(transfer, Token);
        await EventuallyAsync(() => manager.Find(transfer) is { State: TransferStatus.Queued, Error.Message: "It isn't mounted" });
        Assert.Single(_uploads);
        missing.TryRemove("cloud", out _);
        _breaksOffAt = 0;
        await manager.CheckQueueAsync(Token);
        await UntilAsync(manager, transfer, TransferStatus.Completed);

        Assert.Equal(source.Content, File.ReadAllBytes(Path.Combine(Cloud, "film.mkv")));
    }

    private SlowSource Slow(string name, int length, int seed = 1)
    {
        var content = new byte[length];
        new Random(seed).NextBytes(content);
        return _slow.Sources[name] = new SlowSource(content, name, TimeSpan.FromMilliseconds(1));
    }

    private async Task<TransferManager> StartAsync(long? limit = null, bool prefers = true, bool gone = false)
    {
        var engine = new NaqelEngineOptions
        {
            TransferOptions = new TransferOptions { BufferSize = 5_000, MaxConnections = 1, ProgressInterval = TimeSpan.FromMilliseconds(5), Retry = new RetryPolicy { MaxRetries = 0 } },
            SourceResolvers = { _locations, _slow },
            TargetResolvers = { _locations }
        };
        var manager = new TransferManager(new TransferManagerOptions
        {
            Store = _store,
            Locations = _locations,
            WorkFolder = Work,
            WorkFolderLimit = limit,
            PrefersWorkFolder = prefers,
            WorkFolderMissing = (_, _, _) => Task.FromResult(gone ? new TransferError(TransferErrorKind.Network, "It's gone", IsTransient: true) : null),
            DiskOf = _ => (500_000_000_000, 1_000_000_000_000),
            Engines = { new NaqelEngine(engine) }
        });
        _managers.Add(manager);
        await manager.StartAsync(Token);
        return manager;
    }

    private static async Task<string> AddAsync(TransferManager manager, string source, string destination = "location://cloud/") =>
        (await manager.AddAsync(new Uri(source), new Uri(destination), cancellationToken: Token)).Id;

    private void AssertNothingHere() => Assert.Empty(Directory.EnumerateFiles(Work, "*", SearchOption.AllDirectories));

    private static async Task UntilAsync(TransferManager manager, string transfer, TransferStatus state)
    {
        try
        {
            await EventuallyAsync(() => manager.Find(transfer)!.State == state);
        }
        catch (OperationCanceledException) when (!Token.IsCancellationRequested)
        {
            Assert.Fail($"The transfer is {manager.Find(transfer)!.State}, not {state}: {manager.Find(transfer)!.Error?.Message}");
        }
    }

    private static async Task EventuallyAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!condition())
        {
            await Task.Delay(5, timeout.Token);
        }
    }

    // As a WebDAV server's: a file goes there in one go, and one that broke off starts over
    private sealed class OneGoTarget(CollectedFilesTests test, ITransferTarget target) : ITransferTarget
    {
        public TargetCapabilities Capabilities { get; } = new() { RequiresLength = true, Verifiable = true };

        public async Task<ITargetSession> OpenAsync(TargetOpenRequest request, CancellationToken cancellationToken)
        {
            Assert.Null(request.ResumeToken);
            var session = await target.OpenAsync(request, cancellationToken);
            return new Session(test, session);
        }

        private sealed class Session(CollectedFilesTests test, ITargetSession session) : ITargetSession, IVerifiableSession
        {
            public string? ResumeToken => null;

            public string? Location => session.Location;

            public IReadOnlyDictionary<string, string> Metadata => session.Metadata;

            public async Task WritePartAsync(ByteRange range, Stream content, CancellationToken cancellationToken)
            {
                test._uploads.Enqueue(Metadata[StorageMetadata.Path]);
                await test._uploading.WaitAsync(cancellationToken);
                if (test._breaksOffAt is > 0 and var at)
                {
                    await content.ReadExactlyAsync(new byte[at], cancellationToken);
                    throw new TransferException("The connection was closed", TransferErrorKind.Network, isTransient: true, side: TransferSide.Target);
                }
                await session.WritePartAsync(range, content, cancellationToken);
            }

            public Task<Stream> OpenReadAsync(ByteRange range, CancellationToken cancellationToken) => ((IVerifiableSession)session).OpenReadAsync(range, cancellationToken);

            public Task CompleteAsync(CancellationToken cancellationToken) => session.CompleteAsync(cancellationToken);

            public Task AbortAsync(CancellationToken cancellationToken) => session.AbortAsync(cancellationToken);

            public ValueTask DisposeAsync() => session.DisposeAsync();
        }
    }

    // The slow sources as the files of a location, listed also while they're gone
    private sealed class SlowStorage(SlowResolver slow) : IStorage
    {
        public StorageCapabilities Capabilities { get; } = new();

        public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) =>
            Task.FromResult(slow.Sources.TryGetValue(path, out var source) ? new StorageItem(path, path, IsFolder: false) { Size = source.Content.Length } : null);

        public async IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var name in slow.Sources.Keys)
            {
                yield return (await GetAsync(name, cancellationToken))!;
            }
        }

        public ITransferSource OpenRead(StorageItem file) => slow.Sources[file.Path];

        public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => throw new NotSupportedException();
    }
}
