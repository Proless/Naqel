using System.Text;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Streams;

namespace Naqel.Manager.Tests;

/// <summary>
/// The resolvers a job can go to: the engines and those plugins add to Naqel's own, which takes a link while none is chosen,
/// in the user's order, and what one gets to know of its job.
/// </summary>
public sealed class ResolverTests : IAsyncDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelResolverTests", Guid.NewGuid().ToString("N"));
    private readonly FakeEngine _torrents = new("torrents", "magnet");
    private readonly Courier _courier = new();
    private readonly NaqelEngine _own;
    private JobManager? _manager;

    public ResolverTests()
    {
        Directory.CreateDirectory(_temp);
        var options = new NaqelEngineOptions();
        options.SourceResolvers.Add(new FileSourceResolver());
        options.TargetResolvers.Add(new FileTargetResolver());
        options.AddedResolvers.Add(new TransferResolver("courier", "Courier") { Sources = _courier, HandlesAutomatically = _ => _courier.Open });
        options.AddedResolvers.Add(new TransferResolver("press", "Press") { Targets = new Press(_temp) });
        _own = new NaqelEngine(options);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Uri Output => new(Path.Combine(_temp, "out") + Path.DirectorySeparatorChar);

    private static readonly Uri Magnet = new("magnet:?xt=urn:btih:abc");

    public async ValueTask DisposeAsync()
    {
        if (_manager != null)
        {
            await _manager.DisposeAsync();
        }
        Directory.Delete(_temp, recursive: true);
    }

    private async Task<JobManager> StartAsync(params string[] order)
    {
        _manager = new JobManager(new JobManagerOptions { Engines = { _torrents, _own }, ResolverOrder = order });
        await _manager.StartAsync(Token);
        return _manager;
    }

    private static async Task<JobInfo> StateAsync(JobManager manager, string jobId, JobState state)
    {
        for (var i = 0; manager.Find(jobId)!.State != state; i++)
        {
            Assert.True(i < 2_000, $"The job is {manager.Find(jobId)!.State}, not {state}: {manager.Find(jobId)!.Error?.Message}");
            await Task.Delay(5, Token);
        }
        return manager.Find(jobId)!;
    }

    [Fact]
    public async Task A_link_goes_to_the_first_that_takes_it_in_the_users_order_unless_one_is_chosen()
    {
        var manager = await StartAsync();
        Assert.Equal(["torrents", "courier", "press", "naqel"], manager.Resolvers.All.Select(resolver => resolver.Name));
        Assert.Equal("torrents", manager.Resolvers.Match(Magnet).Name);
        var chosen = manager.Resolvers.Match(Magnet, name: "courier");
        Assert.Equal(("courier", "naqel"), (chosen.Name, chosen.Engine.Name));

        // Moved up it goes first, and one the order doesn't name before Naqel's own
        manager.Resolvers.Order = ["courier", "gone", "naqel", "torrents"];
        Assert.Equal(["courier", "press", "naqel", "torrents"], manager.Resolvers.All.Select(resolver => resolver.Name));
        Assert.Equal("courier", manager.Resolvers.Match(Magnet).Name);

        // One that has something missing isn't taken by itself, but is when it's chosen
        _courier.Open = false;
        Assert.Equal("torrents", manager.Resolvers.Match(Magnet).Name);
        Assert.Equal("courier", manager.Resolvers.Match(Magnet, name: "courier").Name);

        var refused = Assert.Throws<TransferException>(() => manager.Resolvers.Match(new Uri("ftp://host/a"), name: "courier"));
        Assert.Equal(TransferErrorKind.Unsupported, refused.Kind);
        Assert.Throws<ArgumentException>(() => manager.Resolvers.Match(Magnet, name: "nobody"));
    }

    [Fact]
    public async Task The_chosen_ones_job_is_run_by_naqels_own_engine_and_it_sees_which_files_are_chosen()
    {
        var manager = await StartAsync();
        var view = (await manager.Resolvers.Match(Magnet, name: "courier").InspectAsync(Magnet, new Dictionary<string, string>(), Token))!;
        Assert.Null(_courier.Job);
        var items = Assert.Single(Assert.Single(view.Blocks.OfType<ItemsBlock>()).Items).Children;
        Assert.Equal(["a.txt", "b.txt"], items.Select(item => item.Title));

        var job = await manager.AddAsync(Magnet, Output, resolver: "courier",
            resolverSettings: new Dictionary<string, IReadOnlyDictionary<string, string>> { ["courier"] = new Dictionary<string, string> { ["files"] = items[1].Id } }, cancellationToken: Token);
        var done = await StateAsync(manager, job.Id, JobState.Completed);

        Assert.Equal(("naqel", "courier"), (done.Engine, done.Resolver));
        Assert.Empty(_torrents.Jobs);
        Assert.Equal((job.Id, "box/b.txt"), (_courier.Job, Assert.Single(_courier.Chosen)));
        Assert.Equal("b of courier", await File.ReadAllTextAsync(Path.Combine(_temp, "out", "box", "b.txt"), Token));
        Assert.False(File.Exists(Path.Combine(_temp, "out", "box", "a.txt")));
        Assert.Equal(["courier"], _own.AddedResolvers.Where(resolver => resolver.Sources != null).Select(resolver => resolver.Name));
    }

    [Fact]
    public async Task One_for_destinations_takes_any_link_that_goes_there()
    {
        var file = Path.Combine(_temp, "a.txt");
        await File.WriteAllTextAsync(file, "words", Token);
        var manager = await StartAsync();
        var press = new Uri("press://front-page/");

        Assert.Equal("press", manager.Resolvers.Match(new Uri(file), press).Name);
        Assert.Equal("naqel", manager.Resolvers.Match(new Uri(file), Output).Name);
        var job = await manager.AddAsync(new Uri(file), press, cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Completed);

        Assert.Equal("press", job.Resolver);
        Assert.Equal("words", await File.ReadAllTextAsync(Path.Combine(_temp, "press", "a.txt"), Token));
    }

    [Fact]
    public async Task A_job_that_doesnt_run_starts_over_with_another_and_none_while_it_runs()
    {
        var manager = await StartAsync();
        _courier.Failure = new TransferException("It won't", TransferErrorKind.NotFound, side: TransferSide.Source);
        var job = await manager.AddAsync(Magnet, Output, resolver: "courier",
            resolverSettings: new Dictionary<string, IReadOnlyDictionary<string, string>> { ["courier"] = new Dictionary<string, string> { ["files"] = "abc" } }, cancellationToken: Token);
        var failed = await StateAsync(manager, job.Id, JobState.Failed);
        Assert.Equal(("It won't", 1), (failed.Error!.Message, failed.Settings.Count));

        await manager.SetResolverAsync(job.Id, "torrents", Token);
        var going = await StateAsync(manager, job.Id, JobState.Preparing);
        Assert.Equal(("torrents", "torrents", 0, null), (going.Engine, going.Resolver, going.Settings.Count, going.Error));
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.SetResolverAsync(job.Id, "courier", Token));

        // And back, once it's paused: the first engine's job is gone, with what it had
        await manager.PauseAsync(job.Id, Token);
        _courier.Failure = null;
        await manager.SetResolverAsync(job.Id, "courier", Token);
        await StateAsync(manager, job.Id, JobState.Completed);
        Assert.True(Assert.Single(_torrents.Jobs).RemovedWithData);
        Assert.True(File.Exists(Path.Combine(_temp, "out", "box", "a.txt")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.SetResolverAsync(job.Id, "torrents", Token));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => manager.SetResolverAsync("nothing", "torrents", Token));
    }

    [Fact]
    public async Task One_that_went_away_fails_its_jobs_until_its_back()
    {
        var manager = await StartAsync();
        _own.SetResolvers([], [new FileTargetResolver()], [], []);
        await Assert.ThrowsAsync<ArgumentException>(() => manager.AddAsync(Magnet, Output, resolver: "courier", cancellationToken: Token));

        _own.SetResolvers([], [new FileTargetResolver()], [], [new TransferResolver("courier", "Courier") { Sources = _courier }]);
        _courier.Failure = new TransferException("Later", TransferErrorKind.NotFound, side: TransferSide.Source);
        var job = await manager.AddAsync(Magnet, Output, resolver: "courier", cancellationToken: Token);
        await StateAsync(manager, job.Id, JobState.Failed);
        _own.SetResolvers([], [new FileTargetResolver()], [], []);
        await manager.ResumeAsync(job.Id, Token);
        for (var i = 0; manager.Find(job.Id)!.Error?.Message != "The resolver courier isn't available"; i++)
        {
            Assert.True(i < 2_000, manager.Find(job.Id)!.Error?.Message);
            await Task.Delay(5, Token);
        }
    }

    [Fact]
    public async Task It_reads_a_small_file_a_link_leads_to_and_none_thats_too_big_or_several()
    {
        var file = Path.Combine(_temp, "some.torrent");
        await File.WriteAllTextAsync(file, "d4:infoe", Token);

        Assert.Equal("d4:infoe", Encoding.UTF8.GetString(await _own.Reader.ReadAsync(new Uri(file), 8, Token)));
        Assert.Equal(TransferErrorKind.Unsupported, (await Assert.ThrowsAsync<TransferException>(() => _own.Reader.ReadAsync(new Uri(file), 7, Token))).Kind);
        await File.WriteAllTextAsync(Path.Combine(_temp, "other.torrent"), "", Token);
        Assert.Equal(TransferErrorKind.Unsupported, (await Assert.ThrowsAsync<TransferException>(() => _own.Reader.ReadAsync(new Uri(_temp + Path.DirectorySeparatorChar), 100, Token))).Kind);
    }

    // Brings a box of two files for any magnet link, and keeps what it's told of the job
    private sealed class Courier : ISourceResolver
    {
        public bool Open { get; set; } = true;

        public TransferException? Failure { get; set; }

        public string? Job { get; private set; }

        public List<string> Chosen { get; } = [];

        public bool CanResolve(Uri reference) => reference.Scheme == "magnet";

        public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            Assert.NotNull(context.Get<ILinkReader>());
            Job = context.Get<JobContext>()?.JobId;
            Chosen.Clear();
            if (Job != null && Failure is { } failure)
            {
                throw failure;
            }
            foreach (var name in new[] { "a", "b" })
            {
                var content = Encoding.UTF8.GetBytes($"{name} of courier");
                var file = new ResolvedSource(StreamSource.From(new MemoryStream(content), $"{name}.txt", content.Length), $"box/{name}.txt", new SourceInfo { Name = $"{name}.txt", Length = content.Length });
                if (Job != null && context.Filter?.Invoke(file) == true)
                {
                    Chosen.Add(file.Path);
                }
                yield return file;
            }
        }
    }

    // Writes what goes to press: links into a folder
    private sealed class Press(string folder) : ITargetResolver
    {
        private readonly FileTargetResolver _files = new();

        public bool CanResolve(Uri destination) => destination.Scheme == "press";

        public ValueTask<ITransferTarget> ResolveAsync(Uri destination, string relativePath, SourceInfo? info, ResolveContext context, CancellationToken cancellationToken) =>
            _files.ResolveAsync(new Uri(Path.Combine(folder, "press") + Path.DirectorySeparatorChar), relativePath, info, context, cancellationToken);
    }
}
