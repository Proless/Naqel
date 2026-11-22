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

        Main.Jobs.AddCommand.Execute(null);
        var add = Main.Jobs.AddLinks!;
        await Eventually.Async(() => add.Destination != null, "the destinations were listed");
        Assert.Equal("downloads", add.Destination!.Title);
        Assert.True(add.CanPickFolder);
        add.Links = new Uri(file) + Environment.NewLine + "  " + Environment.NewLine;
        add.Labels = "docs, later";
        await add.StartCommand.ExecuteAsync(null);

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
    public Task Links_that_cant_be_added_stay_with_why_and_the_others_are_added() => _desktop.RunAsync(async () =>
    {
        await StartAsync();
        var file = WriteFile("b.txt", "b");
        Main.Jobs.OpenAddLinks(string.Join(Environment.NewLine, "not a link", new Uri(file).ToString(), "nothing://handles/this"));
        var add = Main.Jobs.AddLinks!;
        await Eventually.Async(() => add.Destination != null, "the destinations were listed");

        await add.StartCommand.ExecuteAsync(null);

        Assert.Same(add, Main.Jobs.AddLinks);
        Assert.Equal(2, add.Problems.Count);
        Assert.Equal(["not a link", "nothing://handles/this"], add.Links.Split(Environment.NewLine));
        await Eventually.Async(() => Main.Jobs.Jobs.Count == 1, "the good link was added");
        add.CancelCommand.Execute(null);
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
        await add.StartCommand.ExecuteAsync(null);

        await Eventually.Async(() => Main.Question != null, "the question was asked");
        var question = Main.Question!;
        Assert.True(question.NeedsSecret);
        Assert.Equal("secret.bin", question.JobName);
        await Eventually.Async(() => Main.Jobs.Jobs.Single().State == JobState.NeedsAttention, "the job needs attention");
        question.Answer = "open sesame";
        await question.SubmitCommand.ExecuteAsync(null);

        await Eventually.Async(() => Main.Question == null, "the question went away");
        await CompletedAsync(Main.Jobs.Jobs.Single());
        Assert.Contains(_desktop.Notified, n => n.Title == "Naqel needs an answer");
    });

    [Fact]
    public Task Removing_a_job_with_its_data_asks_first_and_only_a_yes_deletes() => _desktop.RunAsync(async () =>
    {
        await StartAsync();
        var job = await _app!.Jobs.AddAsync(new AddJobRequest(new Uri(WriteFile("c.txt", "c"))) { Destination = new Uri("location://downloads/") });
        await Eventually.Async(() => Main.Jobs.Jobs.Any(j => j.Id == job.Id && j.State == JobState.Completed), "the job completed");
        Main.Jobs.Selected = Main.Jobs.Jobs.Single();

        var no = Main.Jobs.RemoveWithDataCommand.ExecuteAsync(null);
        await Eventually.Async(() => Main.Confirmation != null, "it asked");
        Main.Confirmation!.NoCommand.Execute(null);
        await no;
        Assert.Single(Main.Jobs.Jobs);
        Assert.Null(Main.Confirmation);

        var yes = Main.Jobs.RemoveWithDataCommand.ExecuteAsync(null);
        await Eventually.Async(() => Main.Confirmation != null, "it asked again");
        Main.Confirmation!.YesCommand.Execute(null);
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

        view.LimitText = "fast";
        await view.ApplyLimitsCommand.ExecuteAsync(null);
        Assert.NotNull(view.Error);

        view.LimitText = "256";
        view.ConnectionsText = "2";
        await view.ApplyLimitsCommand.ExecuteAsync(null);

        Assert.Null(view.Error);
        var limits = (await _app.Jobs.GetAsync(job.Id)).Limits;
        Assert.Equal((256 * 1024L, (int?)2), (limits.MaxBytesPerSecond, limits.MaxConnections));
        Assert.Equal("256", view.LimitText);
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
        await path.BrowseCommand.ExecuteAsync(null);
        await locations.AddCommand.ExecuteAsync(null);

        Assert.Null(locations.Error);
        await Eventually.Async(() => locations.Locations.Any(location => location.Name == "music"), "the location was listed");
        Assert.Equal(_desktop.FolderToPick, locations.Locations.Single(location => location.Name == "music").Settings["path"]);
        Assert.Equal("", locations.NewName);

        locations.NewName = "music";
        await locations.AddCommand.ExecuteAsync(null);
        Assert.NotNull(locations.Error);

        locations.Selected = locations.Locations.Single(location => location.Name == "music");
        var removing = locations.RemoveCommand.ExecuteAsync(null);
        await Eventually.Async(() => Main.Confirmation != null, "it asked");
        Main.Confirmation!.YesCommand.Execute(null);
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
        greeting.Value = "hi";
        token.Value = "t0ken";
        await plugins.SaveSettingsCommand.ExecuteAsync(null);

        await Eventually.Async(() => plugins.Settings.Count == 3 && plugins.Settings.Single(s => s.Definition.Key == "token").IsSet, "the settings were listed again");
        Assert.Equal("hi", plugins.Settings.Single(setting => setting.Definition.Key == "greeting").Value);
        var kept = plugins.Settings.Single(setting => setting.Definition.Key == "token");
        Assert.Null(kept.Value);
        Assert.False(kept.IsChanged);
        Assert.Equal("Kept; type to replace", kept.Placeholder);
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

        settings.MaxActiveJobs = 0;
        await settings.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(settings.Error);
        Assert.False(settings.Saved);

        settings.MaxActiveJobs = 4;
        settings.ConnectionsPerJob = 6;
        settings.LimitKilobytes = 512;
        settings.DefaultDestination = settings.Destinations[0];
        settings.PluginSources = "https://feed.test/a" + Environment.NewLine + Environment.NewLine + " https://feed.test/b ";
        await settings.SaveCommand.ExecuteAsync(null);

        Assert.True(settings.Saved);
        var kept = await _app!.Settings.GetAsync();
        Assert.Equal((4, 512 * 1024L, new Uri("location://downloads/")), (kept.MaxActiveJobs, kept.MaxBytesPerSecond, kept.DefaultDestination));
        Assert.Equal(["https://feed.test/a", "https://feed.test/b"], kept.PluginSources);
        Assert.Equal(6, kept.ConnectionsPerJob);
    });
}
