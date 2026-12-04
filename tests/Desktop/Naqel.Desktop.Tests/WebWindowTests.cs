using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Naqel.Desktop.Tests;

/// <summary>
/// The web UI's window, as far as it can be tested without a web view, which the headless platform doesn't have: its
/// title bar.
/// </summary>
public sealed class WebWindowTests
{
    private static HeadlessUnitTestSession Session => TestApp.Session;

    [Fact]
    public Task Its_title_bar_takes_the_pointer_so_it_drags_the_window() => Session.Dispatch(() =>
    {
        var window = new WebWindow();
        window.Show();
        try
        {
            // Hit testing goes by what was drawn
            window.CaptureRenderedFrame()?.Dispose();
            // The empty middle of the title bar is the system's to drag the window by; only what takes the pointer can be
            var hit = window.InputHitTest(new Point(window.Bounds.Width / 2, NaqelWindow.TitleBarHeight / 2)) as Visual;
            var titleBar = hit?.GetSelfAndVisualAncestors().OfType<Grid>().FirstOrDefault(grid => grid.Name == "PART_TitleBar");
            Assert.NotNull(titleBar);
            Assert.Equal("TitleBar", Avalonia.Controls.Chrome.WindowDecorationProperties.GetElementRole(titleBar).ToString());
        }
        finally
        {
            window.Close();
        }
        return Task.CompletedTask;
    }, TestContext.Current.CancellationToken);
}
