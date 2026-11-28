using Avalonia.Controls;
using Naqel.Presentation;

namespace Naqel.Desktop;

/// <summary>
/// The window: what it shows comes from <see cref="MainViewModel"/>; until Naqel has started, it says so.
/// </summary>
internal sealed partial class MainWindow : NaqelWindow
{
    public MainWindow()
    {
        InitializeComponent();
        Logo.Source = AppIcon.Render(128);
    }

    /// <summary>Says why Naqel can't be shown, in place of it.</summary>
    public void ShowProblem(string problem)
    {
        StartingText.Text = problem;
        Starting.IsVisible = true;
        Main.IsVisible = false;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        var started = DataContext is MainViewModel;
        Starting.IsVisible = !started;
        Main.IsVisible = started;
    }
}
