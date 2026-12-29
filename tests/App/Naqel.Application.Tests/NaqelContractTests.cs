using System.Text.Json;
using Microsoft.Data.Sqlite;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Application.Tests;

/// <summary>
/// Naqel through its contracts, on a real database and real files in a temporary folder: jobs, storage locations,
/// prompts, accounts, plugins and settings, and what survives a restart. Each implementation of the contracts runs
/// them: <see cref="NaqelAppTests"/> in-process, and <c>Naqel.Client</c> over a server's API in its own tests.
/// </summary>
public abstract partial class NaqelContractTests : IAsyncLifetime
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelContractTests", Guid.NewGuid().ToString("N"));
    private readonly List<INaqel> _running = [];

    /// <summary>Starts Naqel on <paramref name="options"/>, and returns its contracts.</summary>
    protected abstract Task<INaqel> StartNaqelAsync(NaqelAppOptions options);

    /// <summary>Stops a Naqel <see cref="StartNaqelAsync"/> started.</summary>
    protected abstract ValueTask StopNaqelAsync(INaqel naqel);

    /// <summary>The app behind <paramref name="naqel"/>, for what only shows inside it.</summary>
    protected abstract NaqelApp AppOf(INaqel naqel);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Data => Path.Combine(_temp, "data");

    private string Downloads => Path.Combine(_temp, "downloads");

    private static readonly Uri ToDownloads = new("location://downloads/");

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var naqel in _running)
        {
            await StopNaqelAsync(naqel);
        }
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A loaded plugin's assembly stays open until the process ends
        }
    }

    private Task<INaqel> StartAsync(bool localFiles = true, string? bundled = null, string? defaultLocation = null, params BuiltInPlugin[] builtIns) =>
        StartAsync(workFolder: null, workFolderLimit: null, localFiles, bundled, defaultLocation, builtIns);

    private async Task<INaqel> StartAsync(string? workFolder, long? workFolderLimit, bool localFiles = true, string? bundled = null, string? defaultLocation = null, params BuiltInPlugin[] builtIns)
    {
        var options = new NaqelAppOptions
        {
            DataDirectory = Data,
            LocalFiles = localFiles,
            BundledPlugins = bundled,
            DefaultLocation = defaultLocation,
            WorkFolder = workFolder,
            WorkFolderLimit = workFolderLimit,
            DefaultPluginSources = [],
            ProgressInterval = TimeSpan.FromMilliseconds(20),
            Version = "1.2.3-test"
        };
        foreach (var builtIn in builtIns)
        {
            options.BuiltIns.Add(builtIn);
        }
        var naqel = await StartNaqelAsync(options);
        _running.Add(naqel);
        return naqel;
    }

    private async Task StopAsync(INaqel naqel)
    {
        _running.Remove(naqel);
        await StopNaqelAsync(naqel);
    }

    private static Task<LocationInfo> FolderAsync(INaqel naqel, string name, string path) =>
        naqel.Locations.AddAsync(new AddLocationRequest(name, NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = path } }, Token);

    private string WriteFile(string path, string content)
    {
        var full = Path.Combine(_temp, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    // The lines of a file the plugin may be writing to at that moment, which on Windows can't be opened as usual then
    private static string[] LinesOf(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    private static async Task<NaqelErrorCode> CodeOfAsync(Func<Task> operation) => (await Assert.ThrowsAsync<NaqelException>(operation)).Code;

    private static async Task<string?> KeyOfAsync(Func<Task> operation) => (await Assert.ThrowsAsync<NaqelException>(operation)).Key;

    // What a transfer writes is flushed to the disk, which takes seconds each time while others keep the disk busy, as in CI on Windows
    private static async Task CompletedAsync(INaqel naqel, string jobId)
    {
        JobInfo? job = null;
        await Eventually.Async(() => (job = naqel.Jobs.GetAsync(jobId, Token).Result).State == JobState.Completed,
            () => $"job {jobId} completed, which is {job?.State} after {job?.Progress.Transferred} bytes: {job?.Error?.Message ?? "no error"}", TimeSpan.FromMinutes(1));
    }

    // A plugin in the plugins folder, as the catalog leaves it after installing
    private void InstallTestPlugin(string id = "Naqel.TestPlugin", string? abstractions = null, string? homePage = null)
    {
        var directory = Path.Combine(Data, "plugins", id);
        Directory.CreateDirectory(directory);
        File.Copy(PluginPackages.TestPlugin, Path.Combine(directory, "Naqel.TestPlugin.dll"));
        var manifest = new PluginManifest { Id = id, Name = "Test plugin", Version = "1.0.0", AbstractionsVersion = abstractions ?? PluginPackages.Current, Assembly = "Naqel.TestPlugin.dll", HomePage = homePage, License = "MIT" };
        File.WriteAllText(Path.Combine(directory, PluginManifest.FileName), JsonSerializer.Serialize(manifest));
    }

    private async Task<List<string>> DatabaseColumnAsync(string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(Data, "naqel.db")};Pooling=False");
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            values.Add(reader.GetString(0));
        }
        return values;
    }

    #region Jobs and events

    [Fact]
    public async Task A_file_added_as_a_job_lands_in_a_folder_location_and_the_events_tell_each_step()
    {
        var naqel = await StartAsync();
        await using var events = new EventRecorder(naqel);
        await FolderAsync(naqel, "downloads", Downloads);
        var file = WriteFile("in/a.txt", "hello");

        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(file)) { Destination = ToDownloads, Labels = ["docs"] }, Token);

        await events.WaitForAsync<JobChanged>(e => e.Job.Id == job.Id && e.Kind == JobEventKind.Completed, "the job completed");
        Assert.Equal("hello", File.ReadAllText(Path.Combine(Downloads, "a.txt")));
        var done = await naqel.Jobs.GetAsync(job.Id, Token);
        Assert.Equal(JobState.Completed, done.State);
        Assert.Equal(["docs"], done.Labels);
        Assert.Equal([job.Id], (await naqel.Jobs.ListAsync(Token)).Select(j => j.Id));
        var kinds = events.Events.OfType<JobChanged>().Where(e => e.Job.Id == job.Id).Select(e => e.Kind).ToList();
        Assert.Equal(JobEventKind.Added, kinds[0]);
        Assert.Contains(JobEventKind.Started, kinds);
        Assert.Single(events.Events.OfType<LocationsChanged>());
    }

    [Fact]
    public async Task A_running_jobs_progress_is_reported_a_few_times_a_second()
    {
        var slow = new SlowResolver();
        slow.Sources["big.bin"] = new SlowSource(new byte[256 * 1024], "big.bin", TimeSpan.FromMilliseconds(2));
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.slow", registry => registry.AddResolver(new TransferResolver { Sources = slow })));
        await using var events = new EventRecorder(naqel);
        await FolderAsync(naqel, "downloads", Downloads);

        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("slow:big.bin")) { Destination = ToDownloads }, Token);

        await events.WaitForAsync<JobsProgressed>(e => e.Jobs.Any(p => p.JobId == job.Id && p.Progress.Transferred > 0), "progress was reported");
        await CompletedAsync(naqel, job.Id);
        Assert.Equal(256 * 1024, new FileInfo(Path.Combine(Downloads, "big.bin")).Length);
    }

    [Fact]
    public async Task How_fast_the_jobs_went_together_is_kept_and_falls_to_nothing_when_the_last_one_goes()
    {
        var slow = new SlowResolver();
        slow.Sources["big.bin"] = new SlowSource(new byte[4 * 1024 * 1024], "big.bin", TimeSpan.FromMilliseconds(20));
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.slow", registry => registry.AddResolver(new TransferResolver { Sources = slow })));
        await FolderAsync(naqel, "downloads", Downloads);
        Assert.Empty(await naqel.Jobs.GetSpeedHistoryAsync(Token));

        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("slow:big.bin")) { Destination = ToDownloads }, Token);

        var moving = await SpeedAsync(naqel, speed => speed > 0);
        Assert.InRange(DateTimeOffset.UtcNow - moving.Time, TimeSpan.Zero, TimeSpan.FromMinutes(1));
        // Removed while it runs, it reports nothing any more
        await naqel.Jobs.RemoveAsync(job.Id, cancellationToken: Token);
        await SpeedAsync(naqel, speed => speed == 0);
    }

    // The last of the speeds, once it's as asked for
    private static async Task<SpeedSample> SpeedAsync(INaqel naqel, Func<double, bool> isIt)
    {
        while (true)
        {
            if ((await naqel.Jobs.GetSpeedHistoryAsync(Token)).LastOrDefault() is { } last && isIt(last.BytesPerSecond))
            {
                return last;
            }
            await Task.Delay(10, Token);
        }
    }

    [Fact]
    public async Task A_job_without_a_destination_goes_to_the_default_one_and_without_either_it_isnt_added()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var file = WriteFile("in/a.txt", "hello");

        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(new Uri(file)), Token)));
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { DefaultDestination = ToDownloads }, Token);
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(file)), Token);

        Assert.Equal(ToDownloads, job.Destination);
        await CompletedAsync(naqel, job.Id);
    }

    [Fact]
    public async Task A_job_that_doesnt_say_how_many_connections_it_uses_gets_the_settings_and_keeps_them()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var plain = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = ToDownloads, Limits = new JobLimits { MaxBytesPerSecond = 10 } }, Token);
        var own = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/b.txt", "b"))) { Destination = ToDownloads, Limits = new JobLimits { MaxConnections = 1 } }, Token);
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { ConnectionsPerJob = 0 }, Token)));
        await naqel.Settings.SetAsync(new NaqelSettings { ConnectionsPerJob = 8 }, Token);
        var later = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/c.txt", "c"))) { Destination = ToDownloads }, Token);

        Assert.Equal((4, 10L), (plain.Limits.MaxConnections, plain.Limits.MaxBytesPerSecond));
        Assert.Equal(1, own.Limits.MaxConnections);
        Assert.Equal(8, later.Limits.MaxConnections);
        Assert.Equal(4, (await naqel.Jobs.GetAsync(plain.Id, Token)).Limits.MaxConnections);
    }

    [Fact]
    public async Task A_job_that_doesnt_say_what_to_do_with_a_file_thats_there_gets_the_setting_and_keeps_it()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        Directory.CreateDirectory(Downloads);
        File.WriteAllText(Path.Combine(Downloads, "a.txt"), "there");
        var file = new Uri(WriteFile("in/a.txt", "new"));
        Assert.Equal(WriteMode.KeepBoth, (await naqel.Settings.GetAsync(Token)).WriteMode);

        var kept = await naqel.Jobs.AddAsync(new AddJobRequest(file) { Destination = ToDownloads }, Token);
        await CompletedAsync(naqel, kept.Id);
        var replaced = await naqel.Jobs.AddAsync(new AddJobRequest(file) { Destination = ToDownloads, WriteMode = WriteMode.Overwrite }, Token);
        await CompletedAsync(naqel, replaced.Id);
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { WriteMode = (WriteMode)7 }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(file) { Destination = ToDownloads, WriteMode = (WriteMode)7 }, Token)));
        await naqel.Settings.SetAsync(new NaqelSettings { DefaultDestination = ToDownloads, WriteMode = WriteMode.Fail }, Token);
        var failing = await naqel.Jobs.AddAsync(new AddJobRequest(file), Token);
        await Eventually.Async(() => naqel.Jobs.GetAsync(failing.Id, Token).Result.State == JobState.Failed, "the job failed");

        Assert.Equal((WriteMode.KeepBoth, WriteMode.Overwrite, WriteMode.Fail), (kept.WriteMode, replaced.WriteMode, failing.WriteMode));
        Assert.Equal("new", File.ReadAllText(Path.Combine(Downloads, "a.txt")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(Downloads, "a (1).txt")));
        Assert.Equal(TransferErrorKind.AlreadyExists, (await naqel.Jobs.GetAsync(failing.Id, Token)).Error!.Kind);
    }

    [Fact]
    public async Task A_plugins_own_work_starts_with_naqel_and_ends_before_its_disposed_as_naqel_stops()
    {
        InstallTestPlugin();
        var life = Path.Combine(Data, "plugin-data", "Naqel.TestPlugin", "life.txt");
        var naqel = await StartAsync();
        await Eventually.Async(() => File.Exists(life), "its work started");

        await StopAsync(naqel);

        Assert.Equal(["started with 0 jobs", "stopped", "disposed"], await File.ReadAllLinesAsync(life, Token));
    }

    [Theory]
    [InlineData("https://example.test/plugin", "https://example.test/plugin")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("not a link", null)]
    [InlineData(null, null)]
    public async Task A_plugin_says_its_licence_and_its_home_page_only_where_thats_on_the_web(string? address, string? shown)
    {
        InstallTestPlugin(homePage: address);
        var naqel = await StartAsync();

        var plugin = (await naqel.Plugins.ListAsync(Token)).Single(plugin => plugin.Id == "Naqel.TestPlugin");

        Assert.Equal(("MIT", shown), (plugin.License, plugin.HomePage?.OriginalString));
    }

    [Fact]
    public async Task A_plugin_that_fails_when_asked_about_a_link_leaves_it_to_the_others_and_is_listed_with_why()
    {
        InstallTestPlugin();
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.faulty", registry => registry.AddResolver(new TransferResolver { Sources = new FaultySchemeResolver() })));
        await FolderAsync(naqel, "downloads", Downloads);
        Assert.Null((await naqel.Plugins.ListAsync(Token)).Single(plugin => plugin.Id == "Naqel.TestPlugin").LastFault);

        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("faulty:file")) { Destination = ToDownloads }, Token);

        Assert.Equal("naqel", job.Engine);
        var fault = (await naqel.Plugins.ListAsync(Token)).Single(plugin => plugin.Id == "Naqel.TestPlugin").LastFault;
        Assert.Equal(("CanHandle", "It can't say"), (fault?.Doing, fault?.Reason));
    }

    // Takes the links the test plugin's engine fails at
    private sealed class FaultySchemeResolver : ISourceResolver
    {
        public bool CanResolve(Uri reference) => reference.Scheme == "faulty";

        public async IAsyncEnumerable<Resolved> ResolveAsync(Uri reference, ResolveContext context, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }
    }

    [Fact]
    public async Task A_job_runs_on_the_engine_chosen_with_that_engines_own_settings()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var file = new Uri(WriteFile("in/a.txt", "content"));
        Dictionary<string, IReadOnlyDictionary<string, string>> settings = new()
        {
            ["idle-naqel.testplugin"] = new Dictionary<string, string> { ["pace"] = "slow" }
        };

        // Naqel's own takes the file, with no settings of its own, and the idle engine, which can be chosen for any link,
        // when it's chosen, with its own
        var direct = await naqel.Jobs.AddAsync(new AddJobRequest(file) { Destination = ToDownloads, Settings = settings }, Token);
        var idle = await naqel.Jobs.AddAsync(new AddJobRequest(file) { Destination = ToDownloads, Resolver = "idle-naqel.testplugin", Settings = settings }, Token);
        Assert.Equal(("naqel", 0), (direct.Engine, direct.Settings.Count));
        Assert.Equal(("idle-naqel.testplugin", "slow"), (idle.Engine, idle.Settings["pace"]));
        Assert.Equal("slow", (await naqel.Jobs.GetAsync(idle.Id, Token)).Settings["pace"]);
        Assert.Equal(("naqel", "idle-naqel.testplugin"), (direct.Resolver, idle.Resolver));
        var resolver = Assert.Single(await naqel.Resolvers.ListAsync(Token), resolver => resolver.Name == "idle-naqel.testplugin");
        Assert.True(resolver.AcceptsAnyLink);
        Assert.Equal([("pace", "Slowly"), ("parts", null)], resolver.JobSettings.Select(setting => (setting.Key, setting.ChoiceTitles.GetValueOrDefault("slow"))));

        // An engine that isn't there, one that doesn't take the link, and settings it doesn't have are refused
        Assert.Equal("jobs.noSuchResolver", await KeyOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(file) { Destination = ToDownloads, Resolver = "nothing" }, Token)));
        var notHandled = await Assert.ThrowsAsync<NaqelException>(() => naqel.Jobs.AddAsync(new AddJobRequest(new Uri("idle:x")) { Destination = ToDownloads, Resolver = "naqel" }, Token));
        Assert.Equal((NaqelErrorCode.UnsupportedLink, "jobs.resolverDoesntTake"), (notHandled.Code, notHandled.Key));
        Assert.Equal("settings.choice", await KeyOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(file)
        {
            Destination = ToDownloads,
            Resolver = "idle-naqel.testplugin",
            Settings = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["idle-naqel.testplugin"] = new Dictionary<string, string> { ["pace"] = "sideways" } }
        }, Token)));
        Assert.Equal("settings.unknown", await KeyOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(file)
        {
            Destination = ToDownloads,
            Resolver = "idle-naqel.testplugin",
            Settings = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["idle-naqel.testplugin"] = new Dictionary<string, string> { ["speed"] = "1" } }
        }, Token)));
        Assert.Equal(2, (await naqel.Jobs.ListAsync(Token)).Count);
    }

    [Fact]
    public async Task A_link_is_looked_at_by_the_engine_that_would_run_it_before_a_job_is_added()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        const string idle = "idle-naqel.testplugin";

        var found = await naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("idle:clip")), Token);
        Assert.Equal((idle, "clip", "image/png"), (found.Resolver, found.View!.Title, found.View.ImageType));
        Assert.Equal([1, 2, 3], found.View.Image.ToArray());
        Assert.Equal(Fact.NumberOf("length", "Length", FactKind.Duration, 90), Assert.Single(found.View.Facts));
        // Its blocks, each of its own kind
        Assert.Equal(3, found.View.Blocks.Count);
        var pace = Assert.Single(Assert.IsType<FieldsBlock>(found.View.Blocks[0]).Fields);
        Assert.Equal(["slow", "fast"], pace.Choices);
        Assert.Equal(Fact.NumberOf("size", "Size", FactKind.Bytes, 5), Assert.Single(pace.ChoiceFacts["slow"]));
        var notice = Assert.IsType<NoticeBlock>(found.View.Blocks[1]);
        Assert.Equal((NoticeTone.Warning, "Idle", "It takes no jobs", "idle"), (notice.Tone, notice.Title, notice.Text, notice.Key));
        var parts = Assert.IsType<ItemsBlock>(found.View.Blocks[2]);
        Assert.Equal(("parts", "Parts"), (parts.Key, parts.Title));
        Assert.Equal(Fact.NumberOf("size", "Size", FactKind.Bytes, 3), Assert.Single(parts.Items[0].Facts));
        var second = Assert.Single(parts.Items[1].Children);
        Assert.Equal(("second", false, true), (second.Id, second.Chosen, parts.Items[0].Chosen));
        // For a job for each: their links, where they belong, and what's about them all
        Assert.Equal([(new Uri("idle:first"), "clip"), (new Uri("idle:second"), "clip/rest")], new[] { parts.Items[0], second }.Select(item => (item.Link!, item.Folder)));
        Assert.Equal((true, "pace"), (parts.HasMore, Assert.Single(parts.ListSettings)));
        Assert.Equal(["pace"], found.View.RefreshOn);

        // Again, with what's chosen so far, by the engine chosen for a link that isn't its own
        var again = await naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("https://example.test/page")) { Resolver = idle, Settings = new Dictionary<string, string> { ["pace"] = "slow" } }, Token);
        Assert.Equal((idle, "/page"), (again.Resolver, again.View!.Title));
        Assert.Equal(["slow"], Assert.Single(Assert.IsType<FieldsBlock>(again.View.Blocks[0]).Fields).Choices);

        // Naqel's own has nothing to say of a location's file, which the UIs list themselves
        Assert.Equal(new InspectedLink("naqel", null), await naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("location://downloads/file.iso")), Token));

        // What can't be looked at says why, as adding it does
        var gone = await Assert.ThrowsAsync<NaqelException>(() => naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("idle:gone")), Token));
        Assert.Equal((NaqelErrorCode.NotFound, "It's gone"), (gone.Code, gone.Message));
        var unhandled = await Assert.ThrowsAsync<NaqelException>(() => naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("nothing:x")), Token));
        Assert.Equal(NaqelErrorCode.UnsupportedLink, unhandled.Code);
        Assert.Equal("jobs.noSuchResolver", await KeyOfAsync(() => naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("idle:x")) { Resolver = "nothing" }, Token)));
        Assert.Equal("settings.unknown", await KeyOfAsync(() => naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("idle:x")) { Settings = new Dictionary<string, string> { ["speed"] = "1" } }, Token)));
        Assert.Empty(await naqel.Jobs.ListAsync(Token));
    }

    [Fact]
    public async Task A_sites_link_shows_its_files_and_its_job_moves_only_those_chosen()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);

        // One file: what it's called and how big it is, with nothing to choose
        var one = (await naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("greeting:world")), Token)).View!;
        Assert.Equal(("world.txt", 0), (one.Title, one.Blocks.Count));
        Assert.Equal(Fact.NumberOf("size", "Size", FactKind.Bytes, 5), Assert.Single(one.Facts));

        // A folder: its files as a tree, each chosen as something without a comma, whatever its name has
        var everyone = new Uri("greeting:everyone");
        var found = await naqel.Jobs.InspectAsync(new InspectLinkRequest(everyone), Token);
        Assert.Equal(("naqel", "everyone"), (found.Resolver, found.View!.Title));
        Assert.Equal([Fact.NumberOf("size", "Size", FactKind.Bytes, 12), Fact.NumberOf("files", "Files", FactKind.Count, 2)], found.View.Facts);
        var files = Assert.IsType<ItemsBlock>(Assert.Single(found.View.Blocks));
        Assert.Equal("files", files.Key);
        var folder = Assert.Single(files.Items);
        Assert.Equal(["good, bye.txt", "hello.txt"], folder.Children.Select(file => file.Title));
        Assert.All(folder.Children, file => Assert.DoesNotContain(',', file.Id));
        Assert.Contains(Assert.Single(await naqel.Resolvers.ListAsync(Token), resolver => resolver.Name == "naqel").JobSettings, setting => setting is { Key: "files", Multiple: true });

        AddJobRequest Choosing(string chosen) => new(everyone) { Destination = ToDownloads, Settings = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["naqel"] = new Dictionary<string, string> { ["files"] = chosen } } };
        var chosen = await naqel.Jobs.AddAsync(Choosing(folder.Children[0].Id), Token);
        await CompletedAsync(naqel, chosen.Id);
        Assert.Equal("everyone/good, bye.txt", Assert.Single((await naqel.Jobs.GetAsync(chosen.Id, Token)).Progress.Files).Path);
        Assert.Equal(["good, bye.txt"], Directory.GetFiles(Path.Combine(Downloads, "everyone")).Select(Path.GetFileName));

        // One whose files are all gone fails, saying so, rather than completing with nothing
        var gone = await naqel.Jobs.AddAsync(Choosing("0123456789ab"), Token);
        await Eventually.Async(() => naqel.Jobs.GetAsync(gone.Id, Token).Result.State == JobState.Failed, "the job failed");
        Assert.Equal(TransferErrorKind.NotFound, (await naqel.Jobs.GetAsync(gone.Id, Token)).Error!.Kind);
    }

    [Fact]
    public async Task Each_of_what_a_link_holds_can_have_a_job_of_its_own_which_goes_where_one_for_all_puts_it()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var view = (await naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("greeting:everyone")), Token)).View!;
        var files = Assert.Single(Assert.Single(view.Blocks.OfType<ItemsBlock>()).Items).Children;

        AddJobRequest[] Each(Uri? destination) => [.. files.Select(file => new AddJobRequest(file.Link!) { Destination = destination, Folder = file.Folder, Title = file.Title })];
        async Task<JobInfo[]> DoneAsync(Uri? destination)
        {
            var added = await naqel.Jobs.AddManyAsync(Each(destination), Token);
            Assert.All(added, result => Assert.Null(result.Error));
            await Task.WhenAll(added.Select(result => CompletedAsync(naqel, result.Job!.Id)));
            return await Task.WhenAll(added.Select(result => naqel.Jobs.GetAsync(result.Job!.Id, Token)));
        }

        // Called what the list calls them until they say themselves
        var jobs = await DoneAsync(ToDownloads);
        Assert.Equal([("greeting:bye", "good, bye.txt"), ("greeting:hello", "hello.txt")], jobs.Select(job => (job.Reference.OriginalString, job.Title!)));
        Assert.All(jobs, job => Assert.Equal(new Uri("location://downloads/everyone/"), job.Destination));
        Assert.Equal(["everyone/bye.txt", "everyone/hello.txt"], Saved());

        // Also where the rules say, which are asked again once it's known what a job holds
        await RulesAsync(naqel, new DestinationRule(ToDownloads) { Types = [FileType.Document], Folder = "{type}" });
        jobs = await DoneAsync(destination: null);
        Assert.All(jobs, job => Assert.Equal(new Uri("location://downloads/Documents/everyone/"), job.Destination));
        Assert.Equal(["Documents/everyone/bye.txt", "Documents/everyone/hello.txt", "everyone/bye.txt", "everyone/hello.txt"], Saved());

        // The folder for them goes with the last one removed with its file, but not one the rules or the user chose
        await naqel.Jobs.RemoveAsync(jobs[0].Id, deleteData: true, Token);
        Assert.Equal(["Documents/everyone/hello.txt", "everyone/bye.txt", "everyone/hello.txt"], Saved());
        foreach (var job in (await naqel.Jobs.ListAsync(Token)).ToList())
        {
            await naqel.Jobs.RemoveAsync(job.Id, deleteData: true, Token);
        }
        Assert.Equal(["Documents"], Directory.GetFileSystemEntries(Downloads, "*", SearchOption.AllDirectories).Select(Path.GetFileName));

        // One without a title has none, and a folder can't lead out of the destination
        Assert.Null((await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:x")) { Destination = ToDownloads, Title = "  " }, Token)).Title);
        foreach (var folder in new[] { "../out", "/etc", "a\\b", "a//b" })
        {
            Assert.Equal("jobs.folder", await KeyOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:x")) { Destination = ToDownloads, Folder = folder }, Token)));
        }
    }

    [Fact]
    public async Task A_plugin_adds_jobs_of_its_own_which_say_so_and_hears_why_one_cant_be_added()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await naqel.Settings.SetAsync(new NaqelSettings { DefaultDestination = null, WriteMode = WriteMode.Overwrite }, Token);

        var first = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:world")) { Destination = ToDownloads, Labels = ["repeat"] }, Token);
        await CompletedAsync(naqel, first.Id);

        await Eventually.Async(() => naqel.Jobs.ListAsync(Token).Result.Count == 2, "the plugin added a job");
        var added = (await naqel.Jobs.ListAsync(Token))[1];
        await CompletedAsync(naqel, added.Id);
        Assert.Equal(("greeting:repeated", ToDownloads, WriteMode.Overwrite), (added.Reference.OriginalString, added.Destination, added.WriteMode));
        Assert.Equal(["repeated"], added.Labels);
        Assert.Equal("Naqel.TestPlugin", added.AddedBy);
        Assert.Null(first.AddedBy);
        Assert.True(File.Exists(Path.Combine(Downloads, "repeated.txt")));

        var refused = Path.Combine(Data, "plugin-data", "Naqel.TestPlugin", "refused.txt");
        await Eventually.Async(() => File.Exists(refused) && LinesOf(refused).Length == 3, "the refused ones said why");
        Assert.Equal(["TransferException", "ArgumentException", "ArgumentException"], LinesOf(refused).Select(line => line.Split(':')[0]));
        Assert.Contains("Location missing doesn't exist", LinesOf(refused)[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sites_plugin_says_how_many_jobs_run_at_once_from_it_and_others_pass_those_that_wait()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var forever = new AddJobRequest(new Uri("greeting:forever")) { Destination = ToDownloads };

        var running = await naqel.Jobs.AddAsync(forever, Token);
        var waiting = await naqel.Jobs.AddAsync(forever, Token);
        var other = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:world")) { Destination = ToDownloads }, Token);

        await CompletedAsync(naqel, other.Id);
        Assert.Equal(JobState.Queued, (await naqel.Jobs.GetAsync(waiting.Id, Token)).State);
        await naqel.Jobs.PauseAsync(running.Id, Token);
        await Eventually.Async(() => naqel.Jobs.GetAsync(waiting.Id, Token).Result.State == JobState.Transferring, "the next one runs");

        // The plugin's setting lifts its limit, at once
        await naqel.Jobs.ResumeAsync(running.Id, Token);
        Assert.Equal(JobState.Queued, (await naqel.Jobs.GetAsync(running.Id, Token)).State);
        await naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = "all at once" }, Token);
        await Eventually.Async(() => naqel.Jobs.GetAsync(running.Id, Token).Result.State == JobState.Transferring, "both run");
        await naqel.Jobs.PauseAsync(running.Id, Token);
        await naqel.Jobs.PauseAsync(waiting.Id, Token);
    }

    [Fact]
    public async Task A_job_asked_to_come_back_later_waits_saying_until_when_and_why_and_resuming_tries_it_at_once()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);

        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:later")) { Destination = ToDownloads }, Token);
        async Task<JobInfo> WaitingAsync(DateTimeOffset after)
        {
            await Eventually.Async(() => naqel.Jobs.GetAsync(job.Id, Token).Result.WaitsUntil > after, "the job waits");
            return await naqel.Jobs.GetAsync(job.Id, Token);
        }

        var waiting = await WaitingAsync(DateTimeOffset.MinValue);
        Assert.Equal((JobState.Queued, "Come back later", TimeSpan.FromHours(1)), (waiting.State, waiting.Error!.Message, waiting.Error.RetryDelay));
        Assert.InRange(waiting.WaitsUntil!.Value, DateTimeOffset.UtcNow.AddMinutes(50), DateTimeOffset.UtcNow.AddMinutes(70));

        await naqel.Jobs.ResumeAsync(job.Id, Token);
        await WaitingAsync(waiting.WaitsUntil.Value);
    }

    [Fact]
    public async Task A_running_job_shows_what_its_engine_sees_now_each_time_its_asked()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("idle:watched")) { Destination = ToDownloads }, Token);
        Assert.Equal("idle-naqel.testplugin", job.Engine);
        Assert.True(Assert.Single(await naqel.Engines.ListAsync(Token), engine => engine.Name == job.Engine).Capabilities.JobViews);
        await Eventually.Async(() => naqel.Jobs.GetAsync(job.Id, Token).Result.State == JobState.Transferring, "the job runs");

        // Its blocks, a group with a table in it, and its facts, new each time
        var view = (await naqel.Jobs.GetViewAsync(job.Id, Token)).View!;
        var group = Assert.IsType<GroupBlock>(Assert.Single(view.Blocks));
        Assert.Equal(("peers", "Peers"), (group.Key, group.Title));
        var table = Assert.IsType<TableBlock>(Assert.Single(group.Blocks));
        Assert.Equal(("peers", "No peers yet"), (table.Key, table.Empty));
        Assert.Equal([("address", FactKind.Text), ("progress", FactKind.Percent)], table.Columns.Select(column => (column.Key, column.Kind)));
        var row = Assert.Single(table.Rows);
        Assert.Equal(("one", "10.0.0.1:6881", null, 0.5), (row.Id, row.Cells[0].Text, row.Cells[0].Number, row.Cells[1].Number));
        Assert.Equal(Fact.NumberOf("asked", "Asked", FactKind.Count, 1), Assert.Single(view.Facts));
        Assert.Equal(2, Assert.Single((await naqel.Jobs.GetViewAsync(job.Id, Token)).View!.Facts).Number);

        // The links it gets its files from too, just as they are
        var links = Assert.Single(await naqel.Jobs.GetLinksAsync(job.Id, Token));
        Assert.Equal(("a.bin", "a.bin"), (links.Path, links.Name));
        Assert.Equal(("https://files.test/a.bin?key=1%2F2", true), (Assert.Single(links.Links).Link.OriginalString, links.Links[0].IsDirect));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Jobs.GetLinksAsync("nothing", Token)));

        // Naqel's own engine has none to show, and a job that isn't there is not found
        var file = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/a.txt", "content"))) { Destination = ToDownloads }, Token);
        Assert.Null((await naqel.Jobs.GetViewAsync(file.Id, Token)).View);
        var missing = await Assert.ThrowsAsync<NaqelException>(() => naqel.Jobs.GetViewAsync("nothing", Token));
        Assert.Equal((NaqelErrorCode.NotFound, "jobs.notFound"), (missing.Code, missing.Key));
        await naqel.Jobs.RemoveAsync(job.Id, cancellationToken: Token);
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Jobs.GetViewAsync(job.Id, Token)));
    }

    [Fact]
    public async Task Plugins_speak_the_language_naqels_settings_choose_from_when_it_starts_and_as_it_changes()
    {
        InstallTestPlugin();
        var locales = Path.Combine(Data, "plugins", "Naqel.TestPlugin", "locales");
        Directory.CreateDirectory(locales);
        File.WriteAllText(Path.Combine(locales, "de.json"), """{ "messages": { "greeting": "Hallo von Naqel {version}" } }""");
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);

        async Task<string> GreetingAsync(INaqel running, string folder)
        {
            var job = await running.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:localized")) { Destination = new Uri($"location://downloads/{folder}/") }, Token);
            await CompletedAsync(running, job.Id);
            return File.ReadAllText(Path.Combine(Downloads, folder, "localized.txt"));
        }

        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { Language = "de" }, Token);
        Assert.Equal("de: Hallo von Naqel 1.2.3-test", await GreetingAsync(naqel, "changed"));
        await StopAsync(naqel);

        var again = await StartAsync();
        Assert.Equal("de: Hallo von Naqel 1.2.3-test", await GreetingAsync(again, "started"));
        await again.Settings.SetAsync((await again.Settings.GetAsync(Token)) with { Language = "en-GB" }, Token);
        Assert.Equal("en-GB: Hello from Naqel 1.2.3-test, 2 files", await GreetingAsync(again, "english"));
    }

    [Fact]
    public async Task An_observer_that_fails_is_a_warning_and_fails_nothing_else()
    {
        using var warnings = new TraceWarnings();
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.failing", registry => registry.AddObserver(new FailingObserver())));
        await FolderAsync(naqel, "downloads", Downloads);

        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = ToDownloads }, Token);

        await CompletedAsync(naqel, job.Id);
        await Eventually.Async(
            () => warnings.Messages.Contains($"{typeof(FailingObserver).FullName} failed (OnEventAsync, Completed of transfer {job.Id}), which Naqel goes on without: The service couldn't be reached"),
            "the observer's failure was a warning");
    }

    private sealed class FailingObserver : IJobObserver
    {
        public Task OnEventAsync(JobEvent jobEvent, CancellationToken cancellationToken) =>
            jobEvent.Kind == JobEventKind.Completed ? throw new HttpRequestException("The service couldn't be reached") : Task.CompletedTask;
    }

    // The warnings traced while it lives, from anywhere in the process
    private sealed class TraceWarnings : System.Diagnostics.TraceListener
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _messages = new();

        public TraceWarnings() => System.Diagnostics.Trace.Listeners.Add(this);

        public IReadOnlyCollection<string> Messages => _messages;

        public override void TraceEvent(System.Diagnostics.TraceEventCache? eventCache, string source, System.Diagnostics.TraceEventType eventType, int id, string? message)
        {
            if (eventType == System.Diagnostics.TraceEventType.Warning && message != null)
            {
                _messages.Enqueue(message);
            }
        }

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
        }

        protected override void Dispose(bool disposing)
        {
            System.Diagnostics.Trace.Listeners.Remove(this);
            base.Dispose(disposing);
        }
    }

    [Fact]
    public async Task Several_jobs_are_added_in_one_step_and_one_that_cant_be_says_why()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);

        var results = await naqel.Jobs.AddManyAsync(
        [
            new AddJobRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = ToDownloads, Labels = ["docs"] },
            new AddJobRequest(new Uri("nothing://handles/this")) { Destination = ToDownloads },
            new AddJobRequest(new Uri("relative", UriKind.Relative)) { Destination = ToDownloads },
            new AddJobRequest(new Uri(WriteFile("in/b.txt", "b"))) { Destination = new Uri("location://nowhere/") },
            new AddJobRequest(new Uri(WriteFile("in/c.txt", "c"))) { Destination = ToDownloads }
        ], Token);

        Assert.Equal([null, NaqelErrorCode.UnsupportedLink, NaqelErrorCode.InvalidArgument, NaqelErrorCode.InvalidArgument, null], results.Select(result => result.Error?.Code));
        Assert.Equal("jobs.linkNotAbsolute", results[2].Error!.Key);
        Assert.Equal("nowhere", results[3].Error!.Arguments["name"]);
        Assert.All(results, result => Assert.Equal(result.Error == null, result.Job != null));
        Assert.Equal("docs", Assert.Single(results[0].Job!.Labels));
        Assert.Equal([results[0].Job!.Id, results[4].Job!.Id], (await naqel.Jobs.ListAsync(Token)).Select(job => job.Id));
        await CompletedAsync(naqel, results[0].Job!.Id);
        await CompletedAsync(naqel, results[4].Job!.Id);
        Assert.Equal("c", await File.ReadAllTextAsync(Path.Combine(Downloads, "c.txt"), Token));

        // Cancelled before they're added, none is
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            naqel.Jobs.AddManyAsync([new AddJobRequest(new Uri(WriteFile("in/d.txt", "d"))) { Destination = ToDownloads }], cancelled.Token));
        Assert.Empty(await naqel.Jobs.AddManyAsync([], Token));
        Assert.Equal(2, (await naqel.Jobs.ListAsync(Token)).Count);
    }

    [Fact]
    public async Task Several_jobs_are_paused_resumed_and_removed_in_one_step_saying_which_couldnt_be()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var results = await naqel.Jobs.AddManyAsync(
            [.. "ab".Select(name => new AddJobRequest(new Uri(WriteFile($"in/{name}.txt", $"{name}"))) { Destination = ToDownloads })], Token);
        string[] ids = [.. results.Select(result => result.Job!.Id)];
        foreach (var id in ids)
        {
            await CompletedAsync(naqel, id);
        }

        var paused = await naqel.Jobs.PauseManyAsync([ids[0], "missing"], Token);
        var resumed = await naqel.Jobs.ResumeManyAsync([ids[1]], Token);

        Assert.Equal([(ids[0], NaqelErrorCode.InvalidState), ("missing", NaqelErrorCode.NotFound)], paused.Select(failure => (failure.JobId, failure.Error.Code)));
        Assert.All(paused, failure => Assert.NotEmpty(failure.Error.Message));
        Assert.Equal([(ids[1], NaqelErrorCode.InvalidState)], resumed.Select(failure => (failure.JobId, failure.Error.Code)));

        Assert.Empty(await naqel.Jobs.RemoveManyAsync([ids[0]], cancellationToken: Token));
        Assert.True(File.Exists(Path.Combine(Downloads, "a.txt")));
        Assert.Empty(await naqel.Jobs.RemoveManyAsync([ids[1]], deleteData: true, Token));
        Assert.False(File.Exists(Path.Combine(Downloads, "b.txt")));
        Assert.Empty(await naqel.Jobs.ListAsync(Token));
        Assert.Empty(await naqel.Jobs.PauseManyAsync([], Token));
    }

    [Fact]
    public async Task What_cant_be_done_fails_with_a_code_that_says_why()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = ToDownloads }, Token);
        await CompletedAsync(naqel, job.Id);

        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Jobs.GetAsync("missing", Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Jobs.PauseAsync("missing", Token)));
        Assert.Equal(NaqelErrorCode.InvalidState, await CodeOfAsync(() => naqel.Jobs.ResumeAsync(job.Id, Token)));
        Assert.Equal(NaqelErrorCode.UnsupportedLink, await CodeOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(new Uri("nothing://handles/this")) { Destination = ToDownloads }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(new Uri("relative", UriKind.Relative)) { Destination = ToDownloads }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/b.txt", "b"))) { Destination = new Uri("location://nowhere/") }, Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Prompts.RespondAsync("missing", new PromptResponse("x"), Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Accounts.SignInAsync("nobody", cancellationToken: Token)));
    }

    [Fact]
    public async Task A_scheme_is_one_there_is()
    {
        var naqel = await StartAsync();

        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { Scheme = (ColorScheme)7 }, Token)));
        Assert.Equal(ColorScheme.Light, (await naqel.Settings.SetAsync(new NaqelSettings { Scheme = ColorScheme.Light }, Token)).Scheme);
        Assert.Equal(ColorScheme.Light, (await naqel.Settings.GetAsync(Token)).Scheme);
    }

    [Fact]
    public async Task An_error_names_its_message_and_what_it_says_so_a_ui_can_word_it()
    {
        var naqel = await StartAsync();

        var missing = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.RemoveAsync("nowhere", Token));
        var invalid = await Assert.ThrowsAsync<NaqelException>(() => naqel.Settings.SetAsync(new NaqelSettings { MaxActiveJobs = 0 }, Token));

        Assert.Equal("settings.negativeLimit", await KeyOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { MaxActiveJobsPerHost = -1 }, Token)));

        // The same in-process and through the server's API, with the English for anyone without the catalog
        Assert.Equal((NaqelErrorCode.NotFound, "locations.notFound", "nowhere"), (missing.Code, missing.Key, missing.Arguments["name"]));
        Assert.Equal("Location nowhere doesn't exist", missing.Message);
        Assert.Equal(("settings.maxActiveJobs", 0), (invalid.Key, invalid.Arguments.Count));
    }

    [Theory]
    [InlineData("")]
    [InlineData("e")]
    [InlineData("EN")]
    [InlineData("english")]
    [InlineData("en_US")]
    [InlineData("\"><script>")]
    public async Task A_language_is_a_language_tag_or_none(string language)
    {
        var naqel = await StartAsync();

        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { Language = language }, Token)));
        Assert.Equal("de-AT", (await naqel.Settings.SetAsync(new NaqelSettings { Language = "de-AT" }, Token)).Language);
        Assert.Null((await naqel.Settings.SetAsync(new NaqelSettings { Language = null }, Token)).Language);
    }

    [Fact]
    public async Task Jobs_locations_and_settings_survive_a_restart()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        // Files another engine takes continue with it unless the user says otherwise
        Assert.True((await naqel.Settings.GetAsync(Token)).StartFollowUps);
        // Reading what's saved back takes its time, so only a user who wants it has it
        Assert.False((await naqel.Settings.GetAsync(Token)).CheckSavedFiles);
        // The UI's look is the same wherever it's shown: as the system is, until it's chosen
        var defaults = await naqel.Settings.GetAsync(Token);
        Assert.Equal((ColorScheme.System, (string?)null), (defaults.Scheme, defaults.Language));
        // A file that's there is kept, the new one beside it, until the user says otherwise
        Assert.Equal(WriteMode.KeepBoth, defaults.WriteMode);
        var settings = new NaqelSettings
        {
            MaxActiveJobs = 5,
            MaxActiveJobsPerHost = 2,
            MaxBytesPerSecond = 1_000_000,
            DefaultDestination = ToDownloads,
            PluginSources = [new PluginSource("Test feed", "https://feed.test/v3/index.json"), new PluginSource("Packages", "/srv/packages") { Enabled = false }],
            StartFollowUps = false,
            CheckSavedFiles = true,
            WriteMode = WriteMode.Overwrite,
            Scheme = ColorScheme.Dark,
            Language = "ar",
        };
        await naqel.Settings.SetAsync(settings, Token);
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/a.txt", "hello"))) { Labels = ["kept"] }, Token);
        await CompletedAsync(naqel, job.Id);
        await StopAsync(naqel);

        var again = await StartAsync();

        var kept = Assert.Single(await again.Jobs.ListAsync(Token));
        Assert.Equal(job.Id, kept.Id);
        Assert.Equal(JobState.Completed, kept.State);
        Assert.Equal(["kept"], kept.Labels);
        Assert.Equal(WriteMode.Overwrite, kept.WriteMode);
        var location = Assert.Single(await again.Locations.ListAsync(Token));
        Assert.True(location.Available);
        Assert.Equal(Downloads, location.Settings["path"]);
        var back = await again.Settings.GetAsync(Token);
        Assert.Equal(settings with { PluginSources = back.PluginSources, Rules = back.Rules, ResolverOrder = back.ResolverOrder }, back);
        Assert.Equal(settings.PluginSources, back.PluginSources);
        Assert.True(File.Exists(Path.Combine(Data, "naqel.db")));
    }

    #endregion

    #region Changes that fail

    // The database refuses a setting of this key, as when its disk is full halfway
    private async Task RefuseAsync(string key)
    {
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(Data, "naqel.db")};Pooling=False");
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE TRIGGER RefuseNew BEFORE INSERT ON Settings WHEN NEW.Key = '{key}' BEGIN SELECT RAISE(ABORT, 'refused'); END;
            CREATE TRIGGER RefuseOld BEFORE UPDATE ON Settings WHEN NEW.Key = '{key}' BEGIN SELECT RAISE(ABORT, 'refused'); END;
            """;
        await command.ExecuteNonQueryAsync(Token);
    }

    [Fact]
    public async Task Settings_that_cant_be_saved_change_nothing()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await naqel.Settings.SetAsync(new NaqelSettings { MaxActiveJobs = 1, WriteMode = WriteMode.Fail }, Token);
        var before = await naqel.Settings.GetAsync(Token);
        await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("idle:one")) { Destination = ToDownloads }, Token);
        var waiting = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("idle:two")) { Destination = ToDownloads }, Token);
        // The last of them
        await RefuseAsync("scheme");

        await Assert.ThrowsAnyAsync<Exception>(() => naqel.Settings.SetAsync(before with { MaxActiveJobs = 5, WriteMode = WriteMode.Overwrite, Scheme = ColorScheme.Dark }, Token));

        var after = await naqel.Settings.GetAsync(Token);
        Assert.Equal((1, WriteMode.Fail), (after.MaxActiveJobs, after.WriteMode));
        // Nor does Naqel do as the new ones say
        await Task.Delay(100, Token);
        Assert.Equal(JobState.Queued, (await naqel.Jobs.GetAsync(waiting.Id, Token)).State);
        // Or has any of them when it starts next
        await StopAsync(naqel);
        after = await (await StartAsync()).Settings.GetAsync(Token);
        Assert.Equal((1, WriteMode.Fail, ColorScheme.System), (after.MaxActiveJobs, after.WriteMode, after.Scheme));
    }

    [Fact]
    public async Task A_plugin_whose_engine_cant_start_doesnt_keep_naqel_from_starting()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        const string plugin = "Naqel.TestPlugin";
        await naqel.Plugins.SetSettingsAsync(plugin, new Dictionary<string, string?> { ["greeting"] = "no engine" }, Token);
        await StopAsync(naqel);

        naqel = await StartAsync();

        var listed = Assert.Single(await naqel.Plugins.ListAsync(Token), listed => listed.Id == plugin);
        Assert.Equal((PluginStatus.Failed, "Its engine idle-naqel.testplugin couldn't start: Told not to start"), (listed.Status, listed.Problem));
        Assert.Equal(["naqel"], (await naqel.Engines.ListAsync(Token)).Select(engine => engine.Name));
    }

    [Fact]
    public async Task A_plugins_settings_that_cant_be_saved_change_none_of_them()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        const string plugin = "Naqel.TestPlugin";
        await RefuseAsync("fail");

        await Assert.ThrowsAnyAsync<Exception>(() => naqel.Plugins.SetSettingsAsync(plugin, new Dictionary<string, string?> { ["greeting"] = "hi", ["fail"] = "false" }, Token));

        Assert.Empty(await DatabaseColumnAsync($"SELECT Value FROM Settings WHERE Scope = '{plugin}'"));
    }

    #endregion

    #region Rules for where jobs go

    private static Task RulesAsync(INaqel naqel, params DestinationRule[] rules) => Task.Run(async () =>
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { DefaultDestination = ToDownloads, Rules = rules }, Token), Token);

    private string[] Saved() => [.. Directory.GetFiles(Downloads, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(Downloads, file).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task A_job_without_a_destination_goes_where_the_first_rule_for_it_says_once_whats_in_it_is_known()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await RulesAsync(naqel,
            new DestinationRule(ToDownloads) { Labels = ["Work"], Folder = "{label}/{type}" },
            new DestinationRule(ToDownloads) { Types = [FileType.Audio], Folder = "never", Enabled = false },
            new DestinationRule(ToDownloads) { Types = [FileType.Video, FileType.Audio], Folder = "media/{channel}" });
        await using var events = new EventRecorder(naqel);

        async Task<JobInfo> DoneAsync(string file, Uri? destination = null, params string[] labels)
        {
            var added = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/" + file, "x"))) { Destination = destination, Labels = labels }, Token);
            await CompletedAsync(naqel, added.Id);
            return await naqel.Jobs.GetAsync(added.Id, Token);
        }
        // Nothing is known of a channel, so there's no folder for it
        var film = await DoneAsync("film.MKV");
        var report = await DoneAsync("report.pdf", destination: null, "work");
        // Nothing for it, and what the user chose beats every rule
        var picture = await DoneAsync("picture.jpg");
        var chosen = await DoneAsync("song.mp3", new Uri("location://downloads/mine/"));

        Assert.Equal(["media/film.MKV", "mine/song.mp3", "picture.jpg", "Work/Documents/report.pdf"], Saved().Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(["location://downloads/media/", "location://downloads/Work/Documents/", "location://downloads/", "location://downloads/mine/"],
            new[] { film, report, picture, chosen }.Select(job => job.Destination.AbsoluteUri));
        Assert.Equal([true, true, true, false], new[] { film, report, picture, chosen }.Select(job => job.ByRules));
        // The UIs hear of where it goes as the rules say it
        await events.WaitForAsync<JobChanged>(e => e.Job.Id == film.Id && e.Kind == JobEventKind.DataChanged && e.Job.Destination == film.Destination, "it said where it goes");

        // Removed with its files, it's found where the rules had it go
        await naqel.Jobs.RemoveAsync(film.Id, deleteData: true, Token);
        Assert.DoesNotContain("media/film.MKV", Saved());
    }

    [Fact]
    public async Task A_rule_is_for_a_site_with_its_subdomains_and_the_folder_can_name_it()
    {
        var slow = new SlowResolver();
        foreach (var name in new[] { "a.bin", "b.bin", "c.bin" })
        {
            slow.Sources["/" + name] = new SlowSource("x"u8.ToArray(), name, TimeSpan.Zero);
        }
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.slow", registry => registry.AddResolver(new TransferResolver { Sources = slow })));
        await FolderAsync(naqel, "downloads", Downloads);
        await RulesAsync(naqel,
            new DestinationRule(ToDownloads) { Sites = ["https://www.Example.com/some/page"], Folder = "{site}" },
            new DestinationRule(new Uri("location://downloads/rest")) { Folder = "{site}/{year}" });

        foreach (var link in new[] { "files.example.com/a.bin", "example.com/b.bin", "notexample.com/c.bin" })
        {
            await CompletedAsync(naqel, (await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("slow://" + link)), Token)).Id);
        }

        Assert.Equal(["example.com"], (await naqel.Settings.GetAsync(Token)).Rules[0].Sites);
        Assert.Equal(["example.com/a.bin", "example.com/b.bin", $"rest/notexample.com/{DateTimeOffset.Now.Year}/c.bin"], Saved());
    }

    [Fact]
    public async Task Rules_are_checked_before_theyre_kept_and_stay_when_their_location_is_gone()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await FolderAsync(naqel, "media", Path.Combine(_temp, "media"));
        var media = new Uri("location://media/");

        Assert.Equal("settings.ruleFolder", await KeyOfAsync(() => RulesAsync(naqel, new DestinationRule(media) { Folder = "a/../b" })));
        Assert.Equal("settings.ruleName", await KeyOfAsync(() => RulesAsync(naqel, new DestinationRule(media) { Folder = "{nothing}" })));
        Assert.Equal("settings.ruleSite", await KeyOfAsync(() => RulesAsync(naqel, new DestinationRule(media) { Sites = ["not a site"] })));
        Assert.Equal("jobs.noSuchLocation", await KeyOfAsync(() => RulesAsync(naqel, new DestinationRule(new Uri("location://nowhere/")))));
        Assert.Empty((await naqel.Settings.GetAsync(Token)).Rules);

        await RulesAsync(naqel, new DestinationRule(new Uri("location://media/all")) { Folder = " films / {title}/ ", Types = [FileType.Video, FileType.Video], Labels = [" a ", "A", ""] });
        await StopAsync(naqel);
        naqel = await StartAsync();
        var rule = Assert.Single((await naqel.Settings.GetAsync(Token)).Rules);
        Assert.Equal((new Uri("location://media/all/"), "films/{title}"), (rule.Destination, rule.Folder));
        Assert.Equal([FileType.Video], rule.Types);
        Assert.Equal(["a"], rule.Labels);

        // Its location gone, other settings still change, and it can still be turned off
        await naqel.Locations.RemoveAsync("media", Token);
        await RulesAsync(naqel, rule);
        await RulesAsync(naqel, rule with { Enabled = false });
        Assert.False(Assert.Single((await naqel.Settings.GetAsync(Token)).Rules).Enabled);
    }

    [Theory]
    [InlineData("a.mkv", FileType.Video)]
    [InlineData("A.FLAC", FileType.Audio)]
    [InlineData("disk.iso", FileType.Program)]
    [InlineData("big.r01", FileType.Archive)]
    [InlineData("big.7z.001", FileType.Archive)]
    [InlineData("big.tar.gz", FileType.Archive)]
    [InlineData("noextension", FileType.Other)]
    [InlineData("odd.rxy", FileType.Other)]
    public void A_file_is_what_its_name_says(string name, FileType type) => Assert.Equal(type, FileTypes.Of(name));

    [Fact]
    public void Several_files_are_what_most_of_them_is_by_size()
    {
        Assert.Equal(FileType.Video, FileTypes.Of([new ContentFile("a.nfo", 1), new ContentFile("b.jpg", 10), new ContentFile("c.srt", 1), new ContentFile("film.mkv", 1_000)]));
        Assert.Equal(FileType.Picture, FileTypes.Of([new ContentFile("a.jpg", null), new ContentFile("b.jpg", null), new ContentFile("film.mkv", null)]));
        Assert.Null(FileTypes.Of([]));
    }

    #endregion

    #region Local files and storage locations

    [Fact]
    public async Task Without_local_files_jobs_reach_files_only_through_storage_locations()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        await FolderAsync(naqel, "inbox", Path.Combine(_temp, "in"));
        var file = WriteFile("in/a.txt", "hello");

        Assert.False((await naqel.GetInfoAsync(Token)).LocalFiles);
        Assert.Equal(NaqelErrorCode.UnsupportedLink, await CodeOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(new Uri(file)) { Destination = ToDownloads }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(new Uri("location://inbox/a.txt")) { Destination = new Uri(Downloads + Path.DirectorySeparatorChar) }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { DefaultDestination = new Uri(Downloads) }, Token)));

        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("location://inbox/a.txt")) { Destination = ToDownloads }, Token);
        await CompletedAsync(naqel, job.Id);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(Downloads, "a.txt")));
    }

    [Fact]
    public async Task Without_local_files_jobs_still_upload_to_links_something_saves_to()
    {
        var uploads = new UploadResolver();
        var naqel = await StartAsync(localFiles: false, builtIns: new BuiltInPlugin("test.upload", registry => registry.AddResolver(new TransferResolver { Targets = uploads, Role = ResolverRole.Protocol })));
        await FolderAsync(naqel, "inbox", Path.Combine(_temp, "in"));
        WriteFile("in/a.txt", "hello");
        var file = new Uri("location://inbox/a.txt");

        var job = await naqel.Jobs.AddAsync(new AddJobRequest(file) { Destination = new Uri("upload://example.test/folder/") }, Token);
        var nothing = await CodeOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(file) { Destination = new Uri("nothing://example.test/") }, Token));

        Assert.Equal(new Uri("upload://example.test/folder/"), job.Destination);
        Assert.Equal(NaqelErrorCode.UnsupportedLink, nothing);
    }

    // Takes upload: links, which is all the check before a job starts looks at
    private sealed class UploadResolver : ITargetResolver
    {
        public bool IsGone { get; set; }

        public bool CanResolve(Uri destination) => destination.Scheme == "upload" && !IsGone;

        public ValueTask<ITransferTarget> ResolveAsync(Uri destination, string relativePath, SourceInfo? info, ResolveContext context, CancellationToken cancellationToken) =>
            throw new TransferException("Uploads aren't real here", TransferErrorKind.Unsupported);
    }

    [Fact]
    public async Task A_locations_folders_are_listed_folders_first_with_what_a_job_uses_to_copy_them()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "inbox", Path.Combine(_temp, "in"));
        await FolderAsync(naqel, "downloads", Downloads);
        WriteFile("in/b.txt", "bee");
        WriteFile("in/A.txt", "a");
        WriteFile("in/photos/2026/c.jpg", "sea");

        var root = await naqel.Locations.BrowseAsync("inbox", cancellationToken: Token);
        var photos = await naqel.Locations.BrowseAsync("inbox", "photos/2026", Token);
        // A folder's content goes where the destination says, so a folder is copied into a folder of its name
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(root.Single(item => item.IsFolder).Uri) { Destination = new Uri("location://downloads/photos/") }, Token);
        await CompletedAsync(naqel, job.Id);

        Assert.Equal([("photos", true), ("A.txt", false), ("b.txt", false)], root.Select(item => (item.Name, item.IsFolder)));
        Assert.Equal((new Uri("location://inbox/photos/"), (long?)null), (root[0].Uri, root[0].Size));
        Assert.Equal((3L, new Uri("location://inbox/b.txt")), (root[2].Size, root[2].Uri));
        var picture = Assert.Single(photos);
        Assert.Equal(("photos/2026/c.jpg", new Uri("location://inbox/photos/2026/c.jpg")), (picture.Path, picture.Uri));
        Assert.Equal("sea", File.ReadAllText(Path.Combine(Downloads, "photos", "2026", "c.jpg")));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.BrowseAsync("inbox", "nothing", Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.BrowseAsync("inbox", "../elsewhere", Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.BrowseAsync("nowhere", cancellationToken: Token)));
    }

    private static async Task<string[]> NamesAsync(INaqel naqel, string name, string path = "") => [.. (await naqel.Locations.BrowseAsync(name, path, Token)).Select(item => item.Path)];

    [Fact]
    public async Task What_is_in_a_location_is_moved_and_renamed_and_the_jobs_that_saved_it_keep_up()
    {
        var naqel = await StartAsync();
        var location = await FolderAsync(naqel, "downloads", Downloads);
        Assert.Equal(new StorageAbilities { Resumable = true, ParallelParts = true, RandomAccess = true, LocalFolder = true, Copy = true, Move = true, Delete = true, Folders = true }, location.Abilities);
        WriteFile("in/a.txt", "a");
        WriteFile("in/deep/b.txt", "b");
        await FolderAsync(naqel, "inbox", Path.Combine(_temp, "in"));
        var copy = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("location://inbox/")) { Destination = new Uri("location://downloads/copy/") }, Token);
        await CompletedAsync(naqel, copy.Id);
        await using var events = new EventRecorder(naqel);

        // The folder it saved to, renamed into one made for it, then a file of it on its own
        var made = await naqel.Locations.CreateFolderAsync("downloads", "sorted", Token);
        var folder = await naqel.Locations.MoveAsync("downloads", new MoveItemRequest("copy", "sorted/2026 #1"), Token);
        var file = await naqel.Locations.MoveAsync("downloads", new MoveItemRequest("sorted/2026 #1/deep/b.txt", "c.txt"), Token);

        Assert.Equal(("sorted", true), (made.Path, made.IsFolder));
        Assert.Equal(("2026 #1", new Uri("location://downloads/sorted/2026%20%231/")), (folder.Name, folder.Uri));
        Assert.Equal(("c.txt", (long?)1), (file.Path, file.Size));
        Assert.Equal(["sorted", "c.txt"], await NamesAsync(naqel, "downloads"));
        var kept = await naqel.Jobs.GetAsync(copy.Id, Token);
        Assert.Equal(folder.Uri, kept.Destination);
        Assert.Equal([Path.Combine(Downloads, "sorted", "2026 #1", "a.txt"), Path.Combine(Downloads, "c.txt")], kept.Progress.Files.Select(each => each.Location));
        await events.WaitForAsync<JobChanged>(e => e.Job.Id == copy.Id && e.Job.Destination == folder.Uri, "it said where it is now");

        // Removed with its files after a restart, both go, and nothing else
        await StopAsync(naqel);
        File.WriteAllText(Path.Combine(Downloads, "sorted", "mine.txt"), "mine");
        naqel = await StartAsync();
        await naqel.Jobs.RemoveAsync(copy.Id, deleteData: true, Token);
        Assert.Equal(["sorted/2026 #1", "sorted/mine.txt"], await NamesAsync(naqel, "downloads", "sorted"));
        Assert.Equal(["sorted"], await NamesAsync(naqel, "downloads"));
    }

    [Fact]
    public async Task What_a_job_not_yet_completed_uses_stays_where_it_is()
    {
        var slow = new SlowResolver();
        slow.Sources["big.bin"] = new SlowSource(new byte[1024 * 1024], "big.bin", TimeSpan.FromMilliseconds(20));
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.slow", registry => registry.AddResolver(new TransferResolver { Sources = slow })));
        await FolderAsync(naqel, "downloads", Downloads);
        WriteFile("downloads/other/a.txt", "a");
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("slow:big.bin")) { Destination = new Uri("location://downloads/films/new/") }, Token);
        await Eventually.Async(() => Directory.Exists(Path.Combine(Downloads, "films", "new")), "it saves there");

        var error = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.MoveAsync("downloads", new MoveItemRequest("films", "videos"), Token));
        Assert.Equal((NaqelErrorCode.InvalidState, "locations.inUse", "1"), (error.Code, error.Key, error.Arguments!["count"]));
        Assert.Equal("locations.inUse", await KeyOfAsync(() => naqel.Locations.TrashAsync("downloads", "films/new", Token)));
        // Paused, it still goes on there; what's beside it moves
        await naqel.Jobs.PauseAsync(job.Id, Token);
        Assert.Equal("locations.inUse", await KeyOfAsync(() => naqel.Locations.TrashAsync("downloads", "films", Token)));
        await naqel.Locations.MoveAsync("downloads", new MoveItemRequest("other", "films/other"), Token);
        await naqel.Jobs.RemoveAsync(job.Id, deleteData: true, Token);
        await naqel.Locations.MoveAsync("downloads", new MoveItemRequest("films", "videos"), Token);
        Assert.True(File.Exists(Path.Combine(Downloads, "videos", "other", "a.txt")));
    }

    [Fact]
    public async Task Deleted_things_wait_in_the_trash_until_theyre_restored_or_deleted_for_good()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await FolderAsync(naqel, "backup", Path.Combine(_temp, "backup"));
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/film.mkv", "film"))) { Destination = new Uri("location://downloads/films/new/") }, Token);
        await CompletedAsync(naqel, job.Id);
        WriteFile("downloads/films/new/notes.txt", "notes");
        WriteFile("downloads/top.txt", "top");
        WriteFile("downloads/kept.txt", "kept");
        // What Naqel works on, where the location's folder is the one it was given for that
        WriteFile("downloads/.naqel-work/1/film.part", "part");
        Assert.Empty(await NamesAsync(naqel, "backup"));

        var film = await naqel.Locations.TrashAsync("downloads", "films/new/film.mkv", Token);
        var folder = await naqel.Locations.TrashAsync("downloads", "films/new", Token);
        await naqel.Locations.TrashAsync("downloads", "top.txt", Token);

        Assert.Equal(("film.mkv", "films/new/film.mkv", false, (long?)4), (film.Name, film.Path, film.IsFolder, film.Size));
        var trash = await naqel.Locations.ListTrashAsync("downloads", Token);
        Assert.Equal(["films/new", "films/new/film.mkv", "top.txt"], trash.Select(item => item.Path).Order(StringComparer.Ordinal));
        Assert.Equal(folder.Id, trash.Single(item => item.IsFolder).Id);
        // It shows nowhere else, isn't reached another way, and isn't copied with the location
        Assert.Equal(["films", "kept.txt"], await NamesAsync(naqel, "downloads"));
        Assert.Equal("locations.notAPath", await KeyOfAsync(() => naqel.Locations.BrowseAsync("downloads", ".naqel-trash", Token)));
        Assert.Equal("locations.notAPath", await KeyOfAsync(() => naqel.Locations.MoveAsync("downloads", new MoveItemRequest("films", ".Naqel-Trash/x"), Token)));
        Assert.Equal("locations.notAPath", await KeyOfAsync(() => naqel.Locations.TrashAsync("downloads", ".Naqel-Work", Token)));
        var copy = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("location://downloads/")) { Destination = new Uri("location://backup/") }, Token);
        await CompletedAsync(naqel, copy.Id);
        Assert.Equal(["backup/films", "backup/kept.txt"], Directory.GetFileSystemEntries(Path.Combine(_temp, "backup"), "*", SearchOption.AllDirectories).Select(entry => Path.GetRelativePath(_temp, entry).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Directory.Delete(Path.Combine(Downloads, ".naqel-work"), recursive: true);

        // Back where it was, also after a restart, but never over what's there now
        await StopAsync(naqel);
        naqel = await StartAsync();
        Assert.Equal("films/new", (await naqel.Locations.RestoreAsync("downloads", folder.Id, Token)).Path);
        WriteFile("downloads/films/new/film.mkv", "another");
        Assert.Equal("locations.pathExists", await KeyOfAsync(() => naqel.Locations.RestoreAsync("downloads", film.Id, Token)));
        File.Delete(Path.Combine(Downloads, "films", "new", "film.mkv"));
        await naqel.Locations.RestoreAsync("downloads", film.Id, Token);
        Assert.Equal(["films/new/film.mkv", "films/new/notes.txt"], await NamesAsync(naqel, "downloads", "films/new"));
        Assert.Equal("locations.notInTrash", await KeyOfAsync(() => naqel.Locations.RestoreAsync("downloads", film.Id, Token)));

        // Removed with its files, the job deletes its own, wherever it is
        film = await naqel.Locations.TrashAsync("downloads", "films/new/film.mkv", Token);
        await naqel.Jobs.RemoveAsync(job.Id, deleteData: true, Token);
        Assert.DoesNotContain(await naqel.Locations.ListTrashAsync("downloads", Token), item => item.Id == film.Id);

        var top = Assert.Single(await naqel.Locations.ListTrashAsync("downloads", Token));
        await naqel.Locations.TrashAsync("downloads", "films", Token);
        await naqel.Locations.DeleteTrashedAsync("downloads", top.Id, Token);
        Assert.Equal(["films"], (await naqel.Locations.ListTrashAsync("downloads", Token)).Select(item => item.Path));
        await naqel.Locations.EmptyTrashAsync("downloads", Token);
        Assert.Empty(await naqel.Locations.ListTrashAsync("downloads", Token));
        Assert.Equal(["kept.txt"], Directory.GetFileSystemEntries(Downloads).Select(Path.GetFileName));
    }

    [Fact]
    public async Task What_cant_be_done_with_a_locations_files_says_why()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        WriteFile("downloads/a.txt", "a");
        WriteFile("downloads/folder/b.txt", "b");

        Assert.Equal("locations.pathExists", await KeyOfAsync(() => naqel.Locations.MoveAsync("downloads", new MoveItemRequest("a.txt", "folder"), Token)));
        Assert.Equal("locations.intoItself", await KeyOfAsync(() => naqel.Locations.MoveAsync("downloads", new MoveItemRequest("folder", "folder/deeper"), Token)));
        Assert.Equal("locations.pathNotFound", await KeyOfAsync(() => naqel.Locations.TrashAsync("downloads", "gone.txt", Token)));
        Assert.Equal("locations.pathExists", await KeyOfAsync(() => naqel.Locations.CreateFolderAsync("downloads", "folder", Token)));
        foreach (var path in new[] { "", "/", "../out", "folder/../../out" })
        {
            Assert.Equal("locations.notAPath", await KeyOfAsync(() => naqel.Locations.TrashAsync("downloads", path, Token)));
            Assert.Equal("locations.notAPath", await KeyOfAsync(() => naqel.Locations.MoveAsync("downloads", new MoveItemRequest("a.txt", path), Token)));
        }
        // Not one of these reaches anything else, such as the location itself
        foreach (var id in new[] { "nothing", "", ".", "..", "20260101000000-1-0123abcd", "20260101000000-1-0123abcd/../.." })
        {
            Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.DeleteTrashedAsync("downloads", id, Token)));
        }
        Assert.Equal("downloads", Assert.Single(await naqel.Locations.ListAsync(Token)).Name);
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.ListTrashAsync("nowhere", Token)));
        Assert.Equal("a.txt", (await naqel.Locations.MoveAsync("downloads", new MoveItemRequest("a.txt", "a.txt"), Token)).Path);
        Assert.Equal(["folder", "a.txt"], await NamesAsync(naqel, "downloads"));
    }

    [Fact]
    public async Task A_job_moves_a_folder_to_another_location_or_says_why_it_cant()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await FolderAsync(naqel, "archive", Path.Combine(_temp, "archive"));
        WriteFile("downloads/a.txt", "a");
        WriteFile("downloads/folder/b.txt", "b");
        var folder = new Uri("location://downloads/folder/");
        Task<JobInfo> MoveAsync(Uri from, Uri? to, string within = "") => naqel.Jobs.AddAsync(new AddJobRequest(from) { Destination = to, Folder = within, Move = true }, Token);

        Assert.Equal("jobs.moveFrom", await KeyOfAsync(() => MoveAsync(ToDownloads, new Uri("location://archive/"))));
        Assert.Equal("jobs.moveFrom", await KeyOfAsync(() => MoveAsync(new Uri("location://downloads/.naqel-trash/x/"), new Uri("location://archive/"))));
        Assert.Equal("jobs.moveFrom", await KeyOfAsync(() => MoveAsync(new Uri(WriteFile("in/c.txt", "c")), ToDownloads)));
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { DefaultDestination = ToDownloads }, Token);
        Assert.Equal("jobs.moveTo", await KeyOfAsync(() => MoveAsync(folder, to: null)));
        Assert.Equal("locations.intoItself", await KeyOfAsync(() => MoveAsync(folder, folder, "deeper")));
        Assert.Equal("jobs.moveNowhere", await KeyOfAsync(() => MoveAsync(folder, ToDownloads, "folder")));
        Assert.Equal("jobs.copyIntoItself", await KeyOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(folder) { Destination = folder, Folder = "deeper" }, Token)));
        Assert.Equal("jobs.moveNowhere", await KeyOfAsync(() => MoveAsync(new Uri("location://downloads/a.txt"), ToDownloads)));

        var job = await MoveAsync(folder, new Uri("location://archive/"), "folder");
        Assert.True(job.Move);
        await CompletedAsync(naqel, job.Id);
        Assert.Equal("b", File.ReadAllText(Path.Combine(_temp, "archive", "folder", "b.txt")));
        Assert.Equal(["a.txt"], await NamesAsync(naqel, "downloads"));
        await naqel.Jobs.RemoveAsync(job.Id, deleteData: true, Token);
        Assert.Equal(["folder/b.txt"], await NamesAsync(naqel, "archive", "folder"));
    }

    [Fact]
    public async Task A_location_is_checked_before_its_added()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);

        Assert.Equal(NaqelErrorCode.AlreadyExists, await CodeOfAsync(() => FolderAsync(naqel, "downloads", _temp)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => FolderAsync(naqel, "Not A Name", _temp)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => FolderAsync(naqel, "relative", "some/folder")));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.AddAsync(new AddLocationRequest("nopath", NaqelApp.FolderKind), Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.AddAsync(new AddLocationRequest("cloud", "no-such-kind"), Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.AddAsync(new AddLocationRequest("extra", NaqelApp.FolderKind)
        {
            Settings = new Dictionary<string, string> { ["path"] = _temp, ["colour"] = "blue" }
        }, Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.RemoveAsync("missing", Token)));

        Assert.Equal(["downloads"], (await naqel.Locations.ListAsync(Token)).Select(location => location.Name));
        Assert.Equal([NaqelApp.FolderKind], (await naqel.Locations.ListKindsAsync(Token)).Select(kind => kind.Kind));
        await naqel.Locations.RemoveAsync("downloads", Token);
        Assert.Empty(await naqel.Locations.ListAsync(Token));
    }

    [Theory]
    [InlineData("Films on the NAS", "films-on-the-nas")]
    [InlineData("  Büro & Entwürfe!  ", "buro-entwurfe")]
    [InlineData("أفلام", "location")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567 more", "0123456789012345678901234567890123456789012345678901234567")]
    public async Task A_location_is_called_anything_and_its_name_in_links_is_made_from_that(string title, string name)
    {
        var naqel = await StartAsync();

        var added = await TitledAsync(naqel, title);

        Assert.Equal((title.Trim(), name, $"location://{name}/"), (added.Title, added.Name, added.Uri.ToString()));
        // Another whose name would be the same gets a number, and one called the same is refused
        Assert.Equal($"{name}-2", (await TitledAsync(naqel, name + "?")).Name);
        Assert.Equal("locations.exists", await KeyOfAsync(() => TitledAsync(naqel, title.ToUpperInvariant())));
        Assert.Equal("locations.noTitle", await KeyOfAsync(() => TitledAsync(naqel, "  ")));
        Assert.Equal("locations.noTitle", await KeyOfAsync(() => TitledAsync(naqel, null)));
    }

    [Fact]
    public async Task A_location_called_something_else_keeps_its_name_in_links()
    {
        var naqel = await StartAsync();
        var settings = new Dictionary<string, string> { ["path"] = _temp };
        // One without a title is called by its name
        Assert.Equal("media", (await FolderAsync(naqel, "media", _temp)).Title);
        await FolderAsync(naqel, "other", _temp);

        var changed = await naqel.Locations.UpdateAsync("media", new UpdateLocationRequest { Title = " Films ", Settings = settings }, Token);
        Assert.Equal(("media", "Films"), (changed.Name, changed.Title));
        // Not given, it stays; its own, in other letters, isn't another's
        Assert.Equal("Films", (await naqel.Locations.UpdateAsync("media", new UpdateLocationRequest { Settings = settings }, Token)).Title);
        Assert.Equal("FILMS", (await naqel.Locations.UpdateAsync("media", new UpdateLocationRequest { Title = "FILMS", Settings = settings }, Token)).Title);
        Assert.Equal("locations.exists", await KeyOfAsync(() => naqel.Locations.UpdateAsync("media", new UpdateLocationRequest { Title = "Other", Settings = settings }, Token)));
        Assert.Equal("locations.noTitle", await KeyOfAsync(() => naqel.Locations.UpdateAsync("media", new UpdateLocationRequest { Title = "", Settings = settings }, Token)));
        Assert.Equal(["FILMS", "other"], (await naqel.Locations.ListAsync(Token)).Select(location => location.Title).Order());

        // What goes wrong in it is said of what the user calls it
        var gone = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.TrashAsync("media", "gone.txt", Token));
        Assert.Equal("FILMS", gone.Arguments["name"]);
    }

    private Task<LocationInfo> TitledAsync(INaqel naqel, string? title) =>
        naqel.Locations.AddAsync(new AddLocationRequest(null, NaqelApp.FolderKind) { Title = title, Settings = new Dictionary<string, string> { ["path"] = _temp } }, Token);

    [Fact]
    public async Task A_location_is_changed_in_place_its_secrets_kept_unless_given_and_its_jobs_save_where_it_now_says()
    {
        var passwords = new List<string>();
        var vault = new BuiltInPlugin("test.vault", registry => registry.AddStorageKind(new StorageKind("vault", "Vault",
            [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }, new SettingDefinition("password", "Password", SettingKind.Secret) { Required = true }],
            settings =>
            {
                passwords.Add(settings["password"]);
                return new FileStorage(settings["root"]);
            })));
        var naqel = await StartAsync(builtIns: vault);
        await naqel.Locations.AddAsync(new AddLocationRequest("vault", "vault")
        {
            Settings = new Dictionary<string, string> { ["root"] = Downloads, ["password"] = "first" }
        }, Token);
        await FolderAsync(naqel, "after", _temp);
        await using var events = new EventRecorder(naqel);
        var elsewhere = Path.Combine(_temp, "elsewhere");

        // The password isn't given, so it's kept; the root changes
        var changed = await naqel.Locations.UpdateAsync("vault", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["root"] = elsewhere }
        }, Token);

        Assert.Equal(elsewhere, changed.Settings["root"]);
        Assert.Equal(["password"], changed.Secrets);
        Assert.Equal(["first", "first"], passwords);
        await events.WaitForAsync<LocationsChanged>(_ => true, "the locations changed");
        // It keeps its place in the list
        Assert.Equal(["vault", "after"], (await naqel.Locations.ListAsync(Token)).Select(location => location.Name));
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = new Uri("location://vault/") }, Token);
        await CompletedAsync(naqel, job.Id);
        Assert.True(File.Exists(Path.Combine(elsewhere, "a.txt")));
        Assert.False(File.Exists(Path.Combine(Downloads, "a.txt")));

        await naqel.Locations.UpdateAsync("vault", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["root"] = elsewhere, ["password"] = "second" }
        }, Token);
        Assert.Equal("second", passwords[^1]);
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT coalesce(Secrets, '') || Settings FROM Locations"), value => value.Contains("second", StringComparison.Ordinal));
        await StopAsync(naqel);

        passwords.Clear();
        var again = await StartAsync(builtIns: vault);
        var kept = (await again.Locations.ListAsync(Token))[0];
        Assert.Equal(elsewhere, kept.Settings["root"]);
        Assert.Equal(["second"], passwords);
    }

    [Fact]
    public async Task A_change_to_a_location_is_checked_and_one_refused_leaves_it_as_it_was()
    {
        var naqel = await StartAsync();
        var inbox = await FolderAsync(naqel, "inbox", Downloads);

        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.UpdateAsync("nowhere", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["path"] = _temp }
        }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.UpdateAsync("inbox", new UpdateLocationRequest(), Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.UpdateAsync("inbox", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["path"] = "some/folder" }
        }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.UpdateAsync("inbox", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["path"] = _temp, ["colour"] = "blue" }
        }, Token)));

        var still = Assert.Single(await naqel.Locations.ListAsync(Token));
        Assert.Equal(inbox.Settings, still.Settings);
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = new Uri("location://inbox/") }, Token);
        await CompletedAsync(naqel, job.Id);
        Assert.True(File.Exists(Path.Combine(Downloads, "a.txt")));
    }

    [Fact]
    public async Task A_kind_makes_a_locations_settings_ready_before_its_added_changed_or_tried()
    {
        var prepared = 0;
        var keyed = new BuiltInPlugin("test.keyed", registry => registry.AddStorageKind(new StorageKind("keyed", "Keyed",
            [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }, new SettingDefinition("key", "Key", SettingKind.Text)],
            settings => new FileStorage(settings["root"]))
        {
            Prepare = (settings, _) =>
            {
                prepared++;
                // A key learned where none is given, as an SFTP server's; what isn't a setting isn't kept
                return settings["root"] == "/nowhere"
                    ? throw new ArgumentException("Nothing answers at /nowhere")
                    : Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>(settings) { ["key"] = settings.GetValueOrDefault("key") is { Length: > 0 } key ? key : "learned", ["extra"] = "x" });
            }
        }));
        var naqel = await StartAsync(builtIns: keyed);

        var added = await naqel.Locations.AddAsync(new AddLocationRequest("keyed", "keyed") { Settings = new Dictionary<string, string> { ["root"] = Downloads } }, Token);
        Assert.Equal(new Dictionary<string, string> { ["root"] = Downloads, ["key"] = "learned" }, added.Settings);
        var changed = await naqel.Locations.UpdateAsync("keyed", new UpdateLocationRequest { Settings = new Dictionary<string, string> { ["root"] = _temp, ["key"] = "given" } }, Token);
        Assert.Equal(new Dictionary<string, string> { ["root"] = _temp, ["key"] = "given" }, changed.Settings);
        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.AddAsync(new AddLocationRequest("other", "keyed") { Settings = new Dictionary<string, string> { ["root"] = "/nowhere" } }, Token));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "locations.storageFailed"), (refused.Code, refused.Key));
        Assert.Contains("Nothing answers at /nowhere", refused.Message, StringComparison.Ordinal);
        Assert.Equal(3, prepared);

        await naqel.Locations.TestSettingsAsync(new TestLocationRequest("keyed") { Settings = new Dictionary<string, string> { ["root"] = Downloads } }, Token);
        Assert.Equal(4, prepared);
        Assert.Equal(["keyed"], (await naqel.Locations.ListAsync(Token)).Select(location => location.Name));
    }

    [Fact]
    public async Task A_value_the_user_has_to_confirm_is_said_before_a_location_is_added_or_tried()
    {
        var opened = 0;
        var guarded = new BuiltInPlugin("test.guarded", registry => registry.AddStorageKind(new StorageKind("guarded", "Guarded",
            [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }, new SettingDefinition("key", "Server key", SettingKind.Text)],
            settings =>
            {
                opened++;
                return new FileStorage(settings["root"]);
            })
        {
            Prepare = (settings, _) => settings.GetValueOrDefault("key") is { Length: > 0 }
                ? Task.FromResult(settings)
                : throw new SettingConfirmationException("key", "SHA256:abc", "Confirm it")
        }));
        var naqel = await StartAsync(builtIns: guarded);
        var given = new Dictionary<string, string> { ["root"] = Downloads };

        foreach (var ask in new Func<Task>[]
        {
            () => naqel.Locations.AddAsync(new AddLocationRequest("nas", "guarded") { Settings = given }, Token),
            () => naqel.Locations.TestSettingsAsync(new TestLocationRequest("guarded") { Settings = given }, Token)
        })
        {
            var asked = await Assert.ThrowsAsync<NaqelException>(ask);
            Assert.Equal((NaqelErrorCode.InvalidArgument, "locations.confirmSetting"), (asked.Code, asked.Key));
            Assert.Equal(("key", "SHA256:abc"), (asked.Arguments["setting"], asked.Arguments["value"]));
        }
        Assert.Equal(0, opened);
        Assert.Empty(await naqel.Locations.ListAsync(Token));

        given["key"] = "SHA256:abc";
        Assert.Equal("SHA256:abc", (await naqel.Locations.AddAsync(new AddLocationRequest("nas", "guarded") { Settings = given }, Token)).Settings["key"]);
    }

    [Fact]
    public async Task A_locations_secrets_never_go_to_another_server_than_they_were_given_for()
    {
        var used = new List<string>();
        var remote = new BuiltInPlugin("test.remote", registry => registry.AddStorageKind(new StorageKind("remote", "Remote",
        [
            new SettingDefinition("url", "URL", SettingKind.Text) { Required = true, IsAddress = true },
            new SettingDefinition("port", "Port", SettingKind.Number) { Default = "22", IsAddress = true },
            new SettingDefinition("password", "Password", SettingKind.Secret)
        ], settings =>
        {
            used.Add($"{settings["url"]} {settings.GetValueOrDefault("password") ?? "none"}");
            return new FileStorage(Downloads);
        })));
        var naqel = await StartAsync(builtIns: remote);
        static Dictionary<string, string> At(string url, params (string Key, string Value)[] more) => new(more.Select(each => KeyValuePair.Create(each.Key, each.Value))) { ["url"] = url };
        await naqel.Locations.AddAsync(new AddLocationRequest("dav", "remote") { Settings = At("https://nas.test/dav", ("password", "s3cret")) }, Token);

        // Another folder of the same server, however it's written, keeps it
        await naqel.Locations.UpdateAsync("dav", new UpdateLocationRequest { Settings = At("https://NAS.test:443/other", ("port", "22")) }, Token);
        Assert.Equal("https://NAS.test:443/other s3cret", used[^1]);

        used.Clear();
        foreach (var elsewhere in new[] { At("https://evil.test/dav"), At("http://nas.test/dav"), At("https://nas.test:8443/dav"), At("https://nas.test/dav", ("port", "2222")) })
        {
            Assert.Equal("settings.secretAgain", await KeyOfAsync(() => naqel.Locations.UpdateAsync("dav", new UpdateLocationRequest { Settings = elsewhere }, Token)));
            Assert.Equal("settings.secretAgain", await KeyOfAsync(() => naqel.Locations.TestSettingsAsync(new TestLocationRequest("remote") { Name = "dav", Settings = elsewhere }, Token)));
        }
        Assert.Empty(used);

        // Given again, or given as none, it goes there
        await naqel.Locations.UpdateAsync("dav", new UpdateLocationRequest { Settings = At("https://new.test/dav", ("password", "another")) }, Token);
        var without = await naqel.Locations.UpdateAsync("dav", new UpdateLocationRequest { Settings = At("https://newer.test/dav", ("password", "")) }, Token);
        Assert.Equal(["https://new.test/dav another", "https://newer.test/dav none"], used);
        Assert.Empty(without.Secrets);
    }

    [Fact]
    public async Task An_entrys_secrets_never_go_to_another_server_than_they_were_given_for()
    {
        var sent = new List<string>();
        var hooks = new BuiltInPlugin("test.hooks", registry =>
        {
            registry.AddEntryKind(new EntryKind("hook", "Hook",
            [
                new SettingDefinition("url", "URL", SettingKind.Text) { Required = true, IsAddress = true },
                new SettingDefinition("signs", "Signs", SettingKind.Boolean) { Default = "true" },
                new SettingDefinition("token", "Token", SettingKind.Secret) { VisibleWhen = new SettingCondition("signs", ["true"]) }
            ]));
            registry.AddAction(new PluginAction("test", "Test") { EntryKind = "hook" }, (values, _) =>
            {
                sent.Add($"{values["url"]} {values.GetValueOrDefault("token")}");
                return Task.FromResult("Sent");
            });
        });
        var naqel = await StartAsync(builtIns: hooks);
        var hook = await naqel.Plugins.AddEntryAsync("test.hooks", new AddPluginEntryRequest("hook", "Mine")
        {
            Settings = new Dictionary<string, string> { ["url"] = "https://hooks.test/a", ["token"] = "s3cret" }
        }, Token);

        var elsewhere = new Dictionary<string, string> { ["url"] = "https://evil.test/a" };
        Assert.Equal("settings.secretAgain", await KeyOfAsync(() => naqel.Plugins.RunActionAsync("test.hooks", "test", new RunPluginActionRequest { EntryKind = "hook", EntryId = hook.Id, Settings = elsewhere }, Token)));
        Assert.Equal("settings.secretAgain", await KeyOfAsync(() => naqel.Plugins.UpdateEntryAsync("test.hooks", hook.Id, new UpdatePluginEntryRequest("Mine") { Settings = elsewhere }, Token)));
        Assert.Empty(sent);

        await naqel.Plugins.RunActionAsync("test.hooks", "test", new RunPluginActionRequest { EntryKind = "hook", EntryId = hook.Id, Settings = new Dictionary<string, string> { ["url"] = "https://hooks.test/b" } }, Token);
        Assert.Equal(["https://hooks.test/b s3cret"], sent);
        // Where the token no longer applies, it's gone, so there's none to give again
        var unsigned = await naqel.Plugins.UpdateEntryAsync("test.hooks", hook.Id, new UpdatePluginEntryRequest("Mine") { Settings = new Dictionary<string, string>(elsewhere) { ["signs"] = "false" } }, Token);
        Assert.Empty(unsigned.Secrets);
    }

    [Fact]
    public async Task A_location_whose_kind_is_gone_cant_be_changed()
    {
        var vault = new BuiltInPlugin("test.vault", registry => registry.AddStorageKind(new StorageKind("vault", "Vault",
            [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }], settings => new FileStorage(settings["root"]))));
        var naqel = await StartAsync(builtIns: vault);
        await naqel.Locations.AddAsync(new AddLocationRequest("vault", "vault") { Settings = new Dictionary<string, string> { ["root"] = Downloads } }, Token);
        await StopAsync(naqel);

        var without = await StartAsync();

        Assert.Equal(NaqelErrorCode.InvalidState, await CodeOfAsync(() => without.Locations.UpdateAsync("vault", new UpdateLocationRequest
        {
            Settings = new Dictionary<string, string> { ["root"] = _temp }
        }, Token)));
        Assert.Equal(Downloads, Assert.Single(await without.Locations.ListAsync(Token)).Settings["root"]);
    }

    [Fact]
    public async Task A_kept_location_is_tried_by_listing_it_and_writing_a_file_it_deletes_again()
    {
        var naqel = await StartAsync();
        await FolderAsync(naqel, "inbox", Downloads);
        WriteFile("downloads/a.txt", "a");
        // A folder that isn't there yet is made by the first file saved, as by the test's
        await FolderAsync(naqel, "later", Path.Combine(_temp, "later"));
        await FolderAsync(naqel, "file", WriteFile("not-a-folder", "x"));

        Assert.True((await naqel.Locations.TestAsync("inbox", Token)).Written);
        Assert.True((await naqel.Locations.TestAsync("later", Token)).Written);
        var failed = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.TestAsync("file", Token));

        Assert.Equal((NaqelErrorCode.Failed, "locations.writeFailed"), (failed.Code, failed.Key));
        Assert.Equal(["a.txt"], Directory.GetFileSystemEntries(Downloads).Select(Path.GetFileName));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_temp, "later")));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.TestAsync("nowhere", Token)));
    }

    [Fact]
    public async Task Settings_are_tried_before_theyre_kept_with_a_changed_locations_secrets_where_none_are_given()
    {
        var vault = new BuiltInPlugin("test.vault", registry =>
        {
            registry.AddStorageKind(new StorageKind("vault", "Vault",
                [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }, new SettingDefinition("password", "Password", SettingKind.Secret) { Required = true }],
                settings => settings["password"] == "right" ? new FileStorage(settings["root"]) : throw new ArgumentException("The vault refused the password")));
            registry.AddStorageKind(new StorageKind("shelf", "Shelf", [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }],
                settings => new ReadOnlyStorage(new FileStorage(settings["root"]))));
            registry.AddStorageKind(new StorageKind("broken", "Broken", [], _ => new ReadOnlyStorage(new FileStorage(Path.GetTempPath()), broken: true)));
        });
        var naqel = await StartAsync(builtIns: vault);
        var vaultSettings = new Dictionary<string, string> { ["root"] = Downloads, ["password"] = "right" };
        await naqel.Locations.AddAsync(new AddLocationRequest("vault", "vault") { Settings = vaultSettings }, Token);

        Assert.True((await naqel.Locations.TestSettingsAsync(new TestLocationRequest("vault") { Settings = vaultSettings }, Token)).Written);
        // The password is the location's, as none is given
        Assert.True((await naqel.Locations.TestSettingsAsync(new TestLocationRequest("vault") { Name = "vault", Settings = new Dictionary<string, string> { ["root"] = _temp } }, Token)).Written);
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.TestSettingsAsync(new TestLocationRequest("vault")
        {
            Settings = new Dictionary<string, string> { ["root"] = Downloads, ["password"] = "wrong" }
        }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Locations.TestSettingsAsync(new TestLocationRequest("vault") { Settings = new Dictionary<string, string> { ["root"] = Downloads } }, Token)));
        // A storage that can't delete isn't written to
        Assert.False((await naqel.Locations.TestSettingsAsync(new TestLocationRequest("shelf") { Settings = new Dictionary<string, string> { ["root"] = Downloads } }, Token)).Written);
        var broken = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.TestSettingsAsync(new TestLocationRequest("broken"), Token));
        Assert.Equal((NaqelErrorCode.Failed, "locations.readFailed"), (broken.Code, broken.Key));
        Assert.Contains("The shelf fell over", broken.Message, StringComparison.Ordinal);
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.TestSettingsAsync(new TestLocationRequest("vault") { Name = "nowhere" }, Token)));
        Assert.Empty(Directory.GetFileSystemEntries(Downloads));
        Assert.Empty(Directory.GetFiles(_temp));
    }

    [Fact]
    public async Task A_location_whose_kind_is_gone_cant_be_tried()
    {
        var vault = new BuiltInPlugin("test.vault", registry => registry.AddStorageKind(new StorageKind("vault", "Vault",
            [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }], settings => new FileStorage(settings["root"]))));
        var naqel = await StartAsync(builtIns: vault);
        await naqel.Locations.AddAsync(new AddLocationRequest("vault", "vault") { Settings = new Dictionary<string, string> { ["root"] = Downloads } }, Token);
        await StopAsync(naqel);

        var without = await StartAsync();

        Assert.Equal(NaqelErrorCode.InvalidState, await CodeOfAsync(() => without.Locations.TestAsync("vault", Token)));
        Assert.Equal(NaqelErrorCode.InvalidState, await CodeOfAsync(() => without.Locations.GetDetailsAsync("vault", Token)));
    }

    [Fact]
    public async Task A_locations_room_is_what_its_storage_says_nothing_where_it_cant_and_why_where_asking_fails()
    {
        var scales = new BuiltInPlugin("test.scales", registry =>
        {
            registry.AddStorageKind(new StorageKind("quota", "Quota", [], _ => new MeasuredStorage(new StorageDetails { Path = "/films", Backend = "nas:/films", BackendType = "nfs4", Available = 5_000, Total = 8_000 })));
            registry.AddStorageKind(new StorageKind("unlimited", "Unlimited", [], _ => new MeasuredStorage(new StorageDetails())));
            registry.AddStorageKind(new StorageKind("tipped", "Tipped", [], _ => new MeasuredStorage(new StorageDetails(), broken: true)));
            registry.AddStorageKind(new StorageKind("shelf", "Shelf", [], _ => new ReadOnlyStorage(new FileStorage(Downloads))));
        });
        var naqel = await StartAsync(builtIns: scales);
        foreach (var kind in new[] { "quota", "unlimited", "tipped", "shelf" })
        {
            await naqel.Locations.AddAsync(new AddLocationRequest(kind, kind), Token);
        }
        await FolderAsync(naqel, "inbox", Downloads);

        Assert.Equal(new LocationDetails { Available = 5_000, Total = 8_000, Path = "/films", Backend = "nas:/films", BackendType = "nfs4" }, await naqel.Locations.GetDetailsAsync("quota", Token));
        Assert.Equal(new LocationDetails(), await naqel.Locations.GetDetailsAsync("unlimited", Token));
        Assert.Equal(new LocationDetails(), await naqel.Locations.GetDetailsAsync("shelf", Token));
        // A folder's is its disk's
        var downloads = await naqel.Locations.GetDetailsAsync("inbox", Token);
        Assert.Equal((await new FileStorage(Downloads).GetDetailsAsync(Token)).Total, downloads.Total);
        Assert.Equal(Path.GetFullPath(Downloads), downloads.Path);
        Assert.NotNull(downloads.BackendType);
        Assert.NotNull(downloads.Available);
        var tipped = await Assert.ThrowsAsync<NaqelException>(() => naqel.Locations.GetDetailsAsync("tipped", Token));
        Assert.Equal((NaqelErrorCode.Failed, "locations.detailsFailed"), (tipped.Code, tipped.Key));
        Assert.Contains("The scales tipped over", tipped.Message, StringComparison.Ordinal);
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.GetDetailsAsync("nowhere", Token)));
    }

    // A storage that says how much room it has, or fails to
    private sealed class MeasuredStorage(StorageDetails details, bool broken = false) : IStorage, IStorageDetails
    {
        private readonly FileStorage _inner = new(Path.GetTempPath());

        public StorageCapabilities Capabilities => _inner.Capabilities;

        public Task<StorageDetails> GetDetailsAsync(CancellationToken cancellationToken) =>
            broken ? throw new TransferException("The scales tipped over", TransferErrorKind.Network) : Task.FromResult(details);

        public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) => _inner.GetAsync(path, cancellationToken);

        public IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, CancellationToken cancellationToken) => _inner.ListAsync(folder, recursive, cancellationToken);

        public ITransferSource OpenRead(StorageItem file) => _inner.OpenRead(file);

        public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => _inner.OpenWrite(path, mode, info);
    }

    // A storage that reads only, or can't even do that
    private sealed class ReadOnlyStorage(IStorage inner, bool broken = false) : IStorage
    {
        public StorageCapabilities Capabilities => inner.Capabilities;

        public Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken) =>
            broken ? throw new TransferException("The shelf fell over", TransferErrorKind.Network) : inner.GetAsync(path, cancellationToken);

        public IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, CancellationToken cancellationToken) => inner.ListAsync(folder, recursive, cancellationToken);

        public ITransferSource OpenRead(StorageItem file) => inner.OpenRead(file);

        public ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info) => inner.OpenWrite(path, mode, info);
    }

    [Fact]
    public async Task A_location_whose_kind_is_gone_stays_listed_as_unavailable_and_comes_back_with_its_plugin_and_secrets()
    {
        string? password = null;
        var vault = new BuiltInPlugin("test.vault", registry => registry.AddStorageKind(new StorageKind("vault", "Vault",
            [new SettingDefinition("root", "Root", SettingKind.Text) { Required = true }, new SettingDefinition("password", "Password", SettingKind.Secret) { Required = true }],
            settings =>
            {
                password = settings["password"];
                return new FileStorage(settings["root"]);
            })));
        var naqel = await StartAsync(builtIns: vault);
        // Each kind says whose catalogs word it: Naqel's own folder none
        Assert.Equal([(NaqelApp.FolderKind, null), ("vault", "test.vault")], (await naqel.Locations.ListKindsAsync(Token)).Select(kind => (kind.Kind, kind.PluginId)).Order());
        var added = await naqel.Locations.AddAsync(new AddLocationRequest("vault", "vault")
        {
            Settings = new Dictionary<string, string> { ["root"] = Downloads, ["password"] = "pa55word" }
        }, Token);
        Assert.Equal(["root"], added.Settings.Keys);
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT coalesce(Secrets, '') || Settings FROM Locations"), value => value.Contains("pa55word", StringComparison.Ordinal));
        await StopAsync(naqel);

        var without = await StartAsync();
        var gone = Assert.Single(await without.Locations.ListAsync(Token));
        Assert.False(gone.Available);
        Assert.Contains("vault", gone.Problem, StringComparison.Ordinal);
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => without.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/a.txt", "a"))) { Destination = new Uri("location://vault/") }, Token)));
        await StopAsync(without);

        password = null;
        var back = await StartAsync(builtIns: vault);
        Assert.True(Assert.Single(await back.Locations.ListAsync(Token)).Available);
        Assert.Equal("pa55word", password);
        var job = await back.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("in/b.txt", "b"))) { Destination = new Uri("location://vault/") }, Token);
        await CompletedAsync(back, job.Id);
    }

    [Fact]
    public async Task The_plugins_translations_are_served_for_a_language_from_their_catalogs_by_plugin_id()
    {
        InstallTestPlugin();
        var locales = Path.Combine(Data, "plugins", "Naqel.TestPlugin", "locales");
        Directory.CreateDirectory(locales);
        File.WriteAllText(Path.Combine(locales, "de.json"), """{ "settings": { "greeting": { "title": "Gruß", "description": "Was {name} sagt" } } }""");
        // A catalog that isn't one is left out, and the plugin shows in its English there
        File.WriteAllText(Path.Combine(locales, "fr.json"), "[\"not a catalog\"]");
        var naqel = await StartAsync();

        var german = await naqel.Plugins.GetTranslationsAsync("de-AT", Token);

        var translations = Assert.Single(german);
        Assert.Equal("Naqel.TestPlugin", translations.Key);
        Assert.Equal(new Dictionary<string, string> { ["settings.greeting.title"] = "Gruß", ["settings.greeting.description"] = "Was {name} sagt" }, translations.Value);
        Assert.Empty(await naqel.Plugins.GetTranslationsAsync("fr", Token));
        Assert.Empty(await naqel.Plugins.GetTranslationsAsync("ar", Token));
    }

    [Fact]
    public async Task A_location_whose_share_isnt_mounted_keeps_transfers_waiting_and_saves_nothing_below_until_its_used_without()
    {
        WriteFile("in/a.txt", "content");
        var naqel = await StartAsync();
        await FolderAsync(naqel, "in", Path.Combine(_temp, "in"));
        await naqel.Locations.AddAsync(new AddLocationRequest("nas", NaqelApp.FolderKind) { Title = "Films", Settings = new Dictionary<string, string> { ["path"] = Downloads } }, Token);
        Assert.Null((await naqel.Locations.GetDetailsAsync("nas", Token)).Missing);
        await StopAsync(naqel);
        // It was on a share when Naqel last saw it, which this folder isn't on
        var was = JsonSerializer.Serialize(new FolderMounts.HeldBy(new FileStorage(Downloads).Root, "/mnt/nas", "nas:/films", "nfs4", Apart: true));
        Assert.Single(await DatabaseColumnAsync($"UPDATE Settings SET Value = '{was}' WHERE Scope = 'naqel.mounts' AND Key = 'nas' RETURNING Key"));

        naqel = await StartAsync();
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("location://in/a.txt")) { Destination = new Uri("location://nas/") }, Token);
        await Eventually.Async(() => naqel.Jobs.GetAsync(job.Id, Token).Result.Error != null, "the job says what it waits for");

        var waiting = await naqel.Jobs.GetAsync(job.Id, Token);
        Assert.Equal((JobState.Queued, null, "naqel.locations.missing"), (waiting.State, waiting.WaitsUntil, waiting.Error!.Key));
        Assert.Equal("Location Films is unavailable: nas:/films isn't mounted", waiting.Error.Message);
        Assert.Equal(new Dictionary<string, string> { ["backend"] = "nas:/films", ["name"] = "Films" }, waiting.Error.Arguments);
        var details = await naqel.Locations.GetDetailsAsync("nas", Token);
        Assert.Equal(("nas:/films", false, null), (details.Missing, details.Silent, details.Available));
        Assert.Equal("locations.missing", await KeyOfAsync(() => naqel.Locations.BrowseAsync("nas", cancellationToken: Token)));
        Assert.Equal("locations.missing", await KeyOfAsync(() => naqel.Locations.TestAsync("nas", Token)));
        Assert.False(Directory.Exists(Downloads));

        // The user goes on with the folder as it is
        details = await naqel.Locations.UseWithoutMountAsync("nas", Token);

        Assert.Null(details.Missing);
        Assert.NotNull(details.Available);
        await CompletedAsync(naqel, job.Id);
        Assert.Equal("content", await File.ReadAllTextAsync(Path.Combine(Downloads, "a.txt"), Token));
    }

    #endregion

    #region The work folder

    // An engine that works in a folder, as yt-dlp does, whose jobs go on after a restart
    private readonly FakeEngine _videos = new("videos", "video") { Needs = StorageNeeds.LocalFolder };

    private BuiltInPlugin Videos => new("test.videos", registry => registry.AddEngine(_videos));

    private string Work => Path.Combine(Data, "work");

    // What each Naqel has a folder of its own in, in a work folder the user names
    private const string NaqelsOwn = ".naqel-work";

    private static async Task<string> VideoAsync(INaqel naqel) =>
        (await naqel.Jobs.AddAsync(new AddJobRequest(new Uri($"video:{Guid.NewGuid():N}")) { Destination = ToDownloads }, Token)).Id;

    // Where a video's job works, with what it has written there
    private async Task<string> DownloadAsync(string job)
    {
        await Eventually.Async(() => _videos.Jobs.Any(each => each.Request.JobId == job), "the engine has the job");
        var files = await _videos.Host!.OpenFilesAsync(_videos.Job(job).Request, Token);
        using (await files.ReserveAsync(4, Token))
        {
            await File.WriteAllTextAsync(Path.Combine(files.WorkFolder, "part"), "part", Token);
        }
        return files.WorkFolder;
    }

    [Fact]
    public async Task Another_work_folder_is_tried_and_kept_for_new_transfers_while_those_before_finish_where_they_are()
    {
        var disk = Path.Combine(_temp, "disk");
        var others = Directory.CreateDirectory(Path.Combine(disk, NaqelsOwn, "another"));
        var naqel = await StartAsync(builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);
        var info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((Work, WorkFolderSource.Default, 10_000_000_000, 0, null), (info.Path, info.Source, info.Limit, info.Used, info.Problem));
        Assert.Equal((Work, 10_000_000_000), (info.StartedWith, info.LimitStartedWith));
        Assert.True(info.Available > 0 && info.Total >= info.Available);
        var first = await VideoAsync(naqel);
        Assert.Equal(Path.Combine(Work, first), await DownloadAsync(first));

        var tried = await naqel.Settings.TestWorkFolderAsync(disk + Path.DirectorySeparatorChar, Token);

        Assert.Equal((disk, null), (tried.Path, tried.Missing));
        Assert.True(tried.Available > 0 && tried.Total >= tried.Available);
        Assert.Equal([others.FullName], Directory.GetFileSystemEntries(disk, "*", SearchOption.AllDirectories).Where(path => Path.GetFileName(path) != NaqelsOwn));

        var kept = await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { WorkFolder = disk + Path.DirectorySeparatorChar, WorkFolderLimit = 1000 }, Token);

        Assert.Equal((disk, 1000), (kept.WorkFolder, kept.WorkFolderLimit));
        info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((disk, WorkFolderSource.Settings, 1000, 0), (info.Path, info.Source, info.Limit, info.Used));
        Assert.Equal((Work, 10_000_000_000), (info.StartedWith, info.LimitStartedWith));
        var second = await VideoAsync(naqel);
        var there = await DownloadAsync(second);
        // In a folder of this Naqel's own, beside the other's
        Assert.Equal((Path.Combine(disk, NaqelsOwn), second), (Path.GetDirectoryName(Path.GetDirectoryName(there)), Path.GetFileName(there)));
        Assert.Equal(4, (await naqel.Settings.GetWorkFolderAsync(Token)).Used);

        // After a restart each goes on where it is
        await StopAsync(naqel);
        naqel = await StartAsync(builtIns: Videos);
        Assert.Equal(Path.Combine(Work, first), await DownloadAsync(first));
        Assert.Equal(there, await DownloadAsync(second));
        await naqel.Jobs.RemoveAsync(first, cancellationToken: Token);
        await Eventually.Async(() => !Directory.Exists(Work), "the one before is deleted with the last that used it");

        // Back to the one it had
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { WorkFolder = null, WorkFolderLimit = null }, Token);
        info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((Work, WorkFolderSource.Default, 10_000_000_000), (info.Path, info.Source, info.Limit));
        await naqel.Jobs.RemoveAsync(second, cancellationToken: Token);
        await Eventually.Async(() => !Directory.Exists(Path.GetDirectoryName(there)), "what's this Naqel's there is gone");
        Assert.True(others.Exists);
        await naqel.Locations.RemoveAsync("downloads", Token);
        await StopAsync(naqel);
        await StartAsync(builtIns: Videos);
        Assert.Equal(["[]"], await DatabaseColumnAsync("SELECT Value FROM Settings WHERE Key = 'workFolders'"));
        Assert.Empty(await DatabaseColumnAsync("SELECT Value FROM Settings WHERE Scope = 'naqel.workFolderMounts'"));
    }

    [Fact]
    public async Task When_the_work_folder_is_used_is_as_it_was_started_until_its_chosen_and_holds_at_once()
    {
        var naqel = await StartAsync(builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);
        var video = await VideoAsync(naqel);
        await DownloadAsync(video);
        var files = await _videos.Host!.OpenFilesAsync(_videos.Job(video).Request, Token);
        var before = await naqel.Settings.GetAsync(Token);
        var info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((null, WorkFolderUse.WhenNeeded, WorkFolderUse.WhenNeeded, false), (before.WorkFolderUse, info.Use, info.UseStartedWith, files.PrefersWorkFolder));

        await naqel.Settings.SetAsync(before with { WorkFolderUse = WorkFolderUse.WhenThereIsRoom }, Token);

        info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((WorkFolderUse.WhenThereIsRoom, WorkFolderUse.WhenNeeded, true), (info.Use, info.UseStartedWith, files.PrefersWorkFolder));
        Assert.Equal("settings.workFolderUse", await KeyOfAsync(() => naqel.Settings.SetAsync(before with { WorkFolderUse = (WorkFolderUse)7 }, Token)));

        // It's kept, also where Naqel is started with another
        await StopAsync(naqel);
        naqel = await StartAsync(builtIns: Videos);
        Assert.Equal(WorkFolderUse.WhenThereIsRoom, (await naqel.Settings.GetWorkFolderAsync(Token)).Use);
        await DownloadAsync(video);
        Assert.True((await _videos.Host!.OpenFilesAsync(_videos.Job(video).Request, Token)).PrefersWorkFolder);
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { WorkFolderUse = null }, Token);
        Assert.Equal(WorkFolderUse.WhenNeeded, (await naqel.Settings.GetWorkFolderAsync(Token)).Use);
    }

    [Fact]
    public async Task What_goes_to_a_folder_of_this_computer_is_worked_on_there_whatever_the_limit_and_leaves_nothing()
    {
        var naqel = await StartAsync(workFolder: null, workFolderLimit: 5, builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);
        // Before there's anything there
        var first = await VideoAsync(naqel);
        Assert.Equal(Path.Combine(Work, first), await DownloadAsync(first));
        Directory.CreateDirectory(Downloads);

        var second = await VideoAsync(naqel);
        var there = await DownloadAsync(second);

        Assert.Equal((Path.Combine(Downloads, NaqelsOwn), second), (Path.GetDirectoryName(Path.GetDirectoryName(there)), Path.GetFileName(there)));
        Assert.Empty(await naqel.Locations.BrowseAsync("downloads", cancellationToken: Token));
        var files = await _videos.Host!.OpenFilesAsync(_videos.Job(second).Request, Token);
        (await files.ReserveAsync(1000, Token)).Dispose();
        Assert.Equal(4, (await naqel.Settings.GetWorkFolderAsync(Token)).Used);

        // After a restart each goes on where it is, also once the user does without the share it was on
        await StopAsync(naqel);
        var was = JsonSerializer.Serialize(new FolderMounts.HeldBy(new FileStorage(Downloads).Root, "/mnt/nas", "nas:/films", "nfs4", Apart: true));
        Assert.Equal(2, (await DatabaseColumnAsync($"UPDATE Settings SET Value = '{was}' WHERE Scope IN ('naqel.mounts', 'naqel.workFolderMounts') RETURNING Key")).Count);
        naqel = await StartAsync(builtIns: Videos);
        Assert.Equal("naqel.locations.missing", (await WaitingAsync(naqel, second)).Error!.Key);
        await naqel.Locations.UseWithoutMountAsync("downloads", Token);
        Assert.Equal(Path.Combine(Work, first), await DownloadAsync(first));
        Assert.Equal(there, await DownloadAsync(second));
        await naqel.Jobs.RemoveAsync(first, cancellationToken: Token);
        await naqel.Jobs.RemoveAsync(second, cancellationToken: Token);
        await Eventually.Async(() => !Directory.Exists(Path.Combine(Downloads, NaqelsOwn)), "nothing is left there");
        await StopAsync(naqel);
        await StartAsync(builtIns: Videos);
        Assert.Equal(["[]"], await DatabaseColumnAsync("SELECT Value FROM Settings WHERE Key = 'workFolders'"));
    }

    [Fact]
    public async Task A_work_folder_that_cant_be_used_isnt_kept()
    {
        var naqel = await StartAsync();
        var (gone, file, taken) = (Path.Combine(_temp, "gone"), WriteFile("file", ""), Path.Combine(_temp, "taken"));
        // Naqel can't make its own folder there
        WriteFile(Path.Combine("taken", NaqelsOwn), "");
        var before = await naqel.Settings.GetAsync(Token);

        foreach (var (path, key) in new[] { ("work", "workFolder.notAPath"), ("", "workFolder.notAPath"), (gone, "workFolder.notFound"), (file, "workFolder.notFound"), (taken, "workFolder.failed") })
        {
            Assert.Equal(key, await KeyOfAsync(() => naqel.Settings.TestWorkFolderAsync(path, Token)));
            Assert.Equal(key, await KeyOfAsync(() => naqel.Settings.SetAsync(before with { WorkFolder = path }, Token)));
        }
        Assert.Equal("settings.negativeLimit", await KeyOfAsync(() => naqel.Settings.SetAsync(before with { WorkFolderLimit = -1 }, Token)));

        Assert.False(Directory.Exists(gone));
        Assert.Null((await naqel.Settings.GetAsync(Token)).WorkFolder);
        Assert.Equal(WorkFolderSource.Default, (await naqel.Settings.GetWorkFolderAsync(Token)).Source);
    }

    [Fact]
    public async Task The_work_folder_its_started_with_is_used_at_once_until_the_user_sets_another()
    {
        var (disk, another) = (Directory.CreateDirectory(Path.Combine(_temp, "disk")).FullName, Directory.CreateDirectory(Path.Combine(_temp, "another")).FullName);
        var naqel = await StartAsync(disk, 500, builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);

        var info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((disk, WorkFolderSource.Configuration, 500, disk, 500), (info.Path, info.Source, info.Limit, info.StartedWith, info.LimitStartedWith));
        Assert.Null((await naqel.Settings.GetAsync(Token)).WorkFolder);
        Assert.StartsWith(disk, await DownloadAsync(await VideoAsync(naqel)), StringComparison.Ordinal);

        // Another limit for the same, and another folder, which has none of its own
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { WorkFolderLimit = 0 }, Token);
        info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((disk, WorkFolderSource.Configuration, null, 500), (info.Path, info.Source, info.Limit, info.LimitStartedWith));
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { WorkFolder = another, WorkFolderLimit = null }, Token);
        info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((another, WorkFolderSource.Settings, null, disk), (info.Path, info.Source, info.Limit, info.StartedWith));
        await StopAsync(naqel);

        // It's the user's, whatever Naqel is started with
        naqel = await StartAsync(workFolder: null, workFolderLimit: null, builtIns: Videos);
        Assert.Equal((another, Work), ((await naqel.Settings.GetWorkFolderAsync(Token)).Path, (await naqel.Settings.GetWorkFolderAsync(Token)).StartedWith));
    }

    [Fact]
    public async Task Transfers_wait_for_a_work_folder_that_isnt_there_which_naqel_doesnt_make()
    {
        var disk = Path.Combine(_temp, "disk");
        var naqel = await StartAsync(disk, null, builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);

        var waiting = await WaitingAsync(naqel, await VideoAsync(naqel));

        Assert.Equal(("naqel.workFolder.notFound", $"Work folder {disk} doesn't exist"), (waiting.Error!.Key, waiting.Error.Message));
        Assert.Equal(waiting.Error, (await naqel.Settings.GetWorkFolderAsync(Token)).Problem);
        Assert.False(Directory.Exists(disk));
        // Other settings can still be changed
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { MaxActiveJobs = 7 }, Token);
        Directory.CreateDirectory(disk);
        await AppOf(naqel).Manager.CheckQueueAsync(Token);
        Assert.StartsWith(disk, await DownloadAsync(waiting.Id), StringComparison.Ordinal);
        Assert.Null((await naqel.Settings.GetWorkFolderAsync(Token)).Problem);
    }

    [Fact]
    public async Task A_work_folder_whose_share_isnt_mounted_keeps_transfers_waiting_and_has_nothing_written_below_until_its_used_without()
    {
        var disk = Directory.CreateDirectory(Path.Combine(_temp, "disk")).FullName;
        var naqel = await StartAsync(disk, null, builtIns: Videos);
        await FolderAsync(naqel, "downloads", Downloads);
        Assert.Null((await naqel.Settings.GetWorkFolderAsync(Token)).Problem);
        await StopAsync(naqel);
        // It was on a share when Naqel last saw it, which this folder isn't on
        var was = JsonSerializer.Serialize(new FolderMounts.HeldBy(new FileStorage(disk).Root, "/mnt/nas", "nas:/work", "nfs4", Apart: true));
        Assert.Single(await DatabaseColumnAsync($"UPDATE Settings SET Value = '{was}' WHERE Scope = 'naqel.workFolderMounts' RETURNING Key"));
        foreach (var made in Directory.GetDirectories(disk))
        {
            Directory.Delete(made, recursive: true);
        }

        naqel = await StartAsync(disk, null, builtIns: Videos);
        var waiting = await WaitingAsync(naqel, await VideoAsync(naqel));

        Assert.Equal(("naqel.workFolder.missing", $"Work folder {disk} is unavailable: nas:/work isn't mounted"), (waiting.Error!.Key, waiting.Error.Message));
        var info = await naqel.Settings.GetWorkFolderAsync(Token);
        Assert.Equal((waiting.Error, null), (info.Problem, info.Available));
        Assert.Equal("workFolder.missing", await KeyOfAsync(() => naqel.Settings.TestWorkFolderAsync(disk, Token)));
        Assert.Empty(Directory.GetFileSystemEntries(disk));

        // The user goes on with the folder as it is
        var details = await naqel.Settings.UseWorkFolderWithoutMountAsync(disk, Token);

        Assert.Equal((disk, null), (details.Path, details.Missing));
        Assert.StartsWith(disk, await DownloadAsync(waiting.Id), StringComparison.Ordinal);
        Assert.Null((await naqel.Settings.GetWorkFolderAsync(Token)).Problem);
    }

    private static async Task<JobInfo> WaitingAsync(INaqel naqel, string job)
    {
        // The engine tries again by itself first, for about ten seconds in all
        await Eventually.Async(() => naqel.Jobs.GetAsync(job, Token).Result.Error != null, () => "the job says what it waits for", TimeSpan.FromSeconds(60));
        var waiting = await naqel.Jobs.GetAsync(job, Token);
        Assert.Equal((JobState.Queued, null), (waiting.State, waiting.WaitsUntil));
        return waiting;
    }

    #endregion

    #region Prompts and accounts

    [Fact]
    public async Task A_plugins_prompt_is_listed_and_responded_to_through_the_contracts()
    {
        var protectedFiles = new ProtectedResolver("open sesame");
        protectedFiles.Files["secret.bin"] = [1, 2, 3];
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.protected", registry => registry.AddResolver(new TransferResolver { Sources = protectedFiles })));
        await using var events = new EventRecorder(naqel);
        await FolderAsync(naqel, "downloads", Downloads);

        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("protected:secret.bin")) { Destination = ToDownloads }, Token);

        var opened = await events.WaitForAsync<PromptOpened>(e => e.Prompt.Request.JobId == job.Id, "the prompt opened");
        // Its view, with a field for the password and a button to respond with
        var view = opened.Prompt.Request.View;
        Assert.Equal(("prompts.password", "secret.bin"), (opened.Prompt.Request.Key, view.Title));
        Assert.Equal(SettingKind.Secret, Assert.Single(Assert.IsType<FieldsBlock>(view.Blocks[0]).Fields).Kind);
        Assert.Equal([opened.Prompt.Id], (await naqel.Prompts.ListAsync(Token)).Select(prompt => prompt.Id));
        await Eventually.Async(() => naqel.Jobs.GetAsync(job.Id, Token).Result.State == JobState.AwaitingResponse, "the job awaits the response");

        // Only a button it has is a response
        var wrong = await Assert.ThrowsAsync<NaqelException>(() => naqel.Prompts.RespondAsync(opened.Prompt.Id, new PromptResponse("close"), Token));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "prompts.noButton"), (wrong.Code, wrong.Key));
        Assert.Single(await naqel.Prompts.ListAsync(Token));
        await naqel.Prompts.RespondAsync(opened.Prompt.Id, ProtectedResolver.Response("open sesame"), Token);

        await events.WaitForAsync<PromptClosed>(e => e.PromptId == opened.Prompt.Id, "the prompt closed");
        await CompletedAsync(naqel, job.Id);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(Downloads, "secret.bin")));
        Assert.Empty(await naqel.Prompts.ListAsync(Token));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Prompts.RespondAsync(opened.Prompt.Id, ProtectedResolver.Response("again"), Token)));
    }

    [Fact]
    public async Task An_account_signed_in_through_the_contracts_is_kept_encrypted_across_a_restart()
    {
        InstallTestPlugin();
        var cloud = new BuiltInPlugin("test.cloud", registry => registry.AddAccountProvider(new FakeAccountProvider()));
        var naqel = await StartAsync(builtIns: cloud);
        await using var events = new EventRecorder(naqel);
        await FolderAsync(naqel, "downloads", Downloads);
        var running = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:whoami")) { Destination = ToDownloads }, Token);
        await Eventually.Async(() => naqel.Jobs.GetAsync(running.Id, Token).Result.Progress.Files is [{ Name: "nobody.txt" }], "the job runs without an account");
        Assert.Equal([new ServiceInfo("cloud", "Cloud") { PluginId = "test.cloud" }], await naqel.Accounts.ListServicesAsync(Token));

        var signingIn = naqel.Accounts.SignInAsync("cloud", cancellationToken: Token);
        var opened = await events.WaitForAsync<PromptOpened>(e => e.Prompt.Request.Key == "prompts.signIn", "the sign-in page was offered");
        // Worded from the catalogs of the plugin whose service it signs in to
        Assert.Equal("test.cloud", opened.Prompt.PluginId);
        Assert.Equal("test.cloud", Assert.Single(await naqel.Prompts.ListAsync(Token)).PluginId);
        await naqel.Prompts.RespondAsync(opened.Prompt.Id, FakeAccountProvider.Response("code-alice"), Token);
        var account = await signingIn;

        Assert.Equal("alice", account.Id);
        await events.WaitForAsync<AccountsChanged>(_ => true, "the accounts changed");
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT Value FROM Secrets"), value => value.Contains("refresh-0", StringComparison.Ordinal));
        await StopAsync(naqel);

        var again = await StartAsync(builtIns: cloud);
        Assert.Equal([account], await again.Accounts.ListAsync(Token));
        // A job that goes on as Naqel starts has the accounts its plugin needs
        await Eventually.Async(() => again.Jobs.GetAsync(running.Id, Token).Result.Progress.Files is [{ Name: "alice.txt" }], "the job runs with the account");
        await again.Jobs.PauseAsync(running.Id, Token);
        await again.Accounts.SignOutAsync("cloud", "alice", Token);
        Assert.Empty(await again.Accounts.ListAsync(Token));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => again.Accounts.SignOutAsync("cloud", "alice", Token)));
    }

    [Fact]
    public async Task A_link_that_needs_an_account_says_at_which_service_which_is_signed_in_to_for_it()
    {
        var cloud = new FakeAccountProvider();
        var naqel = await StartAsync(builtIns:
        [
            new BuiltInPlugin("test.members", registry =>
            {
                registry.AddEngine(new MembersEngine("members"));
                registry.AddAccountProvider(cloud);
            }),
            new BuiltInPlugin("test.nobody", registry => registry.AddEngine(new MembersEngine("nobody")))
        ]);
        await using var events = new EventRecorder(naqel);
        var link = new Uri("members:clip?token=a b");

        var needed = await Assert.ThrowsAsync<NaqelException>(() => naqel.Jobs.InspectAsync(new InspectLinkRequest(link), Token));
        Assert.Equal((NaqelErrorCode.SignInNeeded, "For members only", "cloud"), (needed.Code, needed.Message, needed.Service));
        // One whose plugin signs in to nothing has nowhere to send the user
        var nowhere = await Assert.ThrowsAsync<NaqelException>(() => naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("nobody:clip")), Token));
        Assert.Equal((NaqelErrorCode.Failed, null), (nowhere.Code, nowhere.Service));

        foreach (var reference in new[] { link, null })
        {
            var signingIn = naqel.Accounts.SignInAsync("cloud", reference, Token);
            await Eventually.Async(() => naqel.Prompts.ListAsync(Token).Result.Count == 1, "it prompts");
            await naqel.Prompts.RespondAsync((await naqel.Prompts.ListAsync(Token))[0].Id, FakeAccountProvider.Response("code-alice"), Token);
            await signingIn;
        }
        Assert.Equal([link, null], cloud.SignedInFor);
    }

    [Fact]
    public async Task A_destination_an_engine_cant_save_to_is_refused_for_its_jobs_and_a_rule_for_it_passed_over()
    {
        var uploads = new UploadResolver();
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.pieces", registry =>
        {
            registry.AddEngine(new MembersEngine("pieces") { Needs = StorageNeeds.LocalFolder });
            registry.AddResolver(new TransferResolver { Targets = uploads, Role = ResolverRole.Protocol });
        }));
        await FolderAsync(naqel, "downloads", Downloads);
        Uri pieces = new("pieces:x"), link = new("upload://files.test/in/");
        await RulesAsync(naqel, new DestinationRule(link), new DestinationRule(ToDownloads) { Folder = "torrents" });
        var gone = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(Path.Combine(_temp, "gone.txt"))) { Destination = link }, Token);
        await Eventually.Async(() => naqel.Jobs.GetAsync(gone.Id, Token).Result.State == JobState.Failed, "there's no such file");
        // Any engine's files are uploaded there
        Assert.Equal(link, (await naqel.Jobs.AddAsync(new AddJobRequest(pieces), Token)).Destination);

        // As once the plugin that does is removed
        uploads.IsGone = true;
        Assert.Equal("jobs.nothingUploads", await KeyOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(pieces) { Destination = link }, Token)));
        Assert.Equal("jobs.cannotSaveThere", await KeyOfAsync(() => naqel.Jobs.SetResolverAsync(gone.Id, "pieces", Token)));
        Assert.Equal(new Uri(ToDownloads, "torrents/"), (await naqel.Jobs.AddAsync(new AddJobRequest(pieces), Token)).Destination);
    }

    [Fact]
    public async Task A_transfer_of_a_magnet_link_is_called_what_the_link_says_unless_its_given_a_title()
    {
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.magnets", registry => registry.AddEngine(new MembersEngine("magnet"))));
        await FolderAsync(naqel, "downloads", Downloads);
        async Task<string?> TitleOfAsync(string link, string? title = null) =>
            (await naqel.Jobs.AddAsync(new AddJobRequest(new Uri(link)) { Destination = ToDownloads, Title = title }, Token)).Title;

        Assert.Equal("An album: live", await TitleOfAsync("magnet:?xt=urn:btih:abc&dn=An+album%3A+live&tr=udp%3A%2F%2Ftracker.test"));
        Assert.Equal("Mine", await TitleOfAsync("magnet:?xt=urn:btih:abd&dn=An+album", "Mine"));
        Assert.Null(await TitleOfAsync("magnet:?xt=urn:btih:abe"));
    }

    // Takes the links of its scheme, and any it's chosen for, and says each is for members
    private sealed class MembersEngine(string scheme) : ITransferEngine
    {
        public string Name => scheme;

        public EngineCapabilities Capabilities { get; } = new() { AcceptsAnyLink = true };

        public StorageNeeds Needs { get; init; }

        public bool CanHandle(Uri reference) => reference.Scheme == scheme;

        public Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken) =>
            throw new TransferException("For members only", TransferErrorKind.Unauthorized, side: TransferSide.Source);

        public Task StartAsync(IEngineHost host, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IEngineJob> AddAsync(JobRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IEngineJob?> AttachAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => default;
    }

    #endregion

    #region Plugins and settings

    [Fact]
    public async Task Plugins_are_listed_installed_and_removed_at_once_and_built_in_ones_cant_be_removed()
    {
        InstallTestPlugin();
        Directory.CreateDirectory(Path.Combine(Data, "plugins", "Broken"));
        InstallTestPlugin("Old.Plugin", PluginPackages.NextMajor);
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Other.Plugin", "2.0.0", category: PluginCategories.Storage);
        var naqel = await StartAsync();
        await using var events = new EventRecorder(naqel);
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);

        var plugins = await naqel.Plugins.ListAsync(Token);
        var builtIn = Assert.Single(plugins, plugin => plugin.Id == NaqelApp.BuiltInId);
        Assert.True(builtIn.BuiltIn);
        var test = Assert.Single(plugins, plugin => plugin.Id == "Naqel.TestPlugin");
        Assert.Equal((PluginStatus.Loaded, "1.0.0", false, null), (test.Status, test.Version, test.BuiltIn, test.Category));
        // Its settings and lists have a page of their own in the UIs; the built-in registrations have none
        Assert.True(test.HasSettings);
        Assert.False(builtIn.HasSettings);
        var broken = Assert.Single(plugins, plugin => plugin.Id == "Broken");
        Assert.Equal(PluginStatus.Failed, broken.Status);
        Assert.NotNull(broken.Problem);
        Assert.Null(broken.ProblemKey);
        // Built for other contracts, it's said in words the UIs translate
        var old = Assert.Single(plugins, plugin => plugin.Id == "Old.Plugin");
        Assert.Equal((PluginStatus.Failed, "plugins.otherContract"), (old.Status, old.ProblemKey));
        Assert.Equal((PluginPackages.NextMajor, PluginPackages.Current), (old.ProblemArguments!["built"], old.ProblemArguments["current"]));
        Assert.Equal($"Incompatible with this version of Naqel (needs plugin API {PluginPackages.NextMajor}, supported {PluginPackages.Current})", old.Problem);

        var found = Assert.Single((await naqel.Plugins.SearchAsync("", Token)).Packages);
        Assert.Equal(("Other.Plugin", "2.0.0", "storage", true), (found.Id, found.Version, found.Category, found.Compatible));
        await naqel.Plugins.InstallAsync("Other.Plugin", cancellationToken: Token);
        await naqel.Plugins.RemoveAsync("Naqel.TestPlugin", Token);

        plugins = await naqel.Plugins.ListAsync(Token);
        Assert.DoesNotContain(plugins, plugin => plugin.Id == "Naqel.TestPlugin");
        Assert.False(Directory.Exists(Path.Combine(Data, "plugins", "Naqel.TestPlugin")));
        var other = Assert.Single(plugins, plugin => plugin.Id == "Other.Plugin");
        Assert.Equal((PluginStatus.Loaded, "2.0.0", "storage", null), (other.Status, other.Version, other.Category, other.PendingVersion));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Plugins.RemoveAsync(NaqelApp.BuiltInId, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Plugins.DisableAsync(NaqelApp.BuiltInId, Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Plugins.RemoveAsync("Never.Installed", Token)));
        // Naqel's own folders beside the plugins' aren't plugins
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Plugins.RemoveAsync(".pending", Token)));
        await events.WaitForAsync<PluginsChanged>(_ => true, "the plugins changed");
    }

    [Fact]
    public async Task An_installed_plugins_update_is_its_newest_version_built_for_this_naqel_until_it_is_installed()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "1.0.0");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "2.0.0");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "3.0.0", abstractions: PluginPackages.NextMinor);
        PluginPackages.Write(feed, "Other.Plugin", "5.0.0");
        var naqel = await StartAsync();
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);
        await naqel.Plugins.InstallAsync("Naqel.TestPlugin", "1.0.0", feed, Token);

        var update = Assert.Single(await naqel.Plugins.GetUpdatesAsync(Token));

        Assert.Equal(("Naqel.TestPlugin", "2.0.0", true, feed), (update.Id, update.Version, update.Compatible, update.Source));
        await naqel.Plugins.InstallAsync("Naqel.TestPlugin", "2.0.0", cancellationToken: Token);
        Assert.Empty(await naqel.Plugins.GetUpdatesAsync(Token));
    }

    [Fact]
    public async Task A_source_nothing_was_installed_from_is_a_new_publisher_until_something_is_and_naqels_own_never_is()
    {
        var (feed, bundled) = (Path.Combine(_temp, "feed"), Path.Combine(_temp, "bundled"));
        PluginPackages.Write(feed, "Other.Plugin", "1.0.0", homePage: "https://example.test/", license: "MIT");
        PluginPackages.Write(feed, "Another.Plugin", "1.0.0");
        PluginPackages.Write(bundled, "Naqel.Plugin.Test", "1.0.0");
        var naqel = await StartAsync(bundled: bundled);
        var gone = Path.Combine(_temp, "gone");
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed), new PluginSource("Gone", gone)] }, Token);

        var before = await naqel.Plugins.SearchAsync("", Token);
        await naqel.Plugins.InstallAsync("Other.Plugin", cancellationToken: Token);
        var after = await naqel.Plugins.SearchAsync("", Token);

        Assert.Equal([("Naqel.Plugin.Test", true, false), ("Another.Plugin", false, true), ("Other.Plugin", false, true)],
            before.Packages.OrderBy(package => package.Source == feed).ThenBy(package => package.Id).Select(package => (package.Id, package.Official, package.NewPublisher)));
        Assert.All(after.Packages, package => Assert.False(package.NewPublisher));
        Assert.Equal([gone], before.UnreachableSources);
        var other = before.Packages.Single(package => package.Id == "Other.Plugin");
        Assert.Equal(("https://example.test/", "MIT"), (other.HomePage?.OriginalString, other.License));
        var plugins = await naqel.Plugins.ListAsync(Token);
        Assert.True(plugins.Single(plugin => plugin.Id == "Naqel.Plugin.Test").Official);
        Assert.False(plugins.Single(plugin => plugin.Id == "Other.Plugin").Official);
    }

    [Fact]
    public async Task A_plugin_of_the_users_own_is_installed_from_a_file_again_and_again_and_updated_by_no_source()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "My.Plugin", "2.0.0");
        var naqel = await StartAsync();
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);
        await using var events = new EventRecorder(naqel);

        // As its project is built, in its folder; and once more after it was built anew in the same version
        var installed = await naqel.Plugins.InstallFileAsync(PluginPackages.Zip("My.Plugin", folder: "net10.0/"), Token);
        await events.WaitForAsync<PluginsChanged>(_ => true, "the plugins changed");
        var again = await naqel.Plugins.InstallFileAsync(PluginPackages.Zip("My.Plugin", extraFiles: new Dictionary<string, byte[]> { ["readme.txt"] = [1] }), Token);

        Assert.Equal(("My.Plugin", "1.0.0", PluginStatus.Loaded, true, false), (installed.Id, installed.Version, installed.Status, installed.Local, installed.Official));
        Assert.Equal((PluginStatus.Loaded, null, true), (again.Status, again.PendingVersion, File.Exists(Path.Combine(Data, "plugins", "My.Plugin", "readme.txt"))));
        Assert.Empty(await naqel.Plugins.GetUpdatesAsync(Token));
        // The catalog says that another's would take its place, and does it when it's chosen
        var found = Assert.Single((await naqel.Plugins.SearchAsync("", Token)).Packages);
        Assert.True(found.ReplacesAnother);
        await naqel.Plugins.InstallAsync(found.Id, found.Version, found.Source, Token);
        Assert.False(Assert.Single((await naqel.Plugins.SearchAsync("", Token)).Packages).ReplacesAnother);
        var replaced = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "My.Plugin");
        Assert.Equal(("2.0.0", false), (replaced.Version, replaced.Local));
    }

    [Fact]
    public async Task A_file_that_isnt_a_plugin_is_refused_with_why()
    {
        var naqel = await StartAsync();

        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.InstallFileAsync(new MemoryStream([1, 2, 3]), Token));
        var builtIn = await CodeOfAsync(() => naqel.Plugins.InstallFileAsync(PluginPackages.Zip(NaqelApp.BuiltInId), Token));

        Assert.Equal((NaqelErrorCode.InvalidArgument, "Can't install this plugin: it's neither a NuGet package nor a ZIP file"), (refused.Code, refused.Message));
        Assert.Equal(NaqelErrorCode.InvalidArgument, builtIn);
    }

    [Fact]
    public async Task A_plugin_source_turned_off_is_listed_but_not_searched()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Other.Plugin", "2.0.0");
        var naqel = await StartAsync();
        var off = new PluginSource("Feed", feed) { Enabled = false };

        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [off] }, Token);

        Assert.Equal([off], await naqel.Plugins.ListSourcesAsync(Token));
        Assert.Empty((await naqel.Plugins.SearchAsync("", Token)).Packages);
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [off with { Enabled = true }] }, Token);
        Assert.Equal("Other.Plugin", Assert.Single((await naqel.Plugins.SearchAsync("", Token)).Packages).Id);
    }

    [Fact]
    public async Task The_engines_are_naqels_own_and_those_of_plugins_listed_again_as_plugins_come_and_go()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "1.0.0");
        var naqel = await StartAsync();
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);
        await using var events = new EventRecorder(naqel);

        var own = Assert.Single(await naqel.Engines.ListAsync(Token));
        Assert.Equal(("naqel", "Direct", null), (own.Name, own.Title, own.PluginId));
        Assert.Empty(own.Facts);
        Assert.True(own.Capabilities.Pause);
        Assert.False(own.Capabilities.Seeding);

        await naqel.Plugins.InstallAsync("Naqel.TestPlugin", cancellationToken: Token);
        await events.WaitForAsync<EnginesChanged>(_ => true, "the engines changed as the plugin came");
        // A plugin's engine is offered new jobs before Naqel's own
        var engines = await naqel.Engines.ListAsync(Token);
        Assert.Equal(
            [("idle-naqel.testplugin", "Idle", "Naqel.TestPlugin"), ("naqel", "Direct", null)],
            engines.Select(engine => (engine.Name, engine.Title, engine.PluginId)));
        // Its facts come with it, and as they change, next to the jobs' progress
        Assert.Equal(["Idle", null], engines[0].Facts.Select(fact => fact.Text));
        var facts = await events.WaitForAsync<EnginesProgressed>(e => e.Engines.Any(engine => engine.Name == "idle-naqel.testplugin"), "the engine's facts were told");
        Assert.Equal(engines[0].Facts, Assert.Single(facts.Engines).Facts);

        var before = events.Events.OfType<EnginesChanged>().Count();
        await naqel.Plugins.DisableAsync("Naqel.TestPlugin", Token);
        await events.WaitForAsync<EnginesChanged>(_ => events.Events.OfType<EnginesChanged>().Count() > before, "the engines changed as the plugin went");
        Assert.Equal(["naqel"], (await naqel.Engines.ListAsync(Token)).Select(engine => engine.Name));
    }

    [Fact]
    public async Task A_link_goes_to_the_resolver_chosen_for_it_or_the_first_that_takes_it_in_the_users_order()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await using var events = new EventRecorder(naqel);

        Assert.Equal([("idle-naqel.testplugin", "idle-naqel.testplugin", "Naqel.TestPlugin"), ("courier", "naqel", "Naqel.TestPlugin"), ("naqel", "naqel", null)],
            (await naqel.Resolvers.ListAsync(Token)).Select(resolver => (resolver.Name, resolver.Engine, resolver.PluginId)));
        Uri[] links = [new("greeting:world"), new("greeting:express"), new("nothing:x"), new("relative", UriKind.Relative)];
        var found = await naqel.Resolvers.FindAsync(new FindResolversRequest(links), Token);
        Assert.Equal(["courier,naqel", "courier,naqel", "", ""], found.Select(link => string.Join(',', link.Names)));
        Assert.Equal(["naqel", "courier", null, null], found.Select(link => link.Automatic));

        var chosen = await naqel.Jobs.AddAsync(new AddJobRequest(links[0]) { Destination = ToDownloads, Resolver = "courier" }, Token);
        Assert.Equal(("naqel", "courier"), (chosen.Engine, chosen.Resolver));
        await CompletedAsync(naqel, chosen.Id);
        Assert.Equal("Brought world", await File.ReadAllTextAsync(Path.Combine(Downloads, "brought.txt"), Token));
        Assert.Equal("naqel", (await naqel.Jobs.AddAsync(new AddJobRequest(links[0]) { Destination = ToDownloads }, Token)).Resolver);

        // Put last, it takes nothing by itself that Naqel's own takes; the order is kept, also a name nothing has now
        await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { ResolverOrder = ["naqel", "gone", "courier"] }, Token);
        await events.WaitForAsync<EnginesChanged>(_ => true, "the resolvers' new order was told");
        Assert.Equal("naqel", (await naqel.Resolvers.FindAsync(new FindResolversRequest(links), Token))[1].Automatic);
        await StopAsync(naqel);
        naqel = await StartAsync();
        Assert.Equal(["naqel", "gone", "courier"], (await naqel.Settings.GetAsync(Token)).ResolverOrder);
        Assert.Equal(["idle-naqel.testplugin", "naqel", "courier"], (await naqel.Resolvers.ListAsync(Token)).Select(resolver => resolver.Name));
        Assert.Equal("courier", (await naqel.Jobs.GetAsync(chosen.Id, Token)).Resolver);
        Assert.Equal("settings.resolverOrder", await KeyOfAsync(async () => await naqel.Settings.SetAsync((await naqel.Settings.GetAsync(Token)) with { ResolverOrder = ["naqel", "naqel"] }, Token)));

        // Chosen, it says what it needs
        var signedOut = await Assert.ThrowsAsync<NaqelException>(() => naqel.Jobs.InspectAsync(new InspectLinkRequest(new Uri("greeting:signed")) { Resolver = "courier" }, Token));
        Assert.Contains("Sign in first", signedOut.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_job_that_failed_with_one_resolver_starts_over_with_another()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:refused")) { Destination = ToDownloads, Resolver = "courier" }, Token);
        await Eventually.Async(() => naqel.Jobs.GetAsync(job.Id, Token).Result.State == JobState.Failed, "the courier refused it");

        await naqel.Jobs.SetResolverAsync(job.Id, "naqel", Token);

        await CompletedAsync(naqel, job.Id);
        Assert.Equal("naqel", (await naqel.Jobs.GetAsync(job.Id, Token)).Resolver);
        Assert.True(File.Exists(Path.Combine(Downloads, "refused.txt")));
        Assert.Equal(NaqelErrorCode.InvalidState, await CodeOfAsync(() => naqel.Jobs.SetResolverAsync(job.Id, "courier", Token)));
        Assert.Equal("jobs.noSuchResolver", await KeyOfAsync(() => naqel.Jobs.SetResolverAsync(job.Id, "nobody", Token)));
        Assert.Equal("jobs.notFound", await KeyOfAsync(() => naqel.Jobs.SetResolverAsync("nothing", "naqel", Token)));
    }

    [Fact]
    public async Task A_file_from_the_users_device_is_kept_for_its_job_and_gone_with_it()
    {
        InstallTestPlugin();
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        string[] Kept() => Directory.GetFiles(Path.Combine(Data, "stored-files"), "*", SearchOption.AllDirectories);

        var kept = await naqel.Jobs.StoreFileAsync("my torrent #1.torrent", new MemoryStream("seven"u8.ToArray()), Token);
        Assert.Equal("my torrent #1.torrent", Path.GetFileName(Assert.Single(Kept())));
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(kept.Link) { Destination = ToDownloads, Resolver = "courier" }, Token);
        await CompletedAsync(naqel, job.Id);
        Assert.Equal("Brought seven", await File.ReadAllTextAsync(Path.Combine(Downloads, "brought.txt"), Token));

        // Where they are is no location of the user's, to list, save to or name one after
        Assert.Equal(["downloads"], (await naqel.Locations.ListAsync(Token)).Select(location => location.Name));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Locations.BrowseAsync(kept.Link.Host, cancellationToken: Token)));
        Assert.Equal("jobs.noSuchLocation", await KeyOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:world")) { Destination = new Uri($"location://{kept.Link.Host}/") }, Token)));
        Assert.Equal(NaqelErrorCode.AlreadyExists, await CodeOfAsync(() => FolderAsync(naqel, kept.Link.Host, Downloads)));

        await naqel.Jobs.RemoveAsync(job.Id, cancellationToken: Token);
        await Eventually.Async(() =>
        {
            try
            {
                return Kept().Length == 0;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException)
            {
                // Its folder is just being deleted, which Windows then lets no one look into
                return false;
            }
        }, "it's gone with its job");

        Assert.Equal((NaqelErrorCode.UnsupportedLink, "jobs.fileNotTaken"), await RefusedAsync("notes.txt", 10));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "jobs.fileName"), await RefusedAsync("../up.torrent", 10));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "jobs.fileTooBig"), await RefusedAsync("big.torrent", 20_000_001));
        Assert.Empty(Kept());

        async Task<(NaqelErrorCode, string?)> RefusedAsync(string name, int length)
        {
            var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Jobs.StoreFileAsync(name, new MemoryStream(new byte[length]), Token));
            return (refused.Code, refused.Key);
        }
    }

    #region Files of the user's device

    // Random, so that no part can stand in for another
    private byte[] WriteRandom(string path, int length)
    {
        var content = new byte[length];
        new Random(length).NextBytes(content);
        File.WriteAllBytes(WriteFile(path, ""), content);
        return content;
    }

    private string[] Announced() => Directory.GetFiles(Path.Combine(Data, "device-files"), "*", SearchOption.AllDirectories);

    [Fact]
    public async Task Files_and_folders_of_the_users_device_arrive_as_they_are_without_being_kept_in_between()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        var film = WriteRandom("device/film #1.mkv", 20_000_000);
        var photo = WriteRandom("device/Trip/day 1/a.jpg", 300_000);
        WriteFile("device/Trip/empty.txt", "");
        await using var sender = new DeviceFileSender(naqel.DeviceFiles);

        var added = await sender.AddAsync([Path.Combine(_temp, "device", "film #1.mkv"), Path.Combine(_temp, "device", "Trip")], Token);
        Assert.Equal([("film #1.mkv", false, 1), ("Trip", true, 2)], added.Select(files => (files.Name, files.IsFolder, files.Files.Count)));
        var jobs = new List<JobInfo>();
        foreach (var files in added)
        {
            jobs.Add(await naqel.Jobs.AddAsync(new AddJobRequest(files.Link) { Destination = ToDownloads, Folder = files.IsFolder ? files.Name : "" }, Token));
        }
        foreach (var job in jobs)
        {
            await CompletedAsync(naqel, job.Id);
        }

        Assert.Equal(film, await File.ReadAllBytesAsync(Path.Combine(Downloads, "film #1.mkv"), Token));
        Assert.Equal(photo, await File.ReadAllBytesAsync(Path.Combine(Downloads, "Trip", "day 1", "a.jpg"), Token));
        Assert.Equal(0, new FileInfo(Path.Combine(Downloads, "Trip", "empty.txt")).Length);
        // Only what they are, not what's in them
        Assert.InRange(Announced().Sum(path => new FileInfo(path).Length), 1, 2_000);

        // They're no location of the user's, to list, save to or name one after
        var link = added[0].Link;
        Assert.Equal(["downloads"], (await naqel.Locations.ListAsync(Token)).Select(location => location.Name));
        Assert.Equal("jobs.noSuchLocation", await KeyOfAsync(() => naqel.Jobs.AddAsync(new AddJobRequest(link) { Destination = new Uri($"location://{link.Host}/") }, Token)));
        Assert.Equal(NaqelErrorCode.AlreadyExists, await CodeOfAsync(() => FolderAsync(naqel, link.Host, Downloads)));

        await naqel.Jobs.RemoveAsync(jobs[0].Id, cancellationToken: Token);
        await Eventually.Async(() => Announced().Length == 1, "it's forgotten with its job");
        Assert.Equal([added[0].Id], (await naqel.DeviceFiles.NextAsync(new NextDeviceRangeRequest([added[0].Id, added[1].Id]), Token)).Forgotten);
        Assert.Equal("deviceFiles.notFound", await KeyOfAsync(() => naqel.DeviceFiles.GetAsync(added[0].Id, Token)));
    }

    [Fact]
    public async Task Only_what_was_asked_for_is_taken_of_a_file_of_the_users_device_and_what_broke_off_is_asked_for_again()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        var content = WriteRandom("device/a.bin", 12_000_000);
        var files = Assert.Single(await naqel.DeviceFiles.AddAsync(new AddDeviceFilesRequest([new DeviceFile("a.bin", content.Length)]), Token));
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(files.Link) { Destination = ToDownloads, Limits = new JobLimits { MaxConnections = 1 } }, Token);
        Task Send(long offset, int length) => naqel.DeviceFiles.SendAsync(files.Id, 0, offset, new MemoryStream(content, (int)offset, length), Token);
        async Task<DeviceRange> NextAsync() => (await naqel.DeviceFiles.NextAsync(new NextDeviceRangeRequest([files.Id]), Token)).Range!;

        Assert.Equal(new DeviceRange(files.Id, 0, 0, 8_000_000), await NextAsync());
        Assert.Equal("deviceFiles.notWanted", await KeyOfAsync(() => Send(offset: 5, length: 10)));
        Assert.Equal("deviceFiles.incomplete", await KeyOfAsync(() => Send(offset: 0, length: 3_000_000)));
        Assert.Equal(new DeviceRange(files.Id, 0, 3_000_000, 8_000_000), await NextAsync());
        // What's after the range isn't the file's, and isn't taken
        await naqel.DeviceFiles.SendAsync(files.Id, 0, 3_000_000, new MemoryStream([.. content[3_000_000..11_000_000], .. new byte[100_000]]), Token);
        Assert.Equal(new DeviceRange(files.Id, 0, 11_000_000, 1_000_000), await NextAsync());
        await Send(offset: 11_000_000, length: 1_000_000);
        await CompletedAsync(naqel, job.Id);

        Assert.Equal("deviceFiles.notWanted", await KeyOfAsync(() => Send(offset: 0, length: 10)));
        Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(Downloads, "a.bin"), Token));
    }

    [Fact]
    public async Task A_transfer_waits_for_the_users_device_and_goes_on_where_it_was_after_a_restart()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        var content = WriteRandom("device/a.bin", 20_000_000);
        var path = Path.Combine(_temp, "device", "a.bin");
        DeviceFiles files;
        await using (var announcing = new DeviceFileSender(naqel.DeviceFiles))
        {
            files = Assert.Single(await announcing.AddAsync([path], Token));
        }
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(files.Link) { Destination = ToDownloads, Limits = new JobLimits { MaxConnections = 1 } }, Token);

        // One part, and then nobody is there anymore
        var next = new NextDeviceRangeRequest([files.Id]);
        Assert.Equal(0, (await naqel.DeviceFiles.NextAsync(next, Token)).Range!.Offset);
        await naqel.DeviceFiles.SendAsync(files.Id, 0, 0, new MemoryStream(content, 0, 8_000_000), Token);
        await naqel.DeviceFiles.NextAsync(new NextDeviceRangeRequest([files.Id]) { IsLeaving = true }, Token);
        var waiting = await WaitingAsync(naqel, job.Id);
        Assert.Equal(("naqel.deviceFiles.absent", "Waiting for your device"), (waiting.Error!.Key, waiting.Error.Message));

        await StopAsync(naqel);
        naqel = await StartAsync(localFiles: false);
        Assert.Equal("naqel.deviceFiles.absent", (await WaitingAsync(naqel, job.Id)).Error!.Key);

        // Another file, or none, isn't what it was
        await using var sender = new DeviceFileSender(naqel.DeviceFiles);
        Assert.False(await sender.ContinueAsync(files.Id, WriteFile("other/a.bin", "other"), Token));
        Assert.False(await sender.ContinueAsync(files.Id, Path.Combine(_temp, "gone", "a.bin"), Token));

        Assert.Equal(8_000_000, (await naqel.DeviceFiles.NextAsync(next, Token)).Range!.Offset);
        await naqel.DeviceFiles.SendAsync(files.Id, 0, 8_000_000, new MemoryStream(content, 8_000_000, 8_000_000), Token);
        Assert.True(await sender.ContinueAsync(files.Id, path, Token));
        await CompletedAsync(naqel, job.Id);
        Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(Downloads, "a.bin"), Token));
    }

    [Fact]
    public async Task A_transfer_waits_for_a_device_that_went_without_a_word_and_nobody_else_is_asked_for_what_one_is_sending()
    {
        var naqel = await StartAsync(localFiles: false);
        AppOf(naqel).Device.LongestAbsence = TimeSpan.FromSeconds(1);
        await FolderAsync(naqel, "downloads", Downloads);
        var files = Assert.Single(await naqel.DeviceFiles.AddAsync(new AddDeviceFilesRequest([new DeviceFile("a.txt", 5)]), Token));
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(files.Link) { Destination = ToDownloads }, Token);
        var next = new NextDeviceRangeRequest([files.Id]);
        var range = (await naqel.DeviceFiles.NextAsync(next, Token)).Range!;

        // Longer than one asked for may take to begin, as behind a proxy that takes it all in first
        using (var asking = CancellationTokenSource.CreateLinkedTokenSource(Token))
        {
            var sender = naqel.DeviceFiles.NextAsync(next with { Sending = [range] }, asking.Token);
            await Task.Delay(TimeSpan.FromSeconds(17), Token);
            Assert.False(sender.IsCompleted);
            await asking.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sender);
        }
        Assert.Equal(range, (await naqel.DeviceFiles.NextAsync(next, Token)).Range);

        Assert.Equal("naqel.deviceFiles.absent", (await WaitingAsync(naqel, job.Id)).Error!.Key);
    }

    [Fact]
    public async Task What_a_device_was_asked_for_but_never_got_is_asked_for_again_at_once()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        var files = Assert.Single(await naqel.DeviceFiles.AddAsync(new AddDeviceFilesRequest([new DeviceFile("a.txt", 5)]), Token));
        var next = new NextDeviceRangeRequest([files.Id]) { SenderId = "page" };

        // One that no longer waits for the answer to its first question, as the server may see late, gets it with the second
        var first = naqel.DeviceFiles.NextAsync(next, Token);
        await Task.Delay(200, Token);
        var second = naqel.DeviceFiles.NextAsync(next, Token);
        Assert.Null((await first.WaitAsync(TimeSpan.FromSeconds(10), Token)).Range);
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(files.Link) { Destination = ToDownloads }, Token);
        var range = (await second.WaitAsync(TimeSpan.FromSeconds(10), Token)).Range!;

        Assert.Equal(range, (await naqel.DeviceFiles.NextAsync(next, Token).WaitAsync(TimeSpan.FromSeconds(10), Token)).Range);
        // Not while it says it's sending it, nor somebody else
        var sending = naqel.DeviceFiles.NextAsync(next with { Sending = [range] }, Token);
        var other = naqel.DeviceFiles.NextAsync(next with { SenderId = "other" }, Token);
        await Task.Delay(1000, Token);
        Assert.False(sending.IsCompleted || other.IsCompleted);
        await naqel.DeviceFiles.SendAsync(files.Id, 0, 0, new MemoryStream("hello"u8.ToArray()), Token);
        await CompletedAsync(naqel, job.Id);
    }

    [Fact]
    public async Task A_file_that_changed_on_the_users_device_fails_its_transfer()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        await using var sender = new DeviceFileSender(naqel.DeviceFiles);
        var files = Assert.Single(await sender.AddAsync([WriteFile("device/notes.txt", "before")], Token));
        WriteFile("device/notes.txt", "afterwards");

        var job = await naqel.Jobs.AddAsync(new AddJobRequest(files.Link) { Destination = ToDownloads }, Token);

        await Eventually.Async(() => naqel.Jobs.GetAsync(job.Id, Token).Result.State == JobState.Failed, "the job fails");
        var error = (await naqel.Jobs.GetAsync(job.Id, Token)).Error!;
        Assert.Equal(("naqel.deviceFiles.changed", "notes.txt was changed, moved or deleted on your device"), (error.Key, error.Message));
    }

    [Fact]
    public async Task Files_of_the_users_device_are_checked_when_theyre_announced_and_forgotten_after_a_day_without_a_job()
    {
        var naqel = await StartAsync(localFiles: false);
        await FolderAsync(naqel, "downloads", Downloads);
        Task<IReadOnlyList<DeviceFiles>> AddAsync(params DeviceFile[] files) => naqel.DeviceFiles.AddAsync(new AddDeviceFilesRequest(files), Token);

        Assert.Equal("deviceFiles.none", await KeyOfAsync(() => AddAsync()));
        foreach (var path in new[] { "", "../up.txt", "/etc/passwd", "a/../../b", @"a\b", "a//b" })
        {
            Assert.Equal("deviceFiles.path", await KeyOfAsync(() => AddAsync(new DeviceFile(path, 1))));
        }
        Assert.Equal("deviceFiles.size", await KeyOfAsync(() => AddAsync(new DeviceFile("a", -1))));
        Assert.Equal("deviceFiles.samePath", await KeyOfAsync(() => AddAsync(new DeviceFile("a", 1), new DeviceFile("a", 1))));
        Assert.Equal("deviceFiles.samePath", await KeyOfAsync(() => AddAsync(new DeviceFile("a/b", 1), new DeviceFile("a", 1))));
        Assert.Empty(Announced());

        var added = await AddAsync(new DeviceFile("used.txt", 1), new DeviceFile("unused.txt", 1), new DeviceFile("new.txt", 1));
        Assert.Equal(3, added.Count);
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(added[0].Link) { Destination = ToDownloads }, Token);
        await StopAsync(naqel);
        foreach (var files in added.Take(2))
        {
            var kept = Path.Combine(Data, "device-files", files.Id + ".json");
            var json = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(kept, Token))!;
            json["addedAt"] = DateTimeOffset.UtcNow.AddDays(-2);
            await File.WriteAllTextAsync(kept, json.ToJsonString(), Token);
        }
        naqel = await StartAsync(localFiles: false);

        Assert.Equal([added[0].Id + ".json", added[2].Id + ".json"], Announced().Select(path => Path.GetFileName(path)).OrderBy(name => name != added[0].Id + ".json"));
        Assert.Equal("naqel.deviceFiles.absent", (await WaitingAsync(naqel, job.Id)).Error!.Key);
    }

    #endregion

    [Fact]
    public async Task A_plugin_installed_while_naqel_runs_works_at_once_and_one_turned_off_stays_off_until_turned_on()
    {
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "1.0.0");
        var naqel = await StartAsync();
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);
        await FolderAsync(naqel, "downloads", Downloads);
        var greeting = new AddJobRequest(new Uri("greeting:world")) { Destination = ToDownloads };

        await naqel.Plugins.InstallAsync("Naqel.TestPlugin", cancellationToken: Token);
        var job = await naqel.Jobs.AddAsync(greeting, Token);
        await CompletedAsync(naqel, job.Id);
        await naqel.Plugins.DisableAsync("Naqel.TestPlugin", Token);
        var whileOff = await CodeOfAsync(() => naqel.Jobs.AddAsync(greeting, Token));
        await StopAsync(naqel);
        naqel = await StartAsync();
        var afterRestart = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
        await naqel.Plugins.EnableAsync("Naqel.TestPlugin", Token);
        var again = await naqel.Jobs.AddAsync(greeting, Token);
        await CompletedAsync(naqel, again.Id);

        Assert.Equal("hello", File.ReadAllText(Path.Combine(Downloads, "world.txt")));
        Assert.Equal(NaqelErrorCode.UnsupportedLink, whileOff);
        Assert.Equal((PluginStatus.Disabled, "1.0.0"), (afterRestart.Status, afterRestart.Version));
        Assert.Equal(PluginStatus.Loaded, Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin").Status);
    }

    [Fact]
    public async Task A_plugin_a_running_job_uses_cant_be_removed_updated_or_turned_off_until_the_job_stops_running()
    {
        InstallTestPlugin();
        var feed = Path.Combine(_temp, "feed");
        PluginPackages.Write(feed, "Naqel.TestPlugin", "2.0.0");
        var naqel = await StartAsync();
        await naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Feed", feed)] }, Token);
        await FolderAsync(naqel, "downloads", Downloads);
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:forever")) { Destination = ToDownloads }, Token);
        await Eventually.Async(() => naqel.Jobs.GetAsync(job.Id, Token).Result.State == JobState.Transferring, "the job transfers");

        var removing = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.RemoveAsync("Naqel.TestPlugin", Token));
        var updating = await CodeOfAsync(() => naqel.Plugins.InstallAsync("Naqel.TestPlugin", cancellationToken: Token));
        var disabling = await CodeOfAsync(() => naqel.Plugins.DisableAsync("Naqel.TestPlugin", Token));
        var meanwhile = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
        await naqel.Jobs.PauseAsync(job.Id, Token);
        await naqel.Plugins.InstallAsync("Naqel.TestPlugin", cancellationToken: Token);
        var updated = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
        await naqel.Plugins.RemoveAsync("Naqel.TestPlugin", Token);

        Assert.Equal(NaqelErrorCode.InvalidState, removing.Code);
        Assert.Contains("greeting:forever", removing.Message, StringComparison.Ordinal);
        Assert.Equal((NaqelErrorCode.InvalidState, NaqelErrorCode.InvalidState), (updating, disabling));
        Assert.Equal((PluginStatus.Loaded, "1.0.0"), (meanwhile.Status, meanwhile.Version));
        Assert.Equal((PluginStatus.Loaded, "2.0.0"), (updated.Status, updated.Version));
        Assert.DoesNotContain(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
    }

    [Fact]
    public async Task The_plugins_that_come_with_naqel_load_on_its_first_start_and_one_removed_stays_removed()
    {
        var bundled = Path.Combine(_temp, "bundled");
        PluginPackages.Write(bundled, "Naqel.TestPlugin", "1.0.0");
        var naqel = await StartAsync(bundled: bundled);
        await FolderAsync(naqel, "downloads", Downloads);

        var first = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:world")) { Destination = ToDownloads }, Token);
        await CompletedAsync(naqel, job.Id);
        var offered = Assert.Single((await naqel.Plugins.SearchAsync("", Token)).Packages);
        await naqel.Plugins.RemoveAsync("Naqel.TestPlugin", Token);
        await StopAsync(naqel);
        naqel = await StartAsync(bundled: bundled);

        Assert.Equal((PluginStatus.Loaded, "1.0.0"), (first.Status, first.Version));
        Assert.Equal((bundled, true), (offered.Source, offered.Compatible));
        Assert.DoesNotContain(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
        Assert.DoesNotContain((await naqel.Settings.GetAsync(Token)).PluginSources, source => source.Address == bundled);
        var listed = Assert.Single(await naqel.Plugins.ListSourcesAsync(Token));
        Assert.Equal((bundled, true, true), (listed.Address, listed.BuiltIn, listed.Enabled));
    }

    [Fact]
    public async Task The_first_start_makes_a_downloads_location_the_default_once()
    {
        var folder = Path.Combine(_temp, "my downloads");
        var naqel = await StartAsync(defaultLocation: folder);

        var location = Assert.Single(await naqel.Locations.ListAsync(Token));
        var settings = await naqel.Settings.GetAsync(Token);
        await naqel.Locations.RemoveAsync("downloads", Token);
        await StopAsync(naqel);
        naqel = await StartAsync(defaultLocation: folder);

        Assert.Equal(("downloads", NaqelApp.FolderKind, true), (location.Name, location.Kind, location.Available));
        Assert.Equal(Path.GetFullPath(folder), location.Settings["path"]);
        Assert.True(Directory.Exists(folder));
        Assert.Equal(ToDownloads, settings.DefaultDestination);
        Assert.Empty(await naqel.Locations.ListAsync(Token));
    }

    [Fact]
    public async Task A_plugins_settings_are_checked_reach_the_plugin_and_secret_ones_are_never_shown_or_kept_plain()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await using var events = new EventRecorder(naqel);

        var settings = await naqel.Plugins.GetSettingsAsync("Naqel.TestPlugin", Token);
        var greeting = Assert.Single(settings, setting => setting.Definition.Key == "greeting");
        Assert.Equal(("hello", false, "words"), (greeting.Value, greeting.IsSet, greeting.Definition.Group));
        var plugin = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == "Naqel.TestPlugin");
        var group = Assert.Single(plugin.SettingGroups);
        Assert.Equal(("words", "Words", "What it says"), (group.Key, group.Title, group.Description));

        await naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = "hi", ["token"] = "t0ken-value" }, Token);
        await events.WaitForAsync<PluginsChanged>(_ => true, "the plugins changed");
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:world")) { Destination = ToDownloads }, Token);
        await CompletedAsync(naqel, job.Id);

        Assert.Equal("hi", File.ReadAllText(Path.Combine(Downloads, "world.txt")));
        var token = Assert.Single(await naqel.Plugins.GetSettingsAsync("Naqel.TestPlugin", Token), setting => setting.Definition.Key == "token");
        Assert.Equal((null, true), (token.Value, token.IsSet));
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT Value FROM Settings"), value => value.Contains("t0ken", StringComparison.Ordinal));
        // Nothing is kept when one value isn't valid, or the plugin refuses them together
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = "hey", ["fail"] = "maybe" }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = "hey", ["colour"] = "blue" }, Token)));
        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = "hey!", ["token"] = null }, Token));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "plugins.settingsRefused", "Not saved: A greeting doesn't shout"), (refused.Code, refused.Key, refused.Message));
        var kept = await naqel.Plugins.GetSettingsAsync("Naqel.TestPlugin", Token);
        Assert.Equal(("hi", true), (kept.Single(setting => setting.Definition.Key == "greeting").Value, kept.Single(setting => setting.Definition.Key == "token").IsSet));
        // A null returns one to its default, and leaves the others as they are
        await naqel.Plugins.SetSettingsAsync("Naqel.TestPlugin", new Dictionary<string, string?> { ["greeting"] = null }, Token);
        kept = await naqel.Plugins.GetSettingsAsync("Naqel.TestPlugin", Token);
        Assert.Equal(("hello", false, true), (kept.Single(setting => setting.Definition.Key == "greeting").Value, kept.Single(setting => setting.Definition.Key == "greeting").IsSet, kept.Single(setting => setting.Definition.Key == "token").IsSet));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Plugins.GetSettingsAsync("Not.Loaded", Token)));
        // An id is the same however it's written, as NuGet has it
        await naqel.Plugins.SetSettingsAsync("naqel.testplugin", new Dictionary<string, string?> { ["greeting"] = "in any case" }, Token);
        foreach (var id in new[] { "Naqel.TestPlugin", "NAQEL.TESTPLUGIN" })
        {
            Assert.Equal("in any case", (await naqel.Plugins.GetSettingsAsync(id, Token)).Single(setting => setting.Definition.Key == "greeting").Value);
        }
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Plugins.SetSettingsAsync("Not.Loaded", new Dictionary<string, string?>(), Token)));
    }

    [Fact]
    public async Task A_plugins_page_shows_its_view_answers_its_buttons_with_what_is_typed_and_hands_over_links()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        const string Plugin = "Naqel.TestPlugin";
        var page = Assert.Single(Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == Plugin).Pages);
        Assert.Equal(("echo", "Echo", PageIcon.Search, "Says words back", false), (page.Key, page.Title, page.Icon, page.Description, page.Live));

        // Shown first, from its fields' defaults: a field and its buttons
        var shown = await naqel.Plugins.ShowPageAsync(Plugin, "echo", new PageRequest(), Token);
        Assert.Equal(("text", "hello"), (Assert.Single(Assert.IsType<FieldsBlock>(shown.View!.Blocks[0]).Fields).Key, ((FieldsBlock)shown.View.Blocks[0]).Fields[0].Default));
        var buttons = Assert.IsType<ActionsBlock>(shown.View.Blocks[1]).Actions;
        Assert.Equal([("say", ActionKind.Primary), ("fail", ActionKind.Secondary)], buttons.Select(button => (button.Key, button.Kind)));
        Assert.Empty(shown.Links);

        // A button, with what's typed: a row for each word, each with a button of its own
        var said = await naqel.Plugins.ShowPageAsync(Plugin, "echo", new PageRequest { Action = "say", Values = new Dictionary<string, string> { ["text"] = "good morning" } }, Token);
        var table = Assert.IsType<TableBlock>(said.View!.Blocks[2]);
        Assert.Equal([("good", 4.0), ("morning", 7.0)], table.Rows.Select(row => (row.Id, row.Cells[1].Number!.Value)));
        Assert.True(table.Selectable);
        Assert.Equal([("add", "It's said out loud.", false), ("copy", null, true)], table.Actions.Select(action => (action.Key, action.Confirm, action.Copies)));
        Assert.Equal(["\"good\"", "\"morning\""], table.Rows.Select(row => row.CopyTexts["copy"]));
        // A row's button, pressed for two of them, which hands over their links and who they're for, keeping what's shown
        var added = await naqel.Plugins.ShowPageAsync(Plugin, "echo", new PageRequest { Action = "add", Rows = ["good", "morning"] }, Token);
        Assert.Equal((null, "Handed over good and morning", "courier"), (added.View, added.Message, added.Resolver));
        Assert.Equal([new Uri("greeting:good"), new Uri("greeting:morning")], added.Links);

        // What it refuses and what fails say why, and what isn't there isn't found
        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.ShowPageAsync(Plugin, "echo", new PageRequest { Action = "say", Values = new Dictionary<string, string> { ["text"] = " " } }, Token));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "plugins.pageFailed", "Failed: Say something"), (refused.Code, refused.Key, refused.Message));
        var failed = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.ShowPageAsync(Plugin, "echo", new PageRequest { Action = "fail" }, Token));
        Assert.Equal((NaqelErrorCode.Failed, "plugins.pageFailed", "Failed: It failed on purpose"), (failed.Code, failed.Key, failed.Message));
        var missing = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.ShowPageAsync(Plugin, "nothing", new PageRequest(), Token));
        Assert.Equal((NaqelErrorCode.NotFound, "plugins.noPage"), (missing.Code, missing.Key));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => naqel.Plugins.ShowPageAsync("Not.Loaded", "echo", new PageRequest(), Token)));
    }

    [Fact]
    public async Task A_plugins_page_about_an_account_is_there_only_while_signed_in_and_knows_the_transfers_there_are()
    {
        InstallTestPlugin();
        var naqel = await StartAsync(builtIns: new BuiltInPlugin("test.cloud", registry => registry.AddAccountProvider(new FakeAccountProvider())));
        await FolderAsync(naqel, "downloads", Downloads);
        const string Plugin = "Naqel.TestPlugin";
        async Task<IEnumerable<string>> PagesAsync() => Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == Plugin).Pages.Select(page => page.Key);
        Assert.Equal(["echo"], await PagesAsync());

        var signingIn = naqel.Accounts.SignInAsync("cloud", cancellationToken: Token);
        await Eventually.Async(() => naqel.Prompts.ListAsync(Token).Result.Count == 1, "it prompts");
        await naqel.Prompts.RespondAsync((await naqel.Prompts.ListAsync(Token))[0].Id, FakeAccountProvider.Response("code-alice"), Token);
        var account = await signingIn;
        Assert.Equal(["echo", "deliveries"], await PagesAsync());

        // Whoever added them
        var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("greeting:world")) { Destination = ToDownloads }, Token);
        var shown = await naqel.Plugins.ShowPageAsync(Plugin, "deliveries", new PageRequest(), Token);
        Assert.Equal([(job.Id, "greeting:world")], Assert.IsType<TableBlock>(Assert.Single(shown.View!.Blocks)).Rows.Select(row => (row.Id, row.Cells[0].Text!)));

        await naqel.Accounts.SignOutAsync(account.Service, account.Id, Token);
        Assert.Equal(["echo"], await PagesAsync());
    }

    [Fact]
    public async Task A_plugins_actions_run_with_the_values_typed_and_the_secrets_kept_and_say_what_happened()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        const string Plugin = "Naqel.TestPlugin";
        var plugin = Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == Plugin);
        Assert.Equal([("say", null, "words"), ("try", "greeter", null)], plugin.Actions.Select(action => (action.Key, action.EntryKind, action.Group)));
        await naqel.Plugins.SetSettingsAsync(Plugin, new Dictionary<string, string?> { ["token"] = "t0ken-value" }, Token);

        // What's typed, saved or not, with the secret kept
        var said = await naqel.Plugins.RunActionAsync(Plugin, "say", new RunPluginActionRequest { Settings = new Dictionary<string, string> { ["greeting"] = "hey" } }, Token);
        Assert.Equal("Said hey with a token", said.Message);
        Assert.Equal("hello", (await naqel.Plugins.GetSettingsAsync(Plugin, Token)).Single(setting => setting.Definition.Key == "greeting").Value);
        // A secret typed as empty has none, and a setting not typed is as it's kept
        said = await naqel.Plugins.RunActionAsync(Plugin, "say", new RunPluginActionRequest { Settings = new Dictionary<string, string> { ["token"] = "" } }, Token);
        Assert.Equal("Said hello", said.Message);

        // Checked as saving them would be, and what fails says why
        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.RunActionAsync(Plugin, "say", new RunPluginActionRequest { Settings = new Dictionary<string, string> { ["greeting"] = "hey!" } }, Token));
        // Refused as the action failing, as nothing's being saved
        Assert.Equal((NaqelErrorCode.InvalidArgument, "plugins.actionFailed", "Failed: A greeting doesn't shout"), (refused.Code, refused.Key, refused.Message));
        var failed = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.RunActionAsync(Plugin, "say", new RunPluginActionRequest { Settings = new Dictionary<string, string> { ["greeting"] = "silence" } }, Token));
        Assert.Equal((NaqelErrorCode.Failed, "plugins.actionFailed", "Failed: Nothing to say"), (failed.Code, failed.Key, failed.Message));
        Assert.Equal("plugins.noAction", await KeyOfAsync(() => naqel.Plugins.RunActionAsync(Plugin, "dance", new RunPluginActionRequest(), Token)));
        // An entry's action needs its kind
        Assert.Equal("plugins.noAction", await KeyOfAsync(() => naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest(), Token)));

        // An entry's, with an entry not added yet, and with one kept, whose secret counts where it isn't typed again
        var tried = await naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest { EntryKind = "greeter", Settings = new Dictionary<string, string> { ["words"] = "hi" } }, Token);
        Assert.Equal("hi", tried.Message);
        Assert.Equal("settings.needed", await KeyOfAsync(() => naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest { EntryKind = "greeter", Settings = new Dictionary<string, string> { ["words"] = "hi", ["style"] = "signed" } }, Token)));
        Assert.Equal("plugins.actionFailed", await KeyOfAsync(() => naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest { EntryKind = "greeter", Settings = new Dictionary<string, string> { ["words"] = "hi!" } }, Token)));
        var signed = await naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Signed")
        {
            Settings = new Dictionary<string, string> { ["words"] = "hi", ["style"] = "signed", ["signature"] = "s3cret" }
        }, Token);
        tried = await naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest { EntryKind = "greeter", EntryId = signed.Id, Settings = new Dictionary<string, string> { ["words"] = "hey", ["style"] = "signed" } }, Token);
        Assert.Equal("hey (6 signed)", tried.Message);
        Assert.Equal("plugins.noEntry", await KeyOfAsync(() => naqel.Plugins.RunActionAsync(Plugin, "try", new RunPluginActionRequest { EntryKind = "greeter", EntryId = "gone", Settings = new Dictionary<string, string> { ["words"] = "hi" } }, Token)));
    }

    [Fact]
    public async Task A_plugins_entries_are_checked_reach_the_plugin_keep_their_secrets_and_survive_a_restart()
    {
        InstallTestPlugin();
        var naqel = await StartAsync();
        await FolderAsync(naqel, "downloads", Downloads);
        await using var events = new EventRecorder(naqel);
        const string Plugin = "Naqel.TestPlugin";

        var kind = Assert.Single(Assert.Single(await naqel.Plugins.ListAsync(Token), plugin => plugin.Id == Plugin).EntryKinds);
        Assert.Equal(("greeter", "Greeter", "words, style, signature"), (kind.Kind, kind.Title, string.Join(", ", kind.Settings.Select(setting => setting.Key))));
        Assert.Equal(("Signed", "style", "signed"), (kind.Settings[1].ChoiceTitles["signed"], kind.Settings[2].VisibleWhen!.Key, Assert.Single(kind.Settings[2].VisibleWhen!.Values)));
        Assert.Empty(await naqel.Plugins.ListEntriesAsync(Plugin, Token));

        // Plain, a signature doesn't apply and isn't kept; signed, it's needed, kept encrypted and never shown
        var plain = await naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", " Plain ")
        {
            Settings = new Dictionary<string, string> { ["words"] = "good morning", ["signature"] = "unused" }
        }, Token);
        Assert.Equal(("Plain", 0), (plain.Name, plain.Secrets.Count));
        Assert.Equal(new Dictionary<string, string> { ["words"] = "good morning", ["style"] = "plain" }, plain.Settings);
        Assert.Equal("settings.needed", await KeyOfAsync(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Signed")
        {
            Settings = new Dictionary<string, string> { ["words"] = "regards", ["style"] = "signed" }
        }, Token)));
        var signed = await naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Signed")
        {
            Settings = new Dictionary<string, string> { ["words"] = "regards", ["style"] = "signed", ["signature"] = "s3cret-name" }
        }, Token);
        Assert.Equal(new Dictionary<string, string> { ["words"] = "regards", ["style"] = "signed" }, signed.Settings);
        Assert.Equal(["signature"], signed.Secrets);
        await events.WaitForAsync<PluginsChanged>(_ => true, "the plugins changed");

        // Checked as its kind's settings say, and by the plugin
        Assert.Equal("plugins.entryName", await KeyOfAsync(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", " ") { Settings = new Dictionary<string, string> { ["words"] = "hi" } }, Token)));
        Assert.Equal("plugins.noEntryKind", await KeyOfAsync(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("waver", "Wave"), Token)));
        Assert.Equal("settings.choice", await KeyOfAsync(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Odd") { Settings = new Dictionary<string, string> { ["words"] = "hi", ["style"] = "odd" } }, Token)));
        Assert.Equal("settings.unknown", await KeyOfAsync(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Odd") { Settings = new Dictionary<string, string> { ["words"] = "hi", ["colour"] = "blue" } }, Token)));
        var refused = await Assert.ThrowsAsync<NaqelException>(() => naqel.Plugins.AddEntryAsync(Plugin, new AddPluginEntryRequest("greeter", "Loud") { Settings = new Dictionary<string, string> { ["words"] = "hi!" } }, Token));
        Assert.Equal((NaqelErrorCode.InvalidArgument, "plugins.entryRefused", "Not saved: A greeter doesn't shout"), (refused.Code, refused.Key, refused.Message));

        async Task<string> GreetAsync(INaqel running, string name, string folder)
        {
            var job = await running.Jobs.AddAsync(new AddJobRequest(new Uri($"greeting:{name}")) { Destination = new Uri($"location://downloads/{folder}/") }, Token);
            await CompletedAsync(running, job.Id);
            return File.ReadAllText(Path.Combine(Downloads, folder, $"{name}.txt"));
        }

        Assert.Equal("good morning", await GreetAsync(naqel, "Plain", "plain"));
        Assert.Equal("regards s3cret-name", await GreetAsync(naqel, "Signed", "signed"));
        Assert.DoesNotContain(await DatabaseColumnAsync("SELECT coalesce(Secrets, '') FROM PluginEntries"), value => value.Contains("s3cret", StringComparison.Ordinal));

        // A change keeps the secret it isn't given, and the plugin has it at once and after a restart
        var changed = await naqel.Plugins.UpdateEntryAsync(Plugin, signed.Id, new UpdatePluginEntryRequest("Signed")
        {
            Settings = new Dictionary<string, string> { ["words"] = "kind regards", ["style"] = "signed" }
        }, Token);
        Assert.Equal((signed.Id, "signature"), (changed.Id, Assert.Single(changed.Secrets)));
        Assert.Equal("kind regards s3cret-name", await GreetAsync(naqel, "Signed", "changed"));
        await StopAsync(naqel);

        var again = await StartAsync();
        Assert.Equal(["Plain", "Signed"], (await again.Plugins.ListEntriesAsync(Plugin, Token)).Select(entry => entry.Name));
        Assert.Equal("kind regards s3cret-name", await GreetAsync(again, "Signed", "restarted"));

        // Plain again, the signature no longer applies, and is gone
        var unsigned = await again.Plugins.UpdateEntryAsync(Plugin, signed.Id, new UpdatePluginEntryRequest("Signed")
        {
            Settings = new Dictionary<string, string> { ["words"] = "bye" }
        }, Token);
        Assert.Empty(unsigned.Secrets);
        await again.Plugins.RemoveEntryAsync(Plugin, plain.Id, Token);
        Assert.Equal([signed.Id], (await again.Plugins.ListEntriesAsync(Plugin, Token)).Select(entry => entry.Id));
        Assert.Equal("plugins.noEntry", await KeyOfAsync(() => again.Plugins.RemoveEntryAsync(Plugin, plain.Id, Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => again.Plugins.UpdateEntryAsync(Plugin, plain.Id, new UpdatePluginEntryRequest("Plain"), Token)));
        Assert.Equal(NaqelErrorCode.NotFound, await CodeOfAsync(() => again.Plugins.ListEntriesAsync("Not.Loaded", Token)));
    }

    [Fact]
    public async Task Settings_are_checked_take_effect_and_are_announced()
    {
        var naqel = await StartAsync();
        await using var events = new EventRecorder(naqel);

        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { MaxActiveJobs = 0 }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { MaxBytesPerSecond = -1 }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Empty", " ")] }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource(" ", "/srv/feed")] }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("Naqel", "/srv/feed") { BuiltIn = true }] }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { PluginSources = [new PluginSource("One", "/srv/feed"), new PluginSource("Two", "/srv/feed ")] }, Token)));
        Assert.Equal(NaqelErrorCode.InvalidArgument, await CodeOfAsync(() => naqel.Settings.SetAsync(new NaqelSettings { DefaultDestination = new Uri("location://nowhere/") }, Token)));

        var set = await naqel.Settings.SetAsync(new NaqelSettings { MaxActiveJobs = 1, CheckSavedFiles = true }, Token);

        Assert.Equal((1, true), (set.MaxActiveJobs, set.CheckSavedFiles));
        Assert.Equal((1, true), (AppOf(naqel).Manager.MaxActiveJobs, AppOf(naqel).Manager.CheckSavedFiles));
        Assert.Equal(1, (await events.WaitForAsync<SettingsChanged>(_ => true, "the settings changed")).Settings.MaxActiveJobs);
        var info = await naqel.GetInfoAsync(Token);
        Assert.Equal(("1.2.3-test", true), (info.Version, info.LocalFiles));
        Assert.Equal([NaqelContract.Version], info.ContractVersions);
    }

    #endregion
}

/// <summary>
/// The contracts in-process, on <see cref="NaqelApp"/> itself.
/// </summary>
public sealed class NaqelAppTests : NaqelContractTests
{
    protected override async Task<INaqel> StartNaqelAsync(NaqelAppOptions options) =>
        await NaqelApp.StartAsync(options, TestContext.Current.CancellationToken);

    protected override ValueTask StopNaqelAsync(INaqel naqel) => ((NaqelApp)naqel).DisposeAsync();

    protected override NaqelApp AppOf(INaqel naqel) => (NaqelApp)naqel;
}
