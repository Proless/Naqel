using System.Security;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Naqel.Desktop.Integration;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop;

/// <summary>
/// The app's own settings with only servers, as this computer's page has them under <i>Settings › Desktop</i>: using this computer's
/// Naqel too, which the app restarts for, starting with the system, and opening magnet links and torrent files. The server's page
/// opens it, but has no say in it.
/// </summary>
internal sealed class DesktopSettingsPanel : UserControl
{
    private readonly TextBlock _problem = PanelParts.Problem();
    private readonly StackPanel _confirm;

    /// <param name="use">Where the choice is kept</param>
    /// <param name="integration">What the app does with the system, if it can</param>
    /// <param name="restart">Restarts the app</param>
    /// <param name="close">Goes back to the page</param>
    public DesktopSettingsPanel(AppUse use, IDesktopIntegration? integration, Action restart, Action close)
    {
        Both = Choice("use.both");
        OnlyServers = Choice("use.onlyServers");
        OnlyServers.IsChecked = true;
        Restart = PanelParts.MainButton(Localizer.Format("use.restart"));
        Restart.Click += (_, _) =>
        {
            if (Try(() => use.Choose(onlyServers: false)))
            {
                restart();
            }
        };
        Cancel = new Button { Content = Localizer.Format("servers.cancel") };
        Cancel.Click += (_, _) => OnlyServers.IsChecked = true;
        _confirm = new StackPanel
        {
            Spacing = 8,
            IsVisible = false,
            Children =
            {
                new TextBlock { Text = Localizer.Format("use.turnOn"), TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Restart, Cancel } }
            }
        };
        Both.IsCheckedChanged += (_, _) =>
        {
            _problem.IsVisible = false;
            _confirm.IsVisible = Both.IsChecked == true;
        };
        var system = new StackPanel { Spacing = 8, Children = { Heading("use.system") } };
        if (integration is { CanStartWithSystem: true })
        {
            system.Children.Add(StartsWithSystem = Option("use.startWithSystem", () => integration.StartsWithSystem, integration.SetStartsWithSystem));
        }
        if (integration is { CanOpenTorrents: true })
        {
            system.Children.Add(OpensTorrents = Option("use.openTorrents", () => integration.OpensTorrents, integration.SetOpensTorrents));
        }
        system.IsVisible = system.Children.Count > 1;
        Content = PanelParts.Page(Localizer.Format("use.settings"), PanelParts.Back(close), null,
            new StackPanel { Spacing = 8, Children = { Heading("use.useFor"), Both, OnlyServers, _confirm } }, system, _problem);
    }

    internal RadioButton Both { get; }

    internal RadioButton OnlyServers { get; }

    internal Button Cancel { get; }

    internal Button Restart { get; }

    internal CheckBox? StartsWithSystem { get; }

    internal CheckBox? OpensTorrents { get; }

    /// <summary>Whether it asks to restart for the other choice.</summary>
    internal bool Asks => _confirm.IsVisible;

    internal string? Problem => _problem.IsVisible ? _problem.Text : null;

    private static TextBlock Heading(string text) => new() { Text = Localizer.Format(text), FontWeight = FontWeight.SemiBold };

    private static RadioButton Choice(string name) => new() { GroupName = "use", Content = new TextBlock { Text = Localizer.Format(name), TextWrapping = TextWrapping.Wrap }, [AutomationProperties.NameProperty] = Localizer.Format(name) };

    // An option of the system's, which takes effect at once and shows what the system has
    private CheckBox Option(string name, Func<bool> isOn, Action<bool> set)
    {
        var option = new CheckBox { Content = new TextBlock { Text = Localizer.Format(name), TextWrapping = TextWrapping.Wrap }, IsChecked = isOn() };
        AutomationProperties.SetName(option, Localizer.Format(name));
        option.Click += (_, _) =>
        {
            Try(() => set(option.IsChecked == true));
            option.IsChecked = isOn();
        };
        return option;
    }

    private bool Try(Action act)
    {
        _problem.IsVisible = false;
        try
        {
            act();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or InvalidOperationException)
        {
            _problem.Text = ex.Message;
            _problem.IsVisible = true;
            return false;
        }
    }
}
