using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Application;

/// <summary>
/// Turns what the manager and the plugins throw into the contracts' <see cref="NaqelException"/>, so an operation
/// fails the same way in-process and over the server's API.
/// </summary>
internal static class Errors
{
    // How many transfers a message names before it only says that there are more
    private const int Few = 3;

    /// <summary>The first few of the transfers an error is about, by what <paramref name="name"/> calls them, and an ellipsis for any more.</summary>
    public static string FirstFew(IReadOnlyList<TransferInfo> transfers, Func<TransferInfo, string> name) =>
        string.Join(", ", transfers.Take(Few).Select(name)) + (transfers.Count > Few ? ", …" : "");

    public static async Task<T> Guard<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (Exception ex) when (Map(ex) is { } mapped)
        {
            throw mapped;
        }
    }

    public static T Guard<T>(Func<T> operation)
    {
        try
        {
            return operation();
        }
        catch (Exception ex) when (Map(ex) is { } mapped)
        {
            throw mapped;
        }
    }

    public static async Task Guard(Func<Task> operation)
    {
        try
        {
            await operation().ConfigureAwait(false);
        }
        catch (Exception ex) when (Map(ex) is { } mapped)
        {
            throw mapped;
        }
    }

    /// <summary>Something asked for that isn't there, by its message's key (<see cref="ErrorMessages"/>).</summary>
    public static NaqelException NotFound(string key, params (string Name, object? Value)[] arguments) =>
        ErrorMessages.Create(NaqelErrorCode.NotFound, key, arguments);

    /// <summary>Something asked for that can't be, by its message's key (<see cref="ErrorMessages"/>).</summary>
    public static NaqelException Invalid(string key, params (string Name, object? Value)[] arguments) =>
        ErrorMessages.Create(NaqelErrorCode.InvalidArgument, key, arguments);

    /// <summary>What went wrong, as an operation says it.</summary>
    public static NaqelException Of(Exception exception) => exception as NaqelException ?? Map(exception) ?? new(NaqelErrorCode.Failed, exception.Message, exception);

    // Cancelling stays cancelling; whatever else fails, an operation says so with a NaqelException
    private static NaqelException? Map(Exception exception) => exception switch
    {
        NaqelException or OperationCanceledException => null,
        PluginProblemException { Problem: var problem } => ErrorMessages.Create(NaqelErrorCode.InvalidArgument, problem.Key, exception, [.. problem.Arguments.Select(argument => (argument.Key, (object?)argument.Value))]),
        KeyNotFoundException => new(NaqelErrorCode.NotFound, exception.Message, exception),
        TransferException { Kind: TransferErrorKind.Unsupported } => new(NaqelErrorCode.UnsupportedLink, exception.Message, exception),
        TransferException { Kind: TransferErrorKind.NotFound } => new(NaqelErrorCode.NotFound, exception.Message, exception),
        NotSupportedException => new(NaqelErrorCode.NotSupported, exception.Message, exception),
        ArgumentException => new(NaqelErrorCode.InvalidArgument, exception.Message, exception),
        InvalidOperationException => new(NaqelErrorCode.InvalidState, exception.Message, exception),
        _ => new(NaqelErrorCode.Failed, exception.Message, exception)
    };
}
