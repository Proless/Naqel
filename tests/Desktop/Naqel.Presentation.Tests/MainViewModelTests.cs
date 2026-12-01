using System.Text.Json;
using Naqel.Application;
using Naqel.Contracts;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;

namespace Naqel.Presentation.Tests;

/// <summary>
/// The window's view models on a real Naqel: what the user does through them reaches Naqel, and what Naqel reports
/// reaches them, on the UI thread.
/// </summary>
public sealed class MainViewModelTests : IAsyncLifetime
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "NaqelPresentationTests", Guid.NewGuid().ToString("N"));
    private readonly FakeDesktop _desktop = new();
    private NaqelApp? _app;
    private MainViewModel? _main;

    private string Downloads => Path.Combine(_temp, "downloads");

    private MainViewModel Main => _main!;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_main != null)
        {
            await _main.DisposeAsync();
        }
        if (_app != null)
        {
            await _app.DisposeAsync();
        }
        _desktop.Dispose();
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A loaded plugin's assembly stays open until the process ends
        }
    }

    // Starts Naqel with a downloads folder, and the window's view models on it
    private async Task StartAsync(params BuiltInPlugin[] builtIns)
    {
        var options = new NaqelAppOptions { DataDirectory = Path.Combine(_temp, "data"), DefaultPluginSources = [], ProgressInterval = TimeSpan.FromMilliseconds(20) };
        foreach (var builtIn in builtIns)
        {
            options.BuiltIns.Add(builtIn);
        }
        _app = await NaqelApp.StartAsync(options, TestContext.Current.CancellationToken);
        await _app.Locations.AddAsync(new AddLocationRequest("downloads", NaqelApp.FolderKind) { Settings = new Dictionary<string, string> { ["path"] = Downloads } });
        _main = new MainViewModel(_app, _desktop);
        await _main.StartAsync();
    }

    private string WriteFile(string name, string content)
    {
        var path = Path.Combine(_temp, "in", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static Task CompletedAsync(JobViewModel job) =>
        Eventually.Async(() => job.State == JobState.Completed, $"{job.Name} completed");

    [Fact]
    public Task Links_added_in_the_window_become_jobs_that_show_their_progress_and_tell_when_done() => _desktop.RunAsync(async () =>
    {
        await StartAsync();
        var file = WriteFile("a.txt", "hello");

        await Main.Jobs.AddCommand.RunAsync();
        var add = Main.Jobs.AddLinks!;
        await Eventually.Async(() => add.Destination != null, "the destinations were listed");
        Assert.Equal("downloads", add.Destination!.Title);
        Assert.True(add.CanPickFolder);
        add.Links = new Uri(file) + Environment.NewLine + "  " + Environment.NewLine;
        add.Labels = "docs, later";
        await add.StartCommand.RunAsync();

        Assert.Null(Main.Jobs.AddLinks);
        await Eventually.Async(() => Main.Jobs.Jobs.Count == 1, "the job was listed");
        var job = Main.Jobs.Jobs[0];
        await CompletedAsync(job);
        Assert.Equal("a.txt", job.Name);
        Assert.Equal(1, job.Fraction);
        Assert.Equal(["docs", "later"], job.Job.Labels.Order());
        Assert.Equal("hello", File.ReadAllText(Path.Combine(Downloads, "a.txt")));
        await Eventually.Async(() => _desktop.Notified.Any(n => n.Title == "Download complete" && n.Message == "a.txt"), "the user was told");
    });

    [Fact]
    public Task The_side_bar_lists_downloads_by_state_with_counts_and_new_links_show_them_all() => _desktop.RunAsync(async () =>
    {
        var protectedFiles = new ProtectedResolver("open sesame");
        protectedFiles.Files["secret.bin"] = [1, 2, 3];
        await StartAsync(new BuiltInPlugin("test.protected", registry => registry.AddSourceResolver(protectedFiles, ResolverRole.Site)));
        var downloads = Main.Navigation[0];
        var active = downloads.Children.Single(item => item.Filter == JobFilter.Active);
        var completed = downloads.Children.Single(item => item.Filter == JobFilter.Completed);
        var failed = downloads.Children.Single(item => item.Filter == JobFilter.Failed);
        Assert.Null(downloads.Section);
        Assert.Same(Main.Sections[0], Main.Section);

        Main.Jobs.OpenAddLinks(new Uri(WriteFile("done.txt", "done")) + Environment.NewLine + "protected:secret.bin");
        var add = Main.Jobs.AddLinks!;
        await Eventually.Async(() => add.Destination != null, "the destinations were listed");
        await add.StartCommand.RunAsync();
        await Eventually.Async(() => Main.Jobs.CompletedCount == 1 && Main.Jobs.ActiveCount == 1, "one completed and one waits for an answer");
        Assert.Equal("1", completed.Badge);
        Assert.Equal("1", active.Badge);
        Assert.Null(failed.Badge);

        Main.SelectedNavigation = completed;
        Assert.Same(Main.Sections[0], Main.Section);
        Assert.Equal("Completed downloads", Main.Jobs.Title);
        Assert.Equal(["done.txt"], Main.Jobs.Shown.Select(job => job.Name));

        Main.SelectedNavigation = active;
        Assert.Equal(["secret.bin"], Main.Jobs.Shown.Select(job => job.Name));

        // Declining fails the job, which then leaves the active ones for the failed
        await Eventually.Async(() => Main.Question != null, "the question was asked");
        await Main.Question!.DeclineCommand.RunAsync();
        await Eventually.Async(() => Main.Jobs.FailedCount == 1, "the job failed");
        Assert.Empty(Main.Jobs.Shown);
        Assert.True(Main.Jobs.IsFilteredEmpty);
        Assert.Null(active.Badge);
        Assert.Equal("1", failed.Badge);
        Assert.Equal("1", completed.Badge);

        // Another section, then links handed over: the downloads come back with all of them
        Main.Section = Main.Sections[2];
        Assert.Equal("Plugins", Main.SelectedNavigation!.Title);
        Main.AddLinks([]);
        Assert.Same(Main.Sections[0], Main.Section);
        Assert.Equal(JobFilter.All, Main.Jobs.Filter);
        Assert.Equal(2, Main.Jobs.Shown.Count);
        await Main.Jobs.AddLinks!.CancelCommand.RunAsync();
    });

    [Fact]
    public Task Links_that_cant_be_added_stay_with_why_and_the_others_are_added() => _desktop.RunAsync(async () =>
    {
        await StartAsync();
        var file = WriteFile("b.txt", "b");
        Main.Jobs.OpenAddLinks(string.Join(Environment.NewLine, "not a link", new Uri(file).ToString(), "nothing://handles/this"));
        var add = Main.Jobs.AddLinks!;
        await Eventually.Async(() => add.Destination != null, "the destinations were listed");

        await add.StartCommand.RunAsync();

        Assert.Same(add, Main.Jobs.AddLinks);
        Assert.Equal(2, add.Problems.Count);
        Assert.Equal(["not a link", "nothing://handles/this"], add.Links.Split(Environment.NewLine));
        await Eventually.Async(() => Main.Jobs.Jobs.Count == 1, "the good link was added");
        await add.CancelCommand.RunAsync();
        Assert.Null(Main.Jobs.AddLinks);
    });

    [Fact]
    public Task A_plugins_question_is_asked_in_the_dialog_and_answering_it_lets_the_job_go_on() => _desktop.RunAsync(async () =>
    {
        var protectedFiles = new ProtectedResolver("open sesame");
        protectedFiles.Files["secret.bin"] = [1, 2, 3];
        await StartAsync(new BuiltInPlugin("test.protected", registry => registry.AddSourceResolver(protectedFiles, ResolverRole.Site)));
        Main.Jobs.OpenAddLinks("protected:secret.bin");
        var add = Main.Jobs.AddLinks!;
        await Eventually.Async(() => add.Destination != null, "the destinations were listed");
        await add.StartCommand.RunAsync();

        await Eventually.Async(() => Main.Question != null, "the question was asked");
        var question = Main.Question!;
        Assert.True(question.NeedsSecret);
        // The question can come before its job is listed; its name follows then
        await Eventually.Async(() => question.JobName == "secret.bin", "the question names its job");
        await Eventually.Async(() => Main.Jobs.Jobs.Single().State == JobState.NeedsAttention, "the job needs attention");
        question.Answer = "open sesame";
        await question.SubmitCommand.RunAsync();

        await Eventually.Async(() => Main.Question == null, "the question went away");
        await CompletedAsync(Main.Jobs.Jobs.Single());
        Assert.Contains(_desktop.Notified, n => n.Title == "Naqel needs an answer");
    });

    [Fact]
    public Task A_question_asked_before_its_job_is_listed_names_the_job_once_it_is() => _desktop.RunAsync(async () =>
    {
        await StartAsync();
        var job = new JobInfo
        {
            Id = "late-job",
            Reference = new Uri("https://example.test/late.bin"),
            Destination = new Uri("location://downloads/"),
            Engine = "naqel",
            State = JobState.NeedsAttention
        };

        // A question can come before the event that adds its job, which goes through the manager's observers
        Main.Apply(new InteractionAsked { Interaction = new InteractionInfo("late-question", new InteractionRequest(InteractionKind.Secret, "Password?") { JobId = job.Id }, DateTimeOffset.UtcNow) });
        Assert.Null(Main.Question!.JobName);
        Main.Apply(new JobChanged { Kind = JobEventKind.Added, Job = job });

        Assert.Equal("late.bin", Main.Question!.JobName);
    });

    [Fact]
    public Task Each_button_is_enabled_only_while_it_has_something_to_do() => _desktop.RunAsync(async () =>
    {
        var protectedFiles = new ProtectedResolver("open sesame");
        protectedFiles.Files["secret.bin"] = [1, 2, 3];
        await StartAsync(new BuiltInPlugin("test.protected", registry => registry.AddSourceResolver(protectedFiles, ResolverRole.Site)));
        var jobs = Main.Jobs;

        // Nothing yet: only adding links
        Assert.True(jobs.AddCommand.CanRun());
        Assert.False(jobs.PauseAllCommand.CanRun());
        Assert.False(jobs.ResumeAllCommand.CanRun());
        Assert.False(jobs.RemoveCompletedCommand.CanRun());
        Assert.False(jobs.RemoveCommand.CanRun());

        // Adding needs links, and somewhere to put them
        await jobs.AddCommand.RunAsync();
        var add = jobs.AddLinks!;
        await Eventually.Async(() => add.Destination != null, "the destinations were listed");
        Assert.False(add.StartCommand.CanRun());
        add.Links = "  " + Environment.NewLine;
        Assert.False(add.StartCommand.CanRun());
        add.Links = new Uri(WriteFile("done.txt", "done")) + Environment.NewLine + "protected:secret.bin";
        Assert.True(add.StartCommand.CanRun());
        await add.StartCommand.RunAsync();

        // A job done can be cleared; one waiting for an answer can be paused
        await Eventually.Async(() => jobs.CompletedCount == 1 && jobs.Jobs.Any(job => job.State == JobState.NeedsAttention), "one done, one waiting");
        Assert.True(jobs.RemoveCompletedCommand.CanRun());
        Assert.True(jobs.PauseAllCommand.CanRun());
        Assert.False(jobs.ResumeAllCommand.CanRun());

        // The question's OK needs an answer
        await Eventually.Async(() => Main.Question != null, "the question was asked");
        var question = Main.Question!;
        Assert.False(question.SubmitCommand.CanRun());
        question.Answer = "open sesame";
        Assert.True(question.SubmitCommand.CanRun());
        question.Answer = " ";
        Assert.False(question.SubmitCommand.CanRun());
        Assert.True(question.DeclineCommand.CanRun());
        Assert.False(question.OpenUrlCommand.CanRun());

        // Paused, it can be resumed and not paused again; resumed, the other way round
        await jobs.PauseAllCommand.RunAsync();
        await Eventually.Async(() => jobs.Jobs.Any(job => job.State == JobState.Paused), "the job paused");
        Assert.False(jobs.PauseAllCommand.CanRun());
        Assert.True(jobs.ResumeAllCommand.CanRun());
        var paused = jobs.Jobs.Single(job => job.State == JobState.Paused);
        Assert.False(paused.PauseCommand.CanRun());
        Assert.True(paused.ResumeCommand.CanRun());
        await jobs.ResumeAllCommand.RunAsync();
        await Eventually.Async(() => paused.State != JobState.Paused, "the job resumed");
        Assert.False(jobs.ResumeAllCommand.CanRun());

        // Removing needs a job selected
        jobs.Selected = jobs.Jobs.Single(job => job.State == JobState.Completed);
        Assert.True(jobs.RemoveCommand.CanRun());
        Assert.True(jobs.RemoveWithDataCommand.CanRun());
        await jobs.RemoveCompletedCommand.RunAsync();
        await Eventually.Async(() => jobs.CompletedCount == 0, "the completed job went away");
        Assert.Null(jobs.Selected);
        Assert.False(jobs.RemoveCommand.CanRun());
        Assert.False(jobs.RemoveCompletedCommand.CanRun());
    });

    [Fact]
    public Task Removing_a_job_with_its_data_asks_first_and_only_a_yes_deletes() => _desktop.RunAsync(async () =>
    {
        await StartAsync();
        var job = await _app!.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("c.txt", "c"))) { Destination = new Uri("location://downloads/") });
        await Eventually.Async(() => Main.Jobs.Jobs.Any(j => j.Id == job.Id && j.State == JobState.Completed), "the job completed");
        Main.Jobs.Selected = Main.Jobs.Jobs.Single();

        var no = Main.Jobs.RemoveWithDataCommand.RunAsync();
        await Eventually.Async(() => Main.Confirmation != null, "it asked");
        await Main.Confirmation!.NoCommand.RunAsync();
        await no;
        Assert.Single(Main.Jobs.Jobs);
        Assert.Null(Main.Confirmation);

        var yes = Main.Jobs.RemoveWithDataCommand.RunAsync();
        await Eventually.Async(() => Main.Confirmation != null, "it asked again");
        await Main.Confirmation!.YesCommand.RunAsync();
        await yes;
        await Eventually.Async(() => Main.Jobs.Jobs.Count == 0, "the job went away");
        Assert.Null(Main.Jobs.Selected);
        Assert.False(File.Exists(Path.Combine(Downloads, "c.txt")));
    });

    [Fact]
    public Task A_jobs_limits_are_checked_as_typed_and_applied_while_it_runs() => _desktop.RunAsync(async () =>
    {
        // A job waiting for its question's answer stays running, so its limits change while it runs
        var protectedFiles = new ProtectedResolver("open sesame");
        protectedFiles.Files["secret.bin"] = [1, 2, 3];
        await StartAsync(new BuiltInPlugin("test.protected", registry => registry.AddSourceResolver(protectedFiles, ResolverRole.Site)));
        var job = await _app!.Jobs.AddAsync(new AddJobRequest(new Uri("protected:secret.bin")) { Destination = new Uri("location://downloads/") });
        await Eventually.Async(() => Main.Jobs.Jobs.SingleOrDefault()?.State == JobState.NeedsAttention, "the job waits");
        var view = Main.Jobs.Jobs.Single();

        // Nothing to apply until the limits change, and limits that aren't numbers say why instead
        Assert.False(view.ApplyLimitsCommand.CanRun());
        view.LimitText = "fast";
        Assert.False(view.ApplyLimitsCommand.CanRun());
        Assert.Equal("The speed limit is a number of KB/s", view.LimitsProblem);
        view.LimitText = "";
        view.ConnectionsText = "-1";
        Assert.Equal("The connections are a whole number", view.LimitsProblem);

        view.LimitText = "256";
        view.ConnectionsText = "2";
        Assert.Null(view.LimitsProblem);
        await view.ApplyLimitsCommand.RunAsync();

        Assert.Null(view.Error);
        var limits = (await _app.Jobs.GetAsync(job.Id)).Limits;
        Assert.Equal((256 * 1000L, (int?)2), (limits.MaxBytesPerSecond, limits.MaxConnections));
        Assert.Equal("256", view.LimitText);
        Assert.False(view.ApplyLimitsCommand.CanRun());
    });

    [Fact]
    public Task A_location_is_added_from_its_kinds_settings_with_a_picked_folder_and_removed_after_a_yes() => _desktop.RunAsync(async () =>
    {
        await StartAsync();
        var locations = Main.Locations;
        Assert.Equal("folder", locations.NewKind!.Kind);
        var path = Assert.Single(locations.NewSettings);
        Assert.True(path.CanBrowse);
        _desktop.FolderToPick = Path.Combine(_temp, "music");

        locations.NewName = "music";
        await path.BrowseCommand.RunAsync();
        await locations.AddCommand.RunAsync();

        Assert.Null(locations.Error);
        await Eventually.Async(() => locations.Locations.Any(location => location.Name == "music"), "the location was listed");
        Assert.Equal(_desktop.FolderToPick, locations.Locations.Single(location => location.Name == "music").Settings["path"]);
        Assert.Equal("", locations.NewName);

        // A name a location has can't be added again, whatever its case; a new one can, with its folder
        Assert.False(locations.AddCommand.CanRun());
        locations.NewSettings.Single().Value = Path.Combine(_temp, "videos");
        locations.NewName = "videos";
        Assert.True(locations.AddCommand.CanRun());
        locations.NewName = "Music";
        Assert.False(locations.AddCommand.CanRun());
        locations.NewName = "  ";
        Assert.False(locations.AddCommand.CanRun());

        locations.Selected = locations.Locations.Single(location => location.Name == "music");
        var removing = locations.RemoveCommand.RunAsync();
        await Eventually.Async(() => Main.Confirmation != null, "it asked");
        await Main.Confirmation!.YesCommand.RunAsync();
        await removing;
        await Eventually.Async(() => locations.Locations.All(location => location.Name != "music"), "the location went away");
    });

    [Fact]
    public Task A_plugins_settings_are_edited_as_inputs_and_a_secret_is_kept_without_being_shown() => _desktop.RunAsync(async () =>
    {
        var plugin = Path.Combine(_temp, "data", "plugins", "Naqel.TestPlugin");
        Directory.CreateDirectory(plugin);
        File.Copy(PluginPackages.TestPlugin, Path.Combine(plugin, "Naqel.TestPlugin.dll"));
        File.WriteAllText(Path.Combine(plugin, PluginManifest.FileName), JsonSerializer.Serialize(new PluginManifest
        {
            Id = "Naqel.TestPlugin",
            Name = "Test plugin",
            Version = "1.0.0",
            Contract = PluginContract.Version,
            Assembly = "Naqel.TestPlugin.dll"
        }));
        await StartAsync();
        var plugins = Main.Plugins;
        plugins.Selected = Assert.Single(plugins.Plugins);
        await Eventually.Async(() => plugins.Settings.Count == 3, "the settings were listed");

        var greeting = plugins.Settings.Single(setting => setting.Definition.Key == "greeting");
        var fail = plugins.Settings.Single(setting => setting.Definition.Key == "fail");
        var token = plugins.Settings.Single(setting => setting.Definition.Key == "token");
        Assert.Equal(("hello", false, SettingKind.Boolean), (greeting.Value, fail.IsOn, fail.Kind));
        // Nothing to save until a setting changes
        Assert.False(plugins.SaveSettingsCommand.CanRun());
        Assert.True(plugins.RemoveCommand.CanRun());
        greeting.Value = "hi";
        Assert.True(plugins.SaveSettingsCommand.CanRun());
        token.Value = "t0ken";
        await plugins.SaveSettingsCommand.RunAsync();

        await Eventually.Async(() => plugins.Settings.Count == 3 && plugins.Settings.Single(s => s.Definition.Key == "token").IsSet, "the settings were listed again");
        Assert.Equal("hi", plugins.Settings.Single(setting => setting.Definition.Key == "greeting").Value);
        var kept = plugins.Settings.Single(setting => setting.Definition.Key == "token");
        Assert.Null(kept.Value);
        Assert.False(kept.IsChanged);
        Assert.Equal("Kept; type to replace", kept.Placeholder);
        Assert.False(plugins.SaveSettingsCommand.CanRun());
        var values = await _app!.Plugins.GetSettingsAsync("Naqel.TestPlugin");
        Assert.True(values.Single(value => value.Definition.Key == "token").IsSet);
    });

    [Fact]
    public Task Settings_that_arent_valid_say_why_and_valid_ones_are_kept() => _desktop.RunAsync(async () =>
    {
        await StartAsync();
        var settings = Main.Settings;
        Assert.Equal(3, settings.MaxActiveJobs);
        Assert.Equal(["downloads"], settings.Destinations.Select(destination => destination.Title));

        // Nothing to save until something changes, and nothing that isn't valid
        Assert.False(settings.SaveCommand.CanRun());
        settings.MaxActiveJobs = 0;
        Assert.False(settings.SaveCommand.CanRun());
        settings.MaxActiveJobs = null;
        Assert.False(settings.SaveCommand.CanRun());
        Assert.False(settings.Saved);

        settings.MaxActiveJobs = 4;
        settings.ConnectionsPerJob = 6;
        settings.LimitKilobytes = 512;
        settings.DefaultDestination = settings.Destinations[0];
        settings.PluginSources = "https://feed.test/a" + Environment.NewLine + Environment.NewLine + " https://feed.test/b ";
        await settings.SaveCommand.RunAsync();

        Assert.True(settings.Saved);
        var kept = await _app!.Settings.GetAsync();
        Assert.Equal((4, 512 * 1000L, new Uri("location://downloads/")), (kept.MaxActiveJobs, kept.MaxBytesPerSecond, kept.DefaultDestination));
        Assert.Equal(["https://feed.test/a", "https://feed.test/b"], kept.PluginSources);
        Assert.Equal(6, kept.ConnectionsPerJob);
    });
}
