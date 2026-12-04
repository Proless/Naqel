using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Naqel.Desktop.Connections;

/// <summary>
/// The servers, in the window in place of the page while it's open (a native page can't be drawn over): adding one,
/// signing in to one again with its password, renaming and forgetting them (ADR-0020). Its own, not the web UI's, so
/// no server's page has a say in it.
/// </summary>
internal sealed class ServersPanel : UserControl
{
    private readonly ConnectionSwitcher _switcher;
    private readonly StackPanel _list = new() { Spacing = 8 };
    private readonly TextBlock _heading = new() { FontSize = 18, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _about = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
    private readonly TextBox _name = new() { PlaceholderText = "Such as NAS; the server's name if empty" };
    private readonly TextBox _address = new() { PlaceholderText = "http://nas:8080" };
    private readonly TextBox _password = new() { PasswordChar = '●', PlaceholderText = "Only if the server has one" };
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button _submit = new();
    private readonly StackPanel _addressFields;
    private readonly StackPanel _servers;
    private ServerConnection? _signingIn;

    /// <param name="switcher">Which Naqel is shown, and the servers</param>
    /// <param name="close">Goes back to the page</param>
    public ServersPanel(ConnectionSwitcher switcher, Action close)
    {
        _switcher = switcher;
        // Semi's colours, so they follow light and dark
        _problem.Bind(TextBlock.ForegroundProperty, _problem.GetResourceObservable("SemiColorDanger"));
        _submit.Click += async (_, _) => await SubmitAsync().ConfigureAwait(true);
        _password.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                await SubmitAsync().ConfigureAwait(true);
            }
        };
        var back = new Button { Content = "Back", HorizontalAlignment = HorizontalAlignment.Left };
        back.Click += (_, _) => close();

        _addressFields = new StackPanel { Spacing = 12, Children = { Field("Name", _name), Field("Address", _address) } };
        _servers = new StackPanel { Spacing = 8, Children = { new TextBlock { Text = "Your servers", FontWeight = FontWeight.SemiBold }, _list } };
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
                    back,
                    new StackPanel { Spacing = 6, Children = { _heading, _about } },
                    new StackPanel
                    {
                        Spacing = 12,
                        Children =
                        {
                            _addressFields,
                            Field("Password", _password),
                            _problem,
                            _submit
                        }
                    },
                    _servers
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
        if (signInAgain is { } server)
        {
            _heading.Text = $"Sign in to {server.Name} again";
            _about.Text = $"Naqel's key for {server.Address.Authority} doesn't work any more. Type the server's password, and Naqel makes a new key there; the password isn't kept.";
            _password.PlaceholderText = "The server's password";
            _submit.Content = "Sign in";
        }
        else
        {
            _heading.Text = "Add a server";
            _about.Text = $"Naqel on another computer, such as a NAS, to manage from this window. For a server with a password, Naqel makes a key of its own there and keeps only the key, in {_switcher.KeysWhere}.";
            _password.PlaceholderText = "Only if the server has one";
            _submit.Content = "Add and open";
            _name.Text = "";
            _address.Text = "";
        }
        _addressFields.IsVisible = signInAgain == null;
        _servers.IsVisible = signInAgain == null;
        FillList();
    }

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
            _list.Children.Add(new TextBlock { Text = "None yet.", Opacity = 0.75 });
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
        var open = new Button { Content = _switcher.Current?.Id == server.Id ? "Shown" : "Open", IsEnabled = _switcher.Current?.Id != server.Id };
        open.Click += async (_, _) => await _switcher.ShowAsync(server).ConfigureAwait(true);
        var forget = new Button { Content = "Forget" };
        var confirm = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            IsVisible = false,
            Children = { new TextBlock { Text = "Forget it? Its key is removed there too.", VerticalAlignment = VerticalAlignment.Center } }
        };
        var yes = new Button { Content = "Forget" };
        yes.Click += async (_, _) => await _switcher.ForgetAsync(server).ConfigureAwait(true);
        var no = new Button { Content = "Cancel" };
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
                                Children = { name, new TextBlock { Text = server.Address.AbsoluteUri + (server.KeyId == null ? "" : " · with a key"), FontSize = 12, Opacity = 0.75 } }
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

    private static StackPanel Field(string label, Control input) =>
        new() { Spacing = 4, Children = { new TextBlock { Text = label, FontSize = 12 }, input } };
}
