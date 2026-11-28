using System.Reactive.Linq;
using Naqel.Contracts;
using ReactiveUI.Reactive;

namespace Naqel.Presentation.Tests;

/// <summary>
/// Runs the view models' commands as a click does: only when they can run, with Naqel's errors shown by the view
/// model rather than thrown.
/// </summary>
internal static class Commands
{
    /// <summary>Whether the command can run now, as its button would show.</summary>
    public static bool CanRun<TParam, TResult>(this ReactiveCommand<TParam, TResult> command) =>
        command.CanExecute.FirstAsync().Wait();

    /// <summary>Runs the command, which must be able to run, and waits for it.</summary>
    public static async Task RunAsync<TParam, TResult>(this ReactiveCommand<TParam, TResult> command, TParam parameter = default!)
    {
        Assert.True(command.CanRun(), "the command can run");
        try
        {
            await command.Execute(parameter).DefaultIfEmpty();
        }
        catch (NaqelException)
        {
            // The view model shows it, from the command's errors
        }
    }
}
