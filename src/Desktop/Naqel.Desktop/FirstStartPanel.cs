using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop;

/// <summary>
/// What the window asks at the first start, before any Naqel runs: whether to use one on this computer beside the servers, or only
/// the servers.
/// </summary>
internal sealed class FirstStartPanel : UserControl
{
    /// <param name="chosen">Told once whether only the servers are used</param>
    public FirstStartPanel(Action<bool> chosen)
    {
        ThisComputer = Choice("use.both", "use.bothAbout", () => chosen(false));
        OnlyServers = Choice("use.onlyServers", "use.onlyServersAbout", () => chosen(true));
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                MaxWidth = 480,
                Spacing = 16,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new Image { Source = AppIcon.Render(128), Width = 64, Height = 64 },
                    new TextBlock { Text = Localizer.Format("use.title"), FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
                    ThisComputer,
                    OnlyServers,
                    new TextBlock { Text = Localizer.Format("use.later"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Opacity = 0.75 }
                }
            }
        };
    }

    /// <summary>Uses Naqel on this computer, and servers.</summary>
    internal Button ThisComputer { get; }

    /// <summary>Uses only servers.</summary>
    internal Button OnlyServers { get; }

    private Button Choice(string name, string about, Action choose)
    {
        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Height = double.NaN,
            Padding = new Thickness(16, 12),
            Content = AppSection.Described(name, about)
        };
        AutomationProperties.SetName(button, Localizer.Format(name));
        button.Click += (_, _) =>
        {
            // Only once, as Naqel starts with it
            IsEnabled = false;
            choose();
        };
        return button;
    }
}
