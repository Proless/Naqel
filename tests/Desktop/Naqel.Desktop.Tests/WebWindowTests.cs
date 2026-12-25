using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Naqel.Contracts;

namespace Naqel.Desktop.Tests;

/// <summary>
/// The web UI's window, as far as it can be tested without a web view, which the headless platform doesn't have: its
/// title bar.
/// </summary>
public sealed class WebWindowTests
{
    [Fact]
    public Task Its_title_bar_takes_the_pointer_so_it_drags_the_window() => TestApp.RunAsync(() =>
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
    });

    /// <summary>
    /// The window around the page is light or dark as Naqel's settings say, whatever the system is, in the page's
    /// own colours.
    /// </summary>
    [Fact]
    public Task Its_window_is_light_or_dark_as_the_settings_say_in_the_pages_colours() => TestApp.RunAsync(() =>
    {
        var app = (App)Avalonia.Application.Current!;
        var window = new WebWindow();
        window.Show();
        try
        {
            foreach (var (scheme, page) in new[] { (ColorScheme.Dark, "#0F1414"), (ColorScheme.Light, "#EDF1F0") })
            {
                app.Use(new NaqelSettings { Scheme = scheme });
                Assert.Equal(Color.Parse(page), Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color);
            }
        }
        finally
        {
            window.Close();
            app.Use(new NaqelSettings());
            Localization.Localizer.SetLanguage("en");
        }
    });
}
