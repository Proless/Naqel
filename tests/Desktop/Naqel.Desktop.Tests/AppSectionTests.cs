using Avalonia.Controls;
using Avalonia.Interactivity;
using Naqel.Desktop.Integration;

namespace Naqel.Desktop.Tests;

/// <summary>
/// The first start's question and the app's own settings below the servers: choosing whether this computer's Naqel is used, which
/// the app restarts for, and the system's options, which only an app without one shows there.
/// </summary>
public sealed class AppSectionTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "NaqelAppSectionTests", Guid.NewGuid().ToString("N"));
    private readonly FakeIntegration _integration = new();
    private int _restarts;

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    private AppSection Section(bool onlyServers, int unfinished = 0) => new(new AppUse(_data), onlyServers, _integration, () => Task.FromResult(unfinished), () => _restarts++);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task The_first_start_asks_once_and_the_window_goes_on(bool onlyServers) => TestApp.RunAsync(async () =>
    {
        var window = new WebWindow();
        window.Show();
        try
        {
            var asked = window.AskOnlyServersAsync();
            Assert.False(asked.IsCompleted);
            var question = window.FirstStart!;
            Assert.True(question.IsEffectivelyVisible);
            Click(onlyServers ? question.OnlyServers : question.ThisComputer);
            Assert.False(question.IsEnabled);
            Assert.Equal(onlyServers, await asked);
            Assert.Null(window.FirstStart);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task Turning_this_computer_off_says_what_stops_and_restarts_only_once_agreed() => TestApp.RunAsync(() =>
    {
        var section = Section(onlyServers: false, unfinished: 3);
        Assert.True(section.Both.IsChecked);
        // This computer's page has these
        Assert.Null(section.StartsWithSystem);
        Assert.Null(section.OpensTorrents);
        Assert.Null(section.Asks);

        section.OnlyServers.IsChecked = true;
        Assert.EndsWith("Unfinished transfers: 3", section.Asks, StringComparison.Ordinal);
        Click(section.Cancel);
        Assert.True(section.Both.IsChecked);
        Assert.Null(section.Asks);
        Assert.Null(new AppUse(_data).OnlyServers);

        section.OnlyServers.IsChecked = true;
        Click(section.Restart);
        Assert.True(new AppUse(_data).OnlyServers);
        Assert.Equal(1, _restarts);
    });

    [Fact]
    public Task With_only_servers_it_has_the_systems_options_and_turns_this_computer_on() => TestApp.RunAsync(() =>
    {
        var section = Section(onlyServers: true);
        Click(section.StartsWithSystem!);
        section.OpensTorrents!.IsChecked = true;
        Click(section.OpensTorrents);
        Assert.Equal((_integration.StartsWithSystem, _integration.OpensTorrents), (section.StartsWithSystem!.IsChecked, section.OpensTorrents.IsChecked));
        Assert.Null(section.Problem);

        // What the system refuses says why, and shows what it has
        _integration.Refuse = true;
        var had = _integration.OpensTorrents;
        section.OpensTorrents.IsChecked = !had;
        Click(section.OpensTorrents);
        Assert.Equal("Access to the registry key is denied.", section.Problem);
        Assert.Equal(had, section.OpensTorrents.IsChecked);

        section.Both.IsChecked = true;
        Assert.StartsWith("Naqel restarts and also transfers on this computer.", section.Asks, StringComparison.Ordinal);
        Click(section.Restart);
        Assert.False(new AppUse(_data).OnlyServers);
        Assert.Equal(1, _restarts);
    });

    [Fact]
    public Task A_choice_that_cant_be_kept_says_why_and_nothing_restarts() => TestApp.RunAsync(() =>
    {
        // A file where the data folder should be
        Directory.CreateDirectory(Path.GetDirectoryName(_data)!);
        File.WriteAllText(_data, "");
        try
        {
            var section = Section(onlyServers: true);
            section.Both.IsChecked = true;
            Click(section.Restart);
            Assert.False(string.IsNullOrEmpty(section.Problem));
            Assert.Equal(0, _restarts);
        }
        finally
        {
            File.Delete(_data);
        }
    });

    [Fact]
    public Task Before_it_ends_while_files_are_saved_the_window_asks() => TestApp.RunAsync(() =>
    {
        var window = new WebWindow();
        window.Show();
        try
        {
            var stopped = 0;
            window.AskStopSaving(() => stopped++);
            window.UpdateLayout();
            var buttons = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Button>().Where(button => button.Content is "Keep saving" or "Stop saving").ToList();
            Assert.Equal(["Keep saving", "Stop saving"], buttons.Select(button => (string)button.Content!));
            Click(buttons[0]);
            Assert.Equal(0, stopped);
            Click(buttons[1]);
            Assert.Equal(1, stopped);
        }
        finally
        {
            window.Close();
        }
    });

    private sealed class FakeIntegration : IDesktopIntegration
    {
        public bool Refuse { get; set; }

        public bool CanStartWithSystem => true;

        public bool StartsWithSystem { get; private set; }

        public bool CanOpenTorrents => true;

        public bool OpensTorrents { get; private set; }

        public void SetStartsWithSystem(bool start) => StartsWithSystem = Refuse ? throw new UnauthorizedAccessException("Access to the registry key is denied.") : start;

        public void SetOpensTorrents(bool open) => OpensTorrents = Refuse ? throw new UnauthorizedAccessException("Access to the registry key is denied.") : open;
    }
}
