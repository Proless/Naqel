using Naqel.Contracts;

namespace Naqel.Application;

/// <summary>
/// Turns what the manager and the plugins throw into the contracts' <see cref="NaqelException"/>, so an operation
/// fails the same way in-process and over the server's API.
/// </summary>
internal static class Errors
{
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

    public static NaqelException NotFound(string message) => new(NaqelErrorCode.NotFound, message);

    public static NaqelException Invalid(string message) => new(NaqelErrorCode.InvalidArgument, message);

    // Cancelling stays cancelling; whatever else fails, an operation says so with a NaqelException
    private static NaqelException? Map(Exception exception) => exception switch
    {
        NaqelException or OperationCanceledException => null,
        KeyNotFoundException => new(NaqelErrorCode.NotFound, exception.Message, exception),
        TransferException { Kind: TransferErrorKind.Unsupported } => new(NaqelErrorCode.UnsupportedLink, exception.Message, exception),
        TransferException { Kind: TransferErrorKind.NotFound } => new(NaqelErrorCode.NotFound, exception.Message, exception),
        NotSupportedException => new(NaqelErrorCode.NotSupported, exception.Message, exception),
        ArgumentException => new(NaqelErrorCode.InvalidArgument, exception.Message, exception),
        InvalidOperationException => new(NaqelErrorCode.InvalidState, exception.Message, exception),
        _ => new(NaqelErrorCode.Failed, exception.Message, exception)
    };
}
