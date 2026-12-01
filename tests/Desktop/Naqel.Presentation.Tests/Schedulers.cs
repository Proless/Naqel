using System.Reactive.Concurrency;
using System.Runtime.CompilerServices;
using ReactiveUI.Reactive;

namespace Naqel.Presentation.Tests;

internal static class Schedulers
{
    /// <summary>
    /// What the view models surface, such as whether a command can run, surfaces at once on the thread it happens
    /// on: the tests' UI thread, as the app's dispatcher does on its own. Without a UI framework ReactiveUI would hand
    /// it to the thread pool, where a command that just finished still can't run for a moment.
    /// </summary>
    [ModuleInitializer]
    internal static void SurfaceAtOnce() => RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;
}
