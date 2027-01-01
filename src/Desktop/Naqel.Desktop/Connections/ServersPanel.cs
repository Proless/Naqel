using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop.Connections;

/// <summary>
/// The servers, in the window in place of the page while it's open (a native page can't be drawn over): the list of what can be
/// connected to, and the form to add or edit one (<see cref="ServerForm"/>). The app's own, not the web UI's, so no server's page has
/// a say in it.
/// </summary>
internal sealed class ServersPanel : UserControl
{
    private readonly ConnectionSwitcher _switcher;
    private readonly Action _close;
    private readonly Action? _showSettings;

    /// <param name="switcher">Which Naqel is shown, and the servers</param>
    /// <param name="close">Goes back to the page</param>
    /// <param name="showSettings">Opens the app's own settings, where no page leads to them</param>
    public ServersPanel(ConnectionSwitcher switcher, Action close, Action? showSettings = null)
    {
        (_switcher, _close, _showSettings) = (switcher, close, showSettings);
        ShowList();
    }

    /// <summary>The form, while it's open instead of the list.</summary>
    internal ServerForm? Form => Content as ServerForm;

    /// <summary>The list's rows, this computer's first if it has one, while it's open.</summary>
    internal IReadOnlyList<Control> Rows { get; private set; } = [];

    /// <summary>Shows what can be connected to.</summary>
    public void ShowList()
    {
        var add = PanelParts.MainButton(Localizer.Format("servers.addTitle"));
        add.Click += (_, _) => Open(null, ShowList);
        var rows = new List<Control>();
        if (_switcher.HasLocal)
        {
            rows.Add(Row(PanelParts.Computer, Localizer.Format("switcher.thisComputer"), null, _switcher.Current == null, null, _switcher.ShowLocalAsync, null));
        }
        rows.AddRange(_switcher.Servers.Select(server =>
        {
            var current = _switcher.Current?.Id == server.Id;
            var connected = current && _switcher.IsConnected;
            // One that's shown but didn't answer is tried again
            return Row(PanelParts.Server, server.Name, AddressOf(server), current, connected ? Localizer.Format("servers.connected") : null,
                connected ? null : () => _switcher.ShowAsync(server), () => Open(server, ShowList));
        }));
        Rows = rows;
        var list = new StackPanel();
        list.Children.AddRange(rows);
        var sheet = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), ClipToBounds = true, Child = list };
        sheet.Bind(Border.BorderBrushProperty, sheet.GetResourceObservable("SemiColorBorder"));
        sheet.Bind(Border.BackgroundProperty, sheet.GetResourceObservable("SemiColorBackground1"));
        Content = PanelParts.Page(Localizer.Format("servers.yours"), PanelParts.Back(_close), add, sheet);
    }

    /// <summary>Opens the form to add a server; where there's nothing else to show, without a way back.</summary>
    public void ShowAdd()
    {
        var nothing = !_switcher.HasLocal && _switcher.Servers.Count == 0;
        Open(null, nothing ? null : _close, nothing ? _showSettings : null);
    }

    /// <summary>Opens the form for a server whose key no longer works.</summary>
    public void ShowSignIn(ServerConnection server) => Open(server, _close, signIn: true);

    /// <summary>A server's address as it's read: without http, which is most of them, and the slash at its end.</summary>
    internal static string AddressOf(ServerConnection server) =>
        (server.Address.Scheme == "http" ? server.Address.AbsoluteUri["http://".Length..] : server.Address.AbsoluteUri).TrimEnd('/');

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _switcher.Changed += OnChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _switcher.Changed -= OnChanged;
    }

    // What's typed in the form stays
    private void OnChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (Form == null)
        {
            ShowList();
        }
    });

    private void Open(ServerConnection? server, Action? back, Action? showSettings = null, bool signIn = false)
    {
        Rows = [];
        Content = new ServerForm(_switcher, server, back, ShowList, showSettings, signIn);
    }

    // What it connects to, over the whole row, and beside it the way to edit it
    private Grid Row(string icon, string name, string? address, bool current, string? state, Func<Task>? connect, Action? edit)
    {
        var names = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { Plain(name, current) } };
        if (address != null)
        {
            // An address keeps its own direction
            names.Children.Add(PanelParts.Quiet("\u2066" + address + "\u2069"));
        }
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12, Children = { PanelParts.Icon(icon), names } };
        Grid.SetColumn(names, 1);
        if (current && (state != null || address == null))
        {
            var mark = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { PanelParts.Icon(PanelParts.Check) } };
            if (state != null)
            {
                mark.Children.Add(PanelParts.Quiet(state));
            }
            Grid.SetColumn(mark, 2);
            content.Children.Add(mark);
        }
        var open = new Button
        {
            Content = content,
            Height = double.NaN,
            MinHeight = 56,
            Padding = new Thickness(16, 10),
            CornerRadius = default,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        open.Bind(ThemeProperty, open.GetResourceObservable("BorderlessButton"));
        AutomationProperties.SetName(open, state != null ? $"{name}, {state}" : address == null ? name : Localizer.Format("servers.connectTo", ("server", name)));
        open.Click += async (_, _) =>
        {
            if (connect == null || (current && address == null))
            {
                _close();
            }
            else
            {
                await connect().ConfigureAwait(true);
            }
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { open } };
        if (edit != null)
        {
            var change = PanelParts.IconButton(PanelParts.Pencil, Localizer.Format("servers.edit", ("server", name)), edit);
            change.Margin = new Thickness(8, 0);
            Grid.SetColumn(change, 1);
            row.Children.Add(change);
        }
        if (current)
        {
            row.Bind(Panel.BackgroundProperty, row.GetResourceObservable("SemiColorFill0"));
        }
        return row;
    }

    private static TextBlock Plain(string text, bool strong)
    {
        var plain = new TextBlock { Text = text, FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        plain.Bind(TextBlock.ForegroundProperty, plain.GetResourceObservable("SemiColorText0"));
        return plain;
    }
}
