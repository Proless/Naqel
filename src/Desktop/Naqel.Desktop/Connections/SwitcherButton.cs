using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop.Connections;

/// <summary>
/// The switcher in the window's title bar: it names the Naqel shown, and its menu switches to this computer, if it has one,
/// or one of the servers, adds a server, or opens the servers to change them.
/// </summary>
internal sealed class SwitcherButton : Button
{
    private readonly ConnectionSwitcher _switcher;
    private readonly Action _addServer;
    private readonly Action _showServers;
    private readonly TextBlock _name = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
    private readonly MenuFlyout _menu = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };

    /// <param name="switcher">Which Naqel is shown</param>
    /// <param name="addServer">Opens the form to add a server</param>
    /// <param name="showServers">Opens the servers, to change them</param>
    public SwitcherButton(ConnectionSwitcher switcher, Action addServer, Action showServers)
    {
        (_switcher, _addServer, _showServers) = (switcher, addServer, showServers);
        Padding = new Avalonia.Thickness(10, 4);
        Margin = new Avalonia.Thickness(4, 0, 0, 0);
        VerticalAlignment = VerticalAlignment.Center;
        Background = Brushes.Transparent;
        BorderThickness = new Avalonia.Thickness(0);
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                _name,
                new TextBlock { Text = "▾", FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 }
            }
        };
        Flyout = _menu;
        _menu.Opening += (_, _) => FillMenu();
        switcher.Changed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(Update);
        Localizer.LanguageChanged += () => Avalonia.Threading.Dispatcher.UIThread.Post(Update);
        Update();
        FillMenu();
    }

    /// <summary>What the menu offers, in order, for the tests.</summary>
    public IReadOnlyList<MenuItem> Items => [.. _menu.Items.OfType<MenuItem>()];

    // The name of what's shown, such as "This computer" or "NAS"
    private void Update()
    {
        _name.Text = _switcher.Current?.Name ?? Localizer.Format(_switcher.HasLocal ? "switcher.thisComputer" : "servers.yours");
        ToolTip.SetTip(this, Localizer.Format("switcher.which"));
    }

    private void FillMenu()
    {
        _menu.Items.Clear();
        if (_switcher.HasLocal)
        {
            _menu.Items.Add(Item(Localizer.Format("switcher.thisComputer"), _switcher.Current == null, () => _ = _switcher.ShowLocalAsync()));
        }
        foreach (var server in _switcher.Servers)
        {
            _menu.Items.Add(Item(server.Name, _switcher.Current?.Id == server.Id, () => _ = _switcher.ShowAsync(server), server.Address.Authority));
        }
        if (_menu.Items.Count > 0)
        {
            _menu.Items.Add(new Separator());
        }
        _menu.Items.Add(Item(Localizer.Format("switcher.addServer"), false, _addServer));
        // Without any, adding one is all there is
        if (_switcher.Servers.Count > 0)
        {
            _menu.Items.Add(Item(Localizer.Format("switcher.servers"), false, _showServers));
        }
    }

    private static MenuItem Item(string header, bool current, Action select, string? tip = null)
    {
        var item = new MenuItem { Header = header, Icon = current ? new TextBlock { Text = "✓" } : null };
        if (tip != null)
        {
            ToolTip.SetTip(item, tip);
        }
        item.Click += (_, _) => select();
        return item;
    }
}
