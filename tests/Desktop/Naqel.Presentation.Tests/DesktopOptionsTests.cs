namespace Naqel.Presentation.Tests;

/// <summary>
/// The desktop's own options: a switch changes the system's setting at once, and one the system refuses shows why
/// and goes back to what the system has.
/// </summary>
public sealed class DesktopOptionsTests
{
    [Fact]
    public void The_switches_show_the_systems_settings_and_change_them_at_once()
    {
        var system = new FakeIntegration { StartsWithSystem = true };
        var options = new DesktopOptionsViewModel(system);
        Assert.True(options.StartsWithSystem);
        Assert.False(options.OpensTorrents);
        Assert.Equal(0, system.Changes);

        options.OpensTorrents = true;
        options.StartsWithSystem = false;

        Assert.True(system.OpensTorrents);
        Assert.False(system.StartsWithSystem);
        Assert.Equal(2, system.Changes);
        Assert.Null(options.Error);
    }

    [Fact]
    public void A_change_the_system_refuses_shows_why_and_the_switch_goes_back()
    {
        var system = new FakeIntegration { Refuse = true };
        var options = new DesktopOptionsViewModel(system);

        options.StartsWithSystem = true;

        Assert.False(options.StartsWithSystem);
        Assert.Equal("Access denied", options.Error);
    }

    private sealed class FakeIntegration : IDesktopIntegration
    {
        public bool Refuse { get; init; }

        public int Changes { get; private set; }

        public bool CanStartWithSystem => true;

        public bool StartsWithSystem { get; set; }

        public bool CanOpenTorrents => true;

        public bool OpensTorrents { get; set; }

        public void SetStartsWithSystem(bool start) => Change(() => StartsWithSystem = start);

        public void SetOpensTorrents(bool open) => Change(() => OpensTorrents = open);

        private void Change(Action change)
        {
            if (Refuse)
            {
                throw new UnauthorizedAccessException("Access denied");
            }
            Changes++;
            change();
        }
    }
}
