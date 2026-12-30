namespace Naqel.Plugins;

/// <summary>
/// Why a job failed, in the same terms as a failed transfer, whatever engine ran it.
/// </summary>
/// <param name="Kind">What kind of error it is</param>
/// <param name="Message">What went wrong, for the user</param>
/// <param name="IsTransient">Whether trying again later can succeed</param>
public sealed record JobError(TransferErrorKind Kind, string Message, bool IsTransient)
{
    /// <summary>
    /// Which side of the transfer it's from, where that's known, such as the source for a site that wants a sign-in, and the
    /// target for a storage that does.
    /// </summary>
    public TransferSide Side { get; init; }

    /// <summary>
    /// Its message's key in the catalogs of the plugin whose engine ran the job, which the UIs word in their
    /// language; <see cref="Message"/> is its English, shown where a language has none. <c>null</c> shows the English
    /// everywhere.
    /// </summary>
    public string? Key { get; init; }

    /// <summary>
    /// How long to wait before trying again, when the other side says so, such as until a file host's limit resets. From
    /// half a minute on, the job doesn't fail: it goes back to the queue, where it waits that long without holding a
    /// place (<see cref="JobInfo.WaitsUntil"/>), and is then tried again. An engine deals with shorter ones itself.
    /// </summary>
    public TimeSpan? RetryDelay { get; init; }

    /// <summary>The arguments of its message, by name, as its English has them.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether <paramref name="other"/> is the same error, its arguments compared by what they hold.</summary>
    public bool Equals(JobError? other) =>
        other is not null && Kind == other.Kind && Message == other.Message && IsTransient == other.IsTransient && Side == other.Side && Key == other.Key && RetryDelay == other.RetryDelay
        && Arguments.Count == other.Arguments.Count
        && Arguments.All(argument => other.Arguments.TryGetValue(argument.Key, out var value) && value == argument.Value);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Kind, Message, IsTransient, Side, Key, RetryDelay);

    /// <summary>
    /// The error for <paramref name="exception"/>: a <see cref="JobErrorException"/>'s own, also where a transfer failed with it, a <see cref="TransferException"/>
    /// keeps its kind, its side, whether it's transient and how long it asks to wait; anything else is a non-transient
    /// <see cref="TransferErrorKind.Unknown"/>.
    /// </summary>
    public static JobError From(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            JobErrorException named => named.Error,
            // As a source or a target threw it
            TransferFailedException { Error: JobErrorException named } => named.Error,
            TransferException transfer => new JobError(transfer.Kind, transfer.Message, transfer.IsTransient) { Side = transfer.Side, RetryDelay = transfer.RetryDelay },
            _ => new JobError(TransferErrorKind.Unknown, exception.Message, IsTransient: false)
        };
    }
}

/// <summary>
/// An error with words of its own (<see cref="JobError.Key"/>), which a job that fails with it has as its own
/// (<see cref="JobError.From"/>).
/// </summary>
#pragma warning disable CA1032 // It's nothing without its error
public class JobErrorException : TransferException
#pragma warning restore CA1032
{
    /// <summary>
    /// Creates an exception.
    /// </summary>
    /// <param name="error">The job's error</param>
    /// <param name="side">Which side the error came from, when the thrower knows</param>
    /// <param name="innerException">The error that caused this one</param>
    public JobErrorException(JobError error, TransferSide side = TransferSide.Unknown, Exception? innerException = null)
        : base((error ?? throw new ArgumentNullException(nameof(error))).Message, error.Kind, error.IsTransient, side, error.RetryDelay, innerException) =>
        Error = error;

    /// <summary>
    /// The job's error.
    /// </summary>
    public JobError Error { get; }
}
