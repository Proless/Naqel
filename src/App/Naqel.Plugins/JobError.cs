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
    /// Its message's key in the catalogs of the plugin whose engine ran the job (ADR-0028), which the UIs word in their
    /// language; <see cref="Message"/> is its English, shown where a language has none. <c>null</c> shows the English
    /// everywhere.
    /// </summary>
    public string? Key { get; init; }

    /// <summary>The arguments of its message, by name, as its English has them.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether <paramref name="other"/> is the same error, its arguments compared by what they hold.</summary>
    public bool Equals(JobError? other) =>
        other is not null && Kind == other.Kind && Message == other.Message && IsTransient == other.IsTransient && Key == other.Key
        && Arguments.Count == other.Arguments.Count
        && Arguments.All(argument => other.Arguments.TryGetValue(argument.Key, out var value) && value == argument.Value);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Kind, Message, IsTransient, Key);

    /// <summary>
    /// The error for <paramref name="exception"/>: a <see cref="TransferException"/> keeps its kind and whether it's
    /// transient; anything else is a non-transient <see cref="TransferErrorKind.Unknown"/>.
    /// </summary>
    public static JobError From(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is TransferException transfer
            ? new JobError(transfer.Kind, transfer.Message, transfer.IsTransient)
            : new JobError(TransferErrorKind.Unknown, exception.Message, IsTransient: false);
    }
}
