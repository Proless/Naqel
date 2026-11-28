using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Naqel.Desktop;

/// <summary>
/// A window of Naqel's. It draws its own title bar and window buttons in the app's theme instead of the system's, and
/// keeps the system's border, shadow, resizing and, on Windows, snapping. Every window of the app is one, so they all
/// look alike; its look is the <c>NaqelWindow</c> theme in <c>Themes/NaqelWindow.axaml</c>.
/// </summary>
internal class NaqelWindow : Window
{
    /// <summary>Defines <see cref="ShowsTitle"/>.</summary>
    public static readonly StyledProperty<bool> ShowsTitleProperty =
        AvaloniaProperty.Register<NaqelWindow, bool>(nameof(ShowsTitle), defaultValue: true);

    /// <summary>Defines <see cref="TitleBarLeftContent"/>.</summary>
    public static readonly StyledProperty<object?> TitleBarLeftContentProperty =
        AvaloniaProperty.Register<NaqelWindow, object?>(nameof(TitleBarLeftContent));

    /// <summary>Defines <see cref="TitleBarCenterContent"/>.</summary>
    public static readonly StyledProperty<object?> TitleBarCenterContentProperty =
        AvaloniaProperty.Register<NaqelWindow, object?>(nameof(TitleBarCenterContent));

    /// <summary>Defines <see cref="TitleBarRightContent"/>.</summary>
    public static readonly StyledProperty<object?> TitleBarRightContentProperty =
        AvaloniaProperty.Register<NaqelWindow, object?>(nameof(TitleBarRightContent));

    /// <summary>Defines <see cref="TitleBarBackground"/>.</summary>
    public static readonly StyledProperty<IBrush?> TitleBarBackgroundProperty =
        AvaloniaProperty.Register<NaqelWindow, IBrush?>(nameof(TitleBarBackground));

    /// <summary>Defines <see cref="TitleIcon"/>.</summary>
    public static readonly StyledProperty<IImage?> TitleIconProperty =
        AvaloniaProperty.Register<NaqelWindow, IImage?>(nameof(TitleIcon));

    /// <summary>Defines <see cref="ShowsCaptionButtons"/>.</summary>
    public static readonly StyledProperty<bool> ShowsCaptionButtonsProperty =
        AvaloniaProperty.Register<NaqelWindow, bool>(nameof(ShowsCaptionButtons), defaultValue: !OperatingSystem.IsMacOS());

    /// <summary>The title bar's height.</summary>
    public const double TitleBarHeight = 40;

    private Button? _minimize;
    private Button? _maximize;
    private Button? _close;

    public NaqelWindow()
    {
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = TitleBarHeight;
        // A window with a title bar gets one drawn over its own; only its border, for resizing, stays. macOS keeps
        // its buttons, which sit over the title bar's left end
        if (!OperatingSystem.IsMacOS())
        {
            WindowDecorations = WindowDecorations.BorderOnly;
        }
        Icon = AppIcon.Create();
        TitleIcon = AppIcon.Render(32);
        UpdateState();
    }

    /// <summary>Whether the title bar shows the app's icon and the window's title, before <see cref="TitleBarLeftContent"/>.</summary>
    public bool ShowsTitle
    {
        get => GetValue(ShowsTitleProperty);
        set => SetValue(ShowsTitleProperty, value);
    }

    // The title bar's three areas take only the room their content needs, and take the pointer there, so buttons in
    // them work; the rest of the title bar drags the window

    /// <summary>What the title bar shows at its left, after the title: such as the main window's button that folds its side bar.</summary>
    public object? TitleBarLeftContent
    {
        get => GetValue(TitleBarLeftContentProperty);
        set => SetValue(TitleBarLeftContentProperty, value);
    }

    /// <summary>What the title bar shows in its middle, such as a search box.</summary>
    public object? TitleBarCenterContent
    {
        get => GetValue(TitleBarCenterContentProperty);
        set => SetValue(TitleBarCenterContentProperty, value);
    }

    /// <summary>What the title bar shows at its right, before the window buttons, such as buttons of the window's own.</summary>
    public object? TitleBarRightContent
    {
        get => GetValue(TitleBarRightContentProperty);
        set => SetValue(TitleBarRightContentProperty, value);
    }

    /// <summary>The title bar's background, over the window's; none by default.</summary>
    public IBrush? TitleBarBackground
    {
        get => GetValue(TitleBarBackgroundProperty);
        set => SetValue(TitleBarBackgroundProperty, value);
    }

    /// <summary>The icon the title bar shows.</summary>
    public IImage? TitleIcon
    {
        get => GetValue(TitleIconProperty);
        set => SetValue(TitleIconProperty, value);
    }

    /// <summary>
    /// Whether the title bar has its own minimize, maximize and close buttons; not on macOS, which keeps its own at the
    /// left of a window like this.
    /// </summary>
    public bool ShowsCaptionButtons
    {
        get => GetValue(ShowsCaptionButtonsProperty);
        set => SetValue(ShowsCaptionButtonsProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(NaqelWindow);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_minimize != null)
        {
            _minimize.Click -= OnMinimize;
            _maximize!.Click -= OnMaximize;
            _close!.Click -= OnClose;
        }
        _minimize = e.NameScope.Find<Button>("PART_Minimize");
        _maximize = e.NameScope.Find<Button>("PART_Maximize");
        _close = e.NameScope.Find<Button>("PART_Close");
        if (_minimize != null)
        {
            _minimize.Click += OnMinimize;
            _maximize!.Click += OnMaximize;
            _close!.Click += OnClose;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty || change.Property == IsActiveProperty)
        {
            UpdateState();
        }
    }

    private void UpdateState()
    {
        PseudoClasses.Set(":maximized", WindowState == WindowState.Maximized);
        PseudoClasses.Set(":macos", OperatingSystem.IsMacOS());
        PseudoClasses.Set(":inactive", !IsActive);
    }

    private void OnMinimize(object? sender, EventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object? sender, EventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object? sender, EventArgs e) => Close();
}
