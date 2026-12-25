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
    private static HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    /// <summary>
    /// Runs a test on the UI thread, to its end: <c>Dispatch</c> itself hands back a task's task, whose failures
    /// nobody sees.
    /// </summary>
    public static Task RunAsync(Func<Task> test) => Session.Dispatch(async () =>
    {
        await test();
        return true;
    }, TestContext.Current.CancellationToken);

    /// <inheritdoc cref="RunAsync(Func{Task})" />
    public static Task RunAsync(Action test) => Session.Dispatch(test, TestContext.Current.CancellationToken);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont();
}
