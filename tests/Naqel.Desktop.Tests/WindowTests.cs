using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Naqel.Application;
using Naqel.Contracts;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Desktop.Integration;
using Naqel.Presentation;

namespace Naqel.Desktop.Tests;

/// <summary>
/// The app as the tests run it: its styles and templates, drawn by Skia without a screen.
/// </summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont();
}

/// <summary>
/// The window on a real Naqel: every section shows what Naqel has, and the dialogs open when they should. Each test
/// saves a screenshot of what it checked into the test output's screenshots folder.
/// </summary>
public sealed class WindowTests
{
    // One UI thread for all the tests, with the app's styles and templates; each test runs on it
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    private static Task OnUiAsync(Func<Task> test) => Session.Dispatch(async () =>
    {
        await test();
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Downloads_show_each_job_with_its_progress_and_the_selected_ones_parts() => OnUiAsync(async () =>
    {
        var slow = new SlowResolver();
        slow.Sources["movie.mkv"] = new SlowSource(new byte[8 * 1024 * 1024], "movie.mkv", TimeSpan.FromMilliseconds(3));
        await using var window = await TestWindow.StartAsync(new BuiltInPlugin("test.slow", registry => registry.AddSourceResolver(slow, ResolverRole.Site)));
        var done = await window.Naqel.Jobs.AddAsync(new AddJobRequest(new Uri(window.WriteFile("notes.txt", "hello"))));
        await window.UntilAsync(() => window.Main.Jobs.Jobs.FirstOrDefault()?.State == JobState.Completed, "the first job completed");
        // A speed limit keeps it moving long enough to look at its parts
        await window.Naqel.Jobs.AddAsync(new AddJobRequest(new Uri("slow:movie.mkv")) { Limits = new JobLimits { MaxBytesPerSecond = 1024 * 1024 } });

        await window.UntilAsync(() => window.Main.Jobs.Jobs.Count == 2 && window.Main.Jobs.Jobs[1].Files.FirstOrDefault()?.Parts.Count == 4, "the movie moves in four parts");
        window.Main.Jobs.Selected = window.Main.Jobs.Jobs[1];
        await window.UntilAsync(() => window.Shows("4 parts, 4 connected"), "the details show the parts");

        Assert.True(window.Shows("notes.txt"));
        Assert.True(window.Shows("Completed"));
        Assert.True(window.Shows("movie.mkv"));
        Assert.True(window.Shows("Transferring"));
        Assert.True(window.Shows("Apply limits"));
        Assert.Equal("4", window.Main.Jobs.Jobs[1].ConnectionsText);
        // The button, not just its command: it hears to check again when the selection changes
        Assert.True(window.ButtonEnabled("Remove and delete files"));
        Assert.NotNull(done);
        window.Save("downloads");
    });

    [Fact]
    public Task Adding_links_opens_a_dialog_with_the_links_and_where_they_go() => OnUiAsync(async () =>
    {
        await using var window = await TestWindow.StartAsync();

        window.Main.AddLinks(["https://example.test/a.iso", "https://example.test/b.iso"]);
        await window.UntilAsync(() => window.Main.Jobs.AddLinks?.Destination != null, "the destinations were listed");
        window.Save("add-links");

        Assert.True(window.Shows("Add links"));
        Assert.True(window.Shows("Choose folder…"));
        Assert.Contains("b.iso", window.Main.Jobs.AddLinks!.Links, StringComparison.Ordinal);
    });

    [Fact]
    public Task A_plugins_question_opens_a_dialog_over_the_window() => OnUiAsync(async () =>
    {
        var protectedFiles = new ProtectedResolver("open sesame");
        protectedFiles.Files["secret.bin"] = [1, 2, 3];
        await using var window = await TestWindow.StartAsync(new BuiltInPlugin("test.protected", registry => registry.AddSourceResolver(protectedFiles, ResolverRole.Site)));

        await window.Naqel.Jobs.AddAsync(new AddJobRequest(new Uri("protected:secret.bin")));
        await window.UntilAsync(() => window.Shows("The password for secret.bin"), "the question was asked");

        Assert.True(window.Shows("About secret.bin"));
        Assert.True(window.Shows("Decline"));
        window.Save("question");
        window.Main.Question!.Answer = "open sesame";
        await window.Main.Question.SubmitCommand.ExecuteAsync(null);
        await window.UntilAsync(() => window.Main.Question == null && !window.Shows("The password for secret.bin"), "the dialog closed");
    });

    [Fact]
    public Task Removing_with_the_files_asks_first() => OnUiAsync(async () =>
    {
        await using var window = await TestWindow.StartAsync();
        await window.Naqel.Jobs.AddAsync(new AddJobRequest(new Uri(window.WriteFile("old.txt", "old"))));
        await window.UntilAsync(() => window.Main.Jobs.Jobs.FirstOrDefault()?.State == JobState.Completed, "the job completed");
        window.Main.Jobs.Selected = window.Main.Jobs.Jobs[0];

        var removing = window.Main.Jobs.RemoveWithDataCommand.ExecuteAsync(null);
        await window.UntilAsync(() => window.Shows("Remove old.txt and delete what it transferred?"), "it asked");
        window.Save("confirmation");
        window.Main.Confirmation!.NoCommand.Execute(null);
        await removing;

        Assert.Single(window.Main.Jobs.Jobs);
        Assert.False(window.Shows("Remove old.txt and delete what it transferred?"));
    });

    [Fact]
    public Task Each_section_shows_what_Naqel_has() => OnUiAsync(async () =>
    {
        await using var window = await TestWindow.StartAsync(new FakeIntegration(), notifier: null);

        window.Main.Section = window.Main.Sections.Single(section => section.Title == "Locations");
        await window.UntilAsync(() => window.Shows("New location"), "the locations show");
        Assert.True(window.Shows("downloads"));
        Assert.True(window.Shows("Browse…"));
        window.Save("locations");

        window.Main.Section = window.Main.Sections.Single(section => section.Title == "Plugins");
        await window.UntilAsync(() => window.Shows("Search the catalog") || window.Shows("Search"), "the plugins show");
        Assert.True(window.Shows("No plugins installed. Search the catalog to add some, such as HTTP."));
        window.Save("plugins");

        window.Main.Section = window.Main.Sections.Single(section => section.Title == "Accounts");
        await window.UntilAsync(() => window.Shows("No accounts yet."), "the accounts show");
        window.Save("accounts");

        window.Main.Section = window.Main.Sections.Single(section => section.Title == "Settings");
        await window.UntilAsync(() => window.Shows("Connections per new download"), "the settings show");
        Assert.True(window.Shows("This computer"));
        Assert.True(window.Shows("Start Naqel when I sign in, in the tray"));
        Assert.True(window.Shows("Open magnet links and torrent files with Naqel"));
        window.Save("settings");
    });

    [Fact]
    public Task Notifications_go_through_the_system_while_the_window_isnt_in_front() => OnUiAsync(async () =>
    {
        var notifier = new FakeNotifier();
        await using var window = await TestWindow.StartAsync(integration: null, notifier);
        var looking = false;
        var services = new DesktopServices(window.Window, notifier, () => looking);

        services.Notify("Download complete", "behind.iso");
        await window.UntilAsync(() => notifier.Shown.Contains("behind.iso"), "the system showed it");

        looking = true;
        services.Notify("Download complete", "looking.iso");
        await window.UntilAsync(() => window.Shows("looking.iso"), "the window showed it");
        Assert.DoesNotContain("looking.iso", notifier.Shown);
    });

    [Fact]
    public Task Without_the_system_notifications_show_in_the_window() => OnUiAsync(async () =>
    {
        var notifier = new FakeNotifier { Works = false };
        await using var window = await TestWindow.StartAsync(integration: null, notifier);
        var services = new DesktopServices(window.Window, notifier, () => false);

        services.Notify("Download complete", "fallback.iso");

        await window.UntilAsync(() => window.Shows("fallback.iso"), "the window showed it");
    });

    [Fact]
    public Task The_window_is_readable_in_the_dark_theme_too() => OnUiAsync(async () =>
    {
        var app = Avalonia.Application.Current!;
        app.RequestedThemeVariant = ThemeVariant.Dark;
        try
        {
            await using var window = await TestWindow.StartAsync();
            await window.Naqel.Jobs.AddAsync(new AddJobRequest(new Uri(window.WriteFile("dark.txt", "dark"))));
            await window.UntilAsync(() => window.Shows("dark.txt"), "the job shows");
            window.Save("downloads-dark");
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Default;
        }
    });

    [Fact]
    public Task Until_Naqel_starts_the_window_says_so_and_why_it_couldnt() => OnUiAsync(() =>
    {
        var window = new MainWindow();
        window.Show();
        Assert.True(TestWindow.Shows(window, "Starting Naqel…"));

        window.ShowProblem("Naqel is already running on /data.");

        Assert.True(TestWindow.Shows(window, "Naqel is already running on /data."));
        Assert.False(TestWindow.Shows(window, "Downloads"));
        window.Close();
        return Task.CompletedTask;
    });
}

/// <summary>
/// A window on a real Naqel in a temporary folder, with a downloads location as the default destination.
/// </summary>
internal sealed class TestWindow : IAsyncDisposable
{
    private readonly string _temp;

    private TestWindow(string temp, NaqelApp naqel, MainWindow window, MainViewModel main)
    {
        _temp = temp;
        Naqel = naqel;
        Window = window;
        Main = main;
    }

    public NaqelApp Naqel { get; }

    public MainWindow Window { get; }

    public MainViewModel Main { get; }

    public static Task<TestWindow> StartAsync(params BuiltInPlugin[] builtIns) => StartAsync(null, null, builtIns);

    public static async Task<TestWindow> StartAsync(IDesktopIntegration? integration, ISystemNotifier? notifier, params BuiltInPlugin[] builtIns)
    {
        var temp = Path.Combine(Path.GetTempPath(), "NaqelDesktopTests", Guid.NewGuid().ToString("N"));
        var options = new NaqelAppOptions { DataDirectory = Path.Combine(temp, "data"), DefaultPluginSources = [], ProgressInterval = TimeSpan.FromMilliseconds(20) };
        foreach (var builtIn in builtIns)
        {
            options.BuiltIns.Add(builtIn);
        }
        var naqel = await NaqelApp.StartAsync(options);
        var downloads = await naqel.Locations.AddAsync(new AddLocationRequest("downloads", NaqelApp.FolderKind)
        {
            Settings = new Dictionary<string, string> { ["path"] = Path.Combine(temp, "downloads") }
        });
        await naqel.Settings.SetAsync(new NaqelSettings { DefaultDestination = downloads.Uri });

        var window = new MainWindow();
        var main = new MainViewModel(naqel, new DesktopServices(window, notifier), integration);
        window.DataContext = main;
        window.Show();
        await main.StartAsync();
        return new TestWindow(temp, naqel, window, main);
    }

    public string WriteFile(string name, string content)
    {
        var path = Path.Combine(_temp, "in", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public bool Shows(string text) => Shows(Window, text);

    public bool ButtonEnabled(string content)
    {
        Shows(content);
        return Window.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && button.Content as string == content).IsEffectivelyEnabled;
    }

    // Whether any text the window draws now says exactly this
    public static bool Shows(Window window, string text)
    {
        // Templates are applied during layout, so what's just been shown has its texts only after a layout pass
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        return window.GetVisualDescendants().Any(visual => visual is TextBlock { IsEffectivelyVisible: true } block && block.Text == text)
            || window.GetVisualDescendants().Any(visual => visual is ContentPresenter { IsEffectivelyVisible: true } presenter && presenter.Content as string == text);
    }

    // Waits on the UI thread, so the window lays out and draws between looks
    public async Task UntilAsync(Func<bool> condition, string because)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Save("timed-out");
                Assert.Fail($"Timed out waiting until {because}");
            }
            await Task.Delay(10);
        }
    }

    public void Save(string name)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "screenshots"));
        Window.CaptureRenderedFrame()?.Save(Path.Combine(AppContext.BaseDirectory, "screenshots", name + ".png"), PngBitmapEncoderOptions.Default);
    }

    public async ValueTask DisposeAsync()
    {
        Window.Close();
        await Main.DisposeAsync();
        await Naqel.DisposeAsync();
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the system to clean up
        }
    }
}

internal sealed class FakeIntegration : IDesktopIntegration
{
    public bool CanStartWithSystem => true;

    public bool StartsWithSystem { get; private set; }

    public bool CanOpenTorrents => true;

    public bool OpensTorrents { get; private set; }

    public void SetStartsWithSystem(bool start) => StartsWithSystem = start;

    public void SetOpensTorrents(bool open) => OpensTorrents = open;
}

internal sealed class FakeNotifier : ISystemNotifier
{
    public bool Works { get; init; } = true;

    public List<string> Shown { get; } = [];

    public bool TryShow(string title, string message)
    {
        if (Works)
        {
            Shown.Add(message);
        }
        return Works;
    }
}
