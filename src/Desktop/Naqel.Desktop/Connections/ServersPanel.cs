using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop.Connections;

/// <summary>
/// The servers, in the window in place of the page while it's open (a native page can't be drawn over): adding one,
/// signing in to one again with its password, renaming and forgetting them, and the app's own settings below. Its own, not the web UI's, so
/// no server's page has a say in it.
/// </summary>
internal sealed class ServersPanel : UserControl
{
    private readonly ConnectionSwitcher _switcher;
    private readonly StackPanel _list = new() { Spacing = 8 };
    private readonly TextBlock _heading = new() { FontSize = 18, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _about = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
    private readonly TextBox _name = new();
    private readonly TextBox _address = new() { PlaceholderText = "nas:8080" };
    private readonly TextBox _password = new() { PasswordChar = '●' };
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button _submit = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Button _back = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _nameLabel = new() { FontSize = 12 };
    private readonly TextBlock _addressLabel = new() { FontSize = 12 };
    private readonly TextBlock _passwordLabel = new() { FontSize = 12 };
    private readonly TextBlock _yours = new() { FontWeight = FontWeight.SemiBold };
    private readonly StackPanel _addressFields;
    private readonly StackPanel _servers;
    private readonly ContentControl _app = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly Func<Control>? _appSettings;
    private ServerConnection? _signingIn;

    /// <param name="switcher">Which Naqel is shown, and the servers</param>
    /// <param name="close">Goes back to the page</param>
    /// <param name="appSettings">Makes the app's own settings, anew each time the panel opens</param>
    public ServersPanel(ConnectionSwitcher switcher, Action close, Func<Control>? appSettings = null)
    {
        _switcher = switcher;
        _appSettings = appSettings;
        // Semi's colours, so they follow light and dark
        _problem.Bind(TextBlock.ForegroundProperty, _problem.GetResourceObservable("SemiColorDanger"));
        // The panel's one action, filled with the accent
        _submit.Bind(ThemeProperty, _submit.GetResourceObservable("SolidButton"));
        _submit.Click += async (_, _) => await SubmitAsync().ConfigureAwait(true);
        _password.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                await SubmitAsync().ConfigureAwait(true);
            }
        };
        _back.Click += (_, _) => close();

