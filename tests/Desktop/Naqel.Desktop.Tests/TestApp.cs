using Avalonia;
using Avalonia.Headless;

namespace Naqel.Desktop.Tests;

/// <summary>
/// The app as the tests run it: its styles and templates, drawn by Skia without a screen.
/// </summary>
public static class TestApp
{
    /// <summary>
    /// The one UI thread every test of a window runs on, with the app's styles and templates; Avalonia takes one
    /// platform per process, so the tests share it.
    /// </summary>
    public static HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont();
}
