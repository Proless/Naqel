using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Naqel.Desktop.Localization;
using Path = Avalonia.Controls.Shapes.Path;

namespace Naqel.Desktop;

/// <summary>What the app's own views in the window are made of, so they look alike: a page with its title, a field, an icon.</summary>
internal static class PanelParts
{
    // Lucide's icons, as the web UI has them, in a square of 24
    public const string ArrowLeft = "M12,19 L5,12 L12,5 M19,12 H5";
    public const string Computer = "M4,3 H20 A2,2 0 0 1 22,5 V15 A2,2 0 0 1 20,17 H4 A2,2 0 0 1 2,15 V5 A2,2 0 0 1 4,3 Z M8,21 H16 M12,17 V21";
    public const string Server = "M4,2 H20 A2,2 0 0 1 22,4 V8 A2,2 0 0 1 20,10 H4 A2,2 0 0 1 2,8 V4 A2,2 0 0 1 4,2 Z M4,14 H20 A2,2 0 0 1 22,16 V20 A2,2 0 0 1 20,22 H4 A2,2 0 0 1 2,20 V16 A2,2 0 0 1 4,14 Z M6,6 H6.01 M6,18 H6.01";
    public const string Pencil = "M21.174,6.812 A1,1 0 0 0 17.188,2.825 L3.842,16.174 A2,2 0 0 0 3.342,17.004 L2.021,21.356 A0.5,0.5 0 0 0 2.644,21.978 L6.997,20.658 A2,2 0 0 0 7.827,20.161 Z M15,5 L19,9";
    public const string Check = "M20,6 L9,17 L4,12";

    /// <summary>A page: the way back, if there's one, its title, its one action, if it has one, and what's on it.</summary>
    public static ScrollViewer Page(string title, Button? back, Control? action, params Control[] content)
    {
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
        if (back != null)
        {
            heading.Children.Add(back);
        }
        var name = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetHeadingLevel(name, 1);
        Grid.SetColumn(name, 1);
        heading.Children.Add(name);
        if (action != null)
        {
            Grid.SetColumn(action, 2);
            heading.Children.Add(action);
        }
        var page = new StackPanel { Margin = new Thickness(24, 32), MaxWidth = 560, Spacing = 24, Children = { heading } };
        page.Children.AddRange(content);
        return new ScrollViewer { Content = page };
    }

    /// <summary>The way back, an arrow.</summary>
    public static Button Back(Action back) => IconButton(ArrowLeft, Localizer.Format("window.back"), back, mirrored: true);

    /// <summary>A button with only an icon, which says what it does to who points at it or hears it.</summary>
    public static Button IconButton(string icon, string name, Action act, bool mirrored = false)
    {
        var button = new Button { Content = Icon(icon, mirrored), Width = 36, Height = 36, Padding = default, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Bind(StyledElement.ThemeProperty, button.GetResourceObservable("BorderlessButton"));
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => act();
        return button;
    }

    /// <summary>An icon in the colour of quieter text; one that points along the line is mirrored in Arabic.</summary>
    public static Control Icon(string data, bool mirrored = false)
    {
        var icon = new Path { Data = Geometry.Parse(data), StrokeThickness = 2, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        icon.Bind(Shape.StrokeProperty, icon.GetResourceObservable("SemiColorText1"));
        // On the whole square, so a narrow icon isn't drawn larger than a wide one
        var box = new Viewbox { Width = 18, Height = 18, Child = new Canvas { Width = 24, Height = 24, Children = { icon } } };
        if (!mirrored)
        {
            box.FlowDirection = FlowDirection.LeftToRight;
        }
        return box;
    }

    /// <summary>The one main action of a page, filled with the accent.</summary>
    public static Button MainButton(string label)
    {
        var button = new Button { Content = label };
        button.Bind(StyledElement.ThemeProperty, button.GetResourceObservable("SolidButton"));
        return button;
    }

    /// <summary>A field below its label, and below it what has to be said about it.</summary>
    public static StackPanel Field(string label, TextBox input, string? about = null)
    {
        AutomationProperties.SetName(input, label);
        var field = new StackPanel { Spacing = 4, Children = { new TextBlock { Text = label, FontSize = 12 }, input } };
        if (about != null)
        {
            field.Children.Add(Quiet(about));
        }
        return field;
    }

    /// <summary>Quieter, smaller text.</summary>
    public static TextBlock Quiet(string? text)
    {
        var quiet = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        quiet.Bind(TextBlock.ForegroundProperty, quiet.GetResourceObservable("SemiColorText1"));
        return quiet;
    }

    /// <summary>Where a problem is said, hidden until there's one.</summary>
    public static TextBlock Problem()
    {
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
        problem.Bind(TextBlock.ForegroundProperty, problem.GetResourceObservable("SemiColorDanger"));
        return problem;
    }

    /// <summary>Does <paramref name="act"/> on Enter in any of the fields.</summary>
    public static void OnEnter(Func<Task> act, params TextBox[] fields)
    {
        foreach (var field in fields)
        {
            field.KeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    await act().ConfigureAwait(true);
                }
            };
        }
    }
}
