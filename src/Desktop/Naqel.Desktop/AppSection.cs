using System.Security;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Naqel.Desktop.Integration;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop;

/// <summary>
/// The app's own settings, below the servers: whether this computer's Naqel is used beside them, which the app restarts for, and
/// without one the options its page would have, starting with the system and opening magnet links and torrent files.
/// </summary>
internal sealed class AppSection : UserControl
{
    private readonly AppUse _use;
    private readonly bool _onlyServers;
    private readonly Func<Task<int>> _unfinished;
    private readonly Action _restart;
    private readonly TextBlock _what = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly StackPanel _confirm;
    // What the user picked, as the buttons change one after the other
    private bool _picked;

    /// <param name="use">Where the choice is kept</param>
    /// <param name="onlyServers">What the app was started with</param>
    /// <param name="integration">What the app does with the system, if it can</param>
    /// <param name="unfinished">How many of this computer's transfers aren't finished</param>
    /// <param name="restart">Restarts the app</param>
    public AppSection(AppUse use, bool onlyServers, IDesktopIntegration? integration, Func<Task<int>> unfinished, Action restart)
    {
        (_use, _onlyServers, _unfinished, _restart, _picked) = (use, onlyServers, unfinished, restart, onlyServers);
        _problem.Bind(TextBlock.ForegroundProperty, _problem.GetResourceObservable("SemiColorDanger"));
        Both = Choice("use.both", "use.bothAbout", onlyServers: false);
        OnlyServers = Choice("use.onlyServers", "use.onlyServersAbout", onlyServers: true);
        Cancel = new Button { Content = Localizer.Format("servers.cancel") };
        Cancel.Click += (_, _) => (_onlyServers ? OnlyServers : Both).IsChecked = true;
        Restart = new Button { Content = Localizer.Format("use.restart") };
        Restart.Click += (_, _) =>
        {
            if (Try(() => _use.Choose(_picked)))
            {
                _restart();
            }
        };
        _confirm = new StackPanel
        {
            Spacing = 8,
            IsVisible = false,
            Children = { _what, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Cancel, Restart } } }
        };
        var content = new StackPanel
        {
            Spacing = 12,
            Children = { new TextBlock { Text = Localizer.Format("use.app"), FontWeight = FontWeight.SemiBold }, Both, OnlyServers, _confirm }
        };
        if (onlyServers && integration is { CanStartWithSystem: true })
        {
            content.Children.Add(StartsWithSystem = Option("use.startWithSystem", () => integration.StartsWithSystem, integration.SetStartsWithSystem));
        }
        if (onlyServers && integration is { CanOpenTorrents: true })
        {
            content.Children.Add(OpensTorrents = Option("use.openTorrents", () => integration.OpensTorrents, integration.SetOpensTorrents));
        }
        content.Children.Add(_problem);
        Content = content;
    }

    internal RadioButton Both { get; }

    internal RadioButton OnlyServers { get; }

    internal Button Cancel { get; }

    internal Button Restart { get; }

    internal CheckBox? StartsWithSystem { get; }

    internal CheckBox? OpensTorrents { get; }

    /// <summary>What a change does, asked before the app restarts for it; <c>null</c> without one.</summary>
    internal string? Asks => _confirm.IsVisible ? _what.Text : null;

    internal string? Problem => _problem.IsVisible ? _problem.Text : null;

    /// <summary>A name with what it means below it.</summary>
    internal static StackPanel Described(string name, string about) => new()
    {
        Spacing = 2,
        Children =
        {
            new TextBlock { Text = Localizer.Format(name), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = Localizer.Format(about), FontSize = 12, FontWeight = FontWeight.Normal, TextWrapping = TextWrapping.Wrap, Opacity = 0.75 }
        }
    };

    private RadioButton Choice(string name, string about, bool onlyServers)
    {
        var choice = new RadioButton { GroupName = "use", Content = Described(name, about), IsChecked = onlyServers == _onlyServers };
        AutomationProperties.SetName(choice, Localizer.Format(name));
        choice.IsCheckedChanged += async (_, _) =>
        {
            if (choice.IsChecked == true)
            {
                await AskAsync(onlyServers).ConfigureAwait(true);
            }
        };
        return choice;
    }

    // Says what the change does, or nothing more once it's as it was
    private async Task AskAsync(bool onlyServers)
    {
        _picked = onlyServers;
        _problem.IsVisible = false;
        _confirm.IsVisible = false;
        if (onlyServers == _onlyServers)
        {
            return;
        }
        _what.Text = onlyServers ? Localizer.Format("use.turnOff", ("count", await _unfinished().ConfigureAwait(true))) : Localizer.Format("use.turnOn");
        _confirm.IsVisible = _picked != _onlyServers;
        // At the panel's end, it may be out of view
        Dispatcher.UIThread.Post(_confirm.BringIntoView, DispatcherPriority.Background);
    }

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
