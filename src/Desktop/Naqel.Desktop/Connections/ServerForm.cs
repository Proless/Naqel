using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Naqel.Desktop.Localization;

namespace Naqel.Desktop.Connections;

/// <summary>
/// The form for a server: to add one, to edit its name, address and password, or to sign in to it again where its key no longer
/// works. What goes wrong is said in it, and leaves the server as it was.
/// </summary>
internal sealed class ServerForm : UserControl
{
    private readonly ConnectionSwitcher _switcher;
    private readonly ServerConnection? _server;
    private readonly Action _done;
    private readonly bool _signIn;
    private readonly string _label;

    /// <param name="switcher">What adds, changes and removes it</param>
    /// <param name="server">The server to edit, or <c>null</c> to add one</param>
    /// <param name="back">Leaves the form; <c>null</c> where there's nothing to go back to</param>
    /// <param name="done">Told once it's changed or removed and another Naqel stays shown</param>
    /// <param name="showSettings">Opens the app's own settings; <c>null</c> where a page leads to them</param>
    /// <param name="signIn">Whether its key no longer works, so its password is needed</param>
    public ServerForm(ConnectionSwitcher switcher, ServerConnection? server, Action? back, Action done, Action? showSettings = null, bool signIn = false)
    {
        (_switcher, _server, _done, _signIn) = (switcher, server, done, signIn);
        _label = Localizer.Format(signIn ? "servers.signIn" : server == null ? "servers.connect" : "servers.save");
        Name = new TextBox { Text = server?.Name, PlaceholderText = Localizer.Format("servers.namePlaceholder") };
        // An address is read from left to right in Arabic too
        Address = new TextBox { Text = server?.Address.AbsoluteUri.TrimEnd('/'), PlaceholderText = "nas:8080", FlowDirection = FlowDirection.LeftToRight };
        Password = new TextBox { PasswordChar = '●', PlaceholderText = Localizer.Format(server?.KeyId == null || signIn ? "servers.passwordPlaceholder" : "servers.passwordUnchanged") };
        PanelParts.OnEnter(SubmitAsync, Address, Password, Name);
        Submit = PanelParts.MainButton(_label);
        Submit.Click += async (_, _) => await SubmitAsync().ConfigureAwait(true);

        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 8, Children = { Submit } };
        if (back != null)
        {
            var cancel = new Button { Content = Localizer.Format("servers.cancel") };
            cancel.Click += (_, _) => back();
            Grid.SetColumn(cancel, 1);
            actions.Children.Add(cancel);
        }
        var fields = new StackPanel
        {
            Spacing = 16,
            Children =
            {
                PanelParts.Field(Localizer.Format("servers.address"), Address),
                PanelParts.Field(Localizer.Format("servers.password"), Password, Localizer.Format("servers.passwordNotSaved")),
                PanelParts.Field(Localizer.Format("servers.name"), Name),
                Problem,
                actions
            }
        };
        if (signIn)
        {
            fields.Children.Insert(0, new TextBlock { Text = Localizer.Format("servers.signInAgainAbout"), TextWrapping = TextWrapping.Wrap });
        }
        if (server != null)
        {
            Remove = Danger("servers.forget");
            Grid.SetColumn(Remove, 3);
            actions.Children.Add(Remove);
            var asks = Asks(server);
            Remove.Click += (_, _) =>
            {
                asks.IsVisible = true;
                Dispatcher.UIThread.Post(asks.BringIntoView, DispatcherPriority.Background);
            };
            fields.Children.Add(asks);
        }
        if (showSettings != null)
        {
            Settings = new Button { Content = Localizer.Format("use.settings"), HorizontalAlignment = HorizontalAlignment.Left };
            Settings.Bind(ThemeProperty, Settings.GetResourceObservable("BorderlessButton"));
            Settings.Click += (_, _) => showSettings();
            fields.Children.Add(Settings);
        }
        var title = server == null ? Localizer.Format("servers.addTitle") : Localizer.Format(signIn ? "servers.signInAgainTitle" : "servers.edit", ("server", server.Name));
        Content = PanelParts.Page(title, back == null ? null : PanelParts.Back(back), null, fields);
        HasBack = back != null;
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => (signIn ? Password : Address).Focus());
    }

    internal new TextBox Name { get; }

    internal TextBox Address { get; }

    internal TextBox Password { get; }

    internal Button Submit { get; }

    /// <summary>Asks before the server is removed; <c>null</c> for a new one.</summary>
    internal Button? Remove { get; }

    /// <summary>Removes it, once asked.</summary>
    internal Button? ConfirmRemove { get; private set; }

    /// <summary>Opens the app's own settings, where nothing else does.</summary>
    internal Button? Settings { get; }

    internal TextBlock Problem { get; } = PanelParts.Problem();

    internal bool HasBack { get; }

    /// <summary>Adds or changes the server.</summary>
    internal async Task SubmitAsync()
    {
        if (!Submit.IsEnabled)
        {
            return;
        }
        Problem.IsVisible = false;
        Submit.IsEnabled = false;
        Submit.Content = Localizer.Format("servers.connecting");
        try
        {
            var (name, address, password) = (Name.Text ?? "", Address.Text ?? "", Password.Text);
            if (_server == null)
            {
                await _switcher.AddAsync(name, address, password).ConfigureAwait(true);
            }
            else if (_signIn && string.IsNullOrEmpty(password))
            {
                Say(Localizer.Format("connections.typePassword", ("server", _server.Name)));
            }
            else if (!await _switcher.UpdateAsync(_server, name, address, password).ConfigureAwait(true))
            {
                _done();
            }
        }
        catch (ConnectionException ex)
        {
            Say(ex.Message);
        }
        finally
        {
            Submit.IsEnabled = true;
            Submit.Content = _label;
        }
    }

    private void Say(string problem)
    {
        Problem.Text = problem;
        Problem.IsVisible = true;
    }

    private StackPanel Asks(ServerConnection server)
    {
        ConfirmRemove = Danger("servers.forget");
        ConfirmRemove.Click += async (_, _) =>
        {
            IsEnabled = false;
            var shown = _switcher.Current?.Id == server.Id;
            await _switcher.ForgetAsync(server).ConfigureAwait(true);
            if (!shown)
            {
                _done();
            }
        };
        var keep = new Button { Content = Localizer.Format("servers.cancel") };
        var asks = new StackPanel
        {
            Spacing = 8,
            IsVisible = false,
            Children =
            {
                new TextBlock { Text = Localizer.Format("servers.forgetAsk", ("server", server.Name)), TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { ConfirmRemove, keep } }
            }
        };
        keep.Click += (_, _) => asks.IsVisible = false;
        return asks;
    }

    private static Button Danger(string label)
    {
        var button = new Button { Content = Localizer.Format(label) };
        button.Bind(ForegroundProperty, button.GetResourceObservable("SemiColorDanger"));
        return button;
    }
}
