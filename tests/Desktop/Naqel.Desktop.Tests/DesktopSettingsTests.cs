using Avalonia.Controls;
using Avalonia.Interactivity;
using Naqel.Desktop.Integration;

namespace Naqel.Desktop.Tests;

/// <summary>
/// The first start's question and the app's own settings with only servers: using this computer's Naqel too, which the app restarts
/// for, and the system's options.
/// </summary>
public sealed class DesktopSettingsTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "NaqelDesktopSettingsTests", Guid.NewGuid().ToString("N"));
    private readonly FakeIntegration _integration = new();
    private int _restarts;

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    private DesktopSettingsPanel Settings() => new(new AppUse(_data), _integration, () => _restarts++, () => { });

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
    public Task With_only_servers_it_has_the_systems_options_and_turns_this_computer_on() => TestApp.RunAsync(() =>
    {
        var settings = Settings();
        Assert.True(settings.OnlyServers.IsChecked);
        Click(settings.StartsWithSystem!);
        settings.OpensTorrents!.IsChecked = true;
        Click(settings.OpensTorrents);
        Assert.Equal((_integration.StartsWithSystem, _integration.OpensTorrents), (settings.StartsWithSystem!.IsChecked, settings.OpensTorrents.IsChecked));
        Assert.Null(settings.Problem);

        // What the system refuses says why, and shows what it has
        _integration.Refuse = true;
        var had = _integration.OpensTorrents;
        settings.OpensTorrents.IsChecked = !had;
        Click(settings.OpensTorrents);
        Assert.Equal("Access to the registry key is denied.", settings.Problem);
        Assert.Equal(had, settings.OpensTorrents.IsChecked);

        settings.Both.IsChecked = true;
        Assert.True(settings.Asks);
        Click(settings.Cancel);
        Assert.True(settings.OnlyServers.IsChecked);
        Assert.False(settings.Asks);
        Assert.Null(new AppUse(_data).OnlyServers);
        settings.Both.IsChecked = true;
        Click(settings.Restart);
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
            var settings = Settings();
            settings.Both.IsChecked = true;
            Click(settings.Restart);
            Assert.False(string.IsNullOrEmpty(settings.Problem));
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
