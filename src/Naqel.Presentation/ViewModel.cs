using CommunityToolkit.Mvvm.ComponentModel;
using Naqel.Contracts;

namespace Naqel.Presentation;

/// <summary>
/// What every view model has: whether it's busy, and the last error to show.
/// </summary>
public abstract partial class ViewModel : ObservableObject
{
    /// <summary>The last operation's error, to show, or <c>null</c>.</summary>
    [ObservableProperty]
    public partial string? Error { get; set; }

    /// <summary>Whether an operation is running.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>
    /// Runs an operation, showing what it can't do as <see cref="Error"/> rather than failing.
    /// </summary>
    protected async Task RunAsync(Func<Task> operation) => await TryRunAsync(operation).ConfigureAwait(true);

    /// <summary>
    /// Runs an operation, showing what it can't do as <see cref="Error"/> rather than failing.
    /// </summary>
    /// <returns>Whether it succeeded</returns>
    protected async Task<bool> TryRunAsync(Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        Error = null;
        IsBusy = true;
        try
        {
            await operation().ConfigureAwait(true);
            return true;
        }
        catch (NaqelException ex)
        {
            Error = ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
