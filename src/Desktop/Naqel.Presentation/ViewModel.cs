using System.Reactive.Linq;
using Naqel.Contracts;
using ReactiveUI;
using ReactiveUI.Reactive;
using ReactiveUI.SourceGenerators;

namespace Naqel.Presentation;

/// <summary>
/// What every view model has: the last error its commands met, to show.
/// </summary>
public abstract partial class ViewModel : ReactiveObject
{
    /// <summary>The last command's error, to show, or <c>null</c>; it goes when a command starts again.</summary>
    [Reactive]
    public partial string? Error { get; set; }

    /// <summary>
    /// Shows what <paramref name="commands"/> can't do as <see cref="Error"/> rather than failing: Naqel's own errors,
    /// such as a link no plugin handles. Anything else is a bug, and goes on to ReactiveUI's handler.
    /// </summary>
    protected void ShowErrorsOf(params IReactiveCommand[] commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        foreach (var command in commands)
        {
            command.IsExecuting.Where(executing => executing).Subscribe(_ => Error = null);
            command.ThrownExceptions.Subscribe(ex =>
            {
                if (ex is NaqelException naqel)
                {
                    Error = naqel.Message;
                }
                else
                {
                    RxState.DefaultExceptionHandler.OnNext(ex);
                }
            });
        }
    }
}