        _addressFields = new StackPanel { Spacing = 12, Children = { Field(_nameLabel, _name), Field(_addressLabel, _address) } };
        _servers = new StackPanel { Spacing = 8, Children = { _yours, _list } };
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                MaxWidth = 560,
                Spacing = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    _back,
                    new StackPanel { Spacing = 6, Children = { _heading, _about } },
                    new StackPanel
                    {
                        Spacing = 12,
                        Children =
                        {
                            _addressFields,
                            Field(_passwordLabel, _password),
                            _problem,
                            _submit
                        }
                    },
                    _servers,
                    _app
                }
            }
        };
        switcher.Changed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(FillList);
        Show(null);
    }

    /// <summary>
    /// Shows the panel to add a server, or, given one whose key no longer works, to sign in to it again.
    /// </summary>
    public void Show(ServerConnection? signInAgain)
    {
        _signingIn = signInAgain;
        _problem.IsVisible = false;
        _password.Text = "";
        // Localized each time it opens, in the current language
        _back.Content = Localizer.Format("servers.back");
        _nameLabel.Text = Localizer.Format("servers.name");
        _name.PlaceholderText = Localizer.Format("servers.namePlaceholder");
        _addressLabel.Text = Localizer.Format("servers.address");
        _passwordLabel.Text = Localizer.Format("servers.password");
        _yours.Text = Localizer.Format("servers.yours");
        if (signInAgain is { } server)
        {
            _heading.Text = Localizer.Format("servers.signInAgainTitle", ("server", server.Name));
            _about.Text = Localizer.Format("servers.signInAgainAbout", ("address", server.Address.Authority));
            _password.PlaceholderText = Localizer.Format("servers.theServersPassword");
            _submit.Content = Localizer.Format("servers.signIn");
        }
        else
        {
            _heading.Text = Localizer.Format("servers.addTitle");
            _about.Text = Localizer.Format("servers.addAbout", ("where", _switcher.KeysWhere));
            _password.PlaceholderText = Localizer.Format("servers.passwordPlaceholder");
            _submit.Content = Localizer.Format("servers.addAndOpen");
            _name.Text = "";
            _address.Text = "";
        }
        _addressFields.IsVisible = signInAgain == null;
        _servers.IsVisible = signInAgain == null;
        _app.IsVisible = signInAgain == null;
        _app.Content = _appSettings?.Invoke();
        // There's nothing to go back to until there's a server, with only those
        _back.IsVisible = _switcher.HasLocal || _switcher.Servers.Count > 0;
        FillList();
    }

    /// <summary>Whether it offers to go back to the page, for the tests.</summary>
    internal bool HasBack => _back.IsVisible;

    /// <summary>The panel's fields and buttons, for the tests.</summary>
    internal (TextBox Name, TextBox Address, TextBox Password, Button Submit, TextBlock Problem, StackPanel List) Parts => (_name, _address, _password, _submit, _problem, _list);

    /// <summary>Adds the server, or signs in to it again; what goes wrong stays in the panel.</summary>
    internal async Task SubmitAsync()
    {
        _problem.IsVisible = false;
        _submit.IsEnabled = false;
        try
        {
            if (_signingIn is { } server)
            {
                await _switcher.SignInAgainAsync(server, _password.Text ?? "").ConfigureAwait(true);
            }
            else
            {
                await _switcher.AddAsync(_name.Text ?? "", _address.Text ?? "", _password.Text).ConfigureAwait(true);
            }
            _password.Text = "";
        }
        catch (ConnectionException ex)
        {
            _problem.Text = ex.Message;
            _problem.IsVisible = true;
        }
        finally
        {
            _submit.IsEnabled = true;
        }
    }

    // Each server with what can be done with it
    private void FillList()
    {
        _list.Children.Clear();
        if (_switcher.Servers.Count == 0)
        {
            _list.Children.Add(new TextBlock { Text = Localizer.Format("servers.none"), Opacity = 0.75 });
        }
        foreach (var server in _switcher.Servers)
        {
            _list.Children.Add(Row(server));
        }
    }

    private Border Row(ServerConnection server)
    {
        var name = new TextBox { Text = server.Name, MinWidth = 160 };
        name.LostFocus += (_, _) =>
        {
            if (name.Text != server.Name)
            {
                _switcher.Rename(server, name.Text ?? "");
            }
        };
        var open = new Button { Content = Localizer.Format(_switcher.Current?.Id == server.Id ? "servers.shown" : "servers.open"), IsEnabled = _switcher.Current?.Id != server.Id };
        open.Click += async (_, _) => await _switcher.ShowAsync(server).ConfigureAwait(true);
        var forget = new Button { Content = Localizer.Format("servers.forget") };
        var confirm = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            IsVisible = false,
            Children = { new TextBlock { Text = Localizer.Format("servers.forgetAsk"), VerticalAlignment = VerticalAlignment.Center } }
        };
        var yes = new Button { Content = Localizer.Format("servers.forget") };
        yes.Click += async (_, _) => await _switcher.ForgetAsync(server).ConfigureAwait(true);
        var no = new Button { Content = Localizer.Format("servers.cancel") };
        no.Click += (_, _) => confirm.IsVisible = false;
        confirm.Children.Add(yes);
        confirm.Children.Add(no);
        forget.Click += (_, _) => confirm.IsVisible = true;
        var row = new Border
        {
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Tag = server.Id,
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new DockPanel
                    {
                        Children =
                        {
                            Docked(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { open, forget } }, Dock.Right),
                            new StackPanel
                            {
                                Spacing = 2,
                                Children = { name, new TextBlock { Text = server.KeyId == null ? server.Address.AbsoluteUri : Localizer.Format("servers.withKey", ("address", server.Address.AbsoluteUri)), FontSize = 12, Opacity = 0.75 } }
                            }
                        }
                    },
                    confirm
                }
            }
        };
        row.Bind(Border.BorderBrushProperty, row.GetResourceObservable("SemiColorBorder"));
        return row;
    }

    private static Control Docked(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        control.Margin = new Thickness(12, 0, 0, 0);
        return control;
    }

    private static StackPanel Field(TextBlock label, Control input) =>
        new() { Spacing = 4, Children = { label, input } };
}
