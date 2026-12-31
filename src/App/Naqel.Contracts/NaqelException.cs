namespace Naqel.Contracts;

/// <summary>
/// An operation that couldn't be done, and why. It's the same in-process and over the server's API.
/// </summary>
public sealed class NaqelException : Exception
{
    /// <summary>
    /// An operation that failed for no reason more specific than <see cref="NaqelErrorCode.Failed"/>.
    /// </summary>
    public NaqelException()
    {
    }

    /// <summary>
    /// An operation that failed, with <see cref="NaqelErrorCode.Failed"/>.
    /// </summary>
    public NaqelException(string message) : base(message)
    {
    }

    /// <summary>
    /// An operation that failed because of <paramref name="innerException"/>, with <see cref="NaqelErrorCode.Failed"/>.
    /// </summary>
    public NaqelException(string message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>
    /// An operation that failed for the reason <paramref name="code"/> names.
    /// </summary>
    public NaqelException(NaqelErrorCode code, string message, Exception? innerException = null) : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>Why it failed.</summary>
    public NaqelErrorCode Code { get; } = NaqelErrorCode.Failed;

    /// <summary>
    /// The message's key in the UI's catalogs, such as <c>locations.notFound</c>, so a UI can say it in its own language, or <c>null</c> when it has none, such as a plugin's own words; the message is the English.
    /// </summary>
    public string? Key { get; init; }

    /// <summary>The values the message names, such as the location's name, by their names in the message.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The service to sign in to (<see cref="ServiceInfo.Service"/>), with <see cref="NaqelErrorCode.SignInNeeded"/>,
    /// after which it can be tried again; <c>null</c> otherwise.
    /// </summary>
    public string? Service { get; init; }
}

/// <summary>
/// Why one part of an operation couldn't be done, where the others could: a <see cref="NaqelException"/> as data.
/// </summary>
/// <param name="Code">Why it failed</param>
/// <param name="Message">What went wrong, in English</param>
public sealed record NaqelError(NaqelErrorCode Code, string Message)
{
    /// <summary>The message's key in the UI's catalogs, as in <see cref="NaqelException.Key"/>.</summary>
    public string? Key { get; init; }

    /// <summary>The values the message names, by their names in the message.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();

    /// <summary>The service to sign in to, as in <see cref="NaqelException.Service"/>.</summary>
    public string? Service { get; init; }

    /// <summary>
    /// What <paramref name="exception"/> says.
    /// </summary>
    public static NaqelError Of(NaqelException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return new NaqelError(exception.Code, exception.Message) { Key = exception.Key, Arguments = exception.Arguments, Service = exception.Service };
    }
}

/// <summary>
/// Why an operation failed.
/// </summary>
public enum NaqelErrorCode
{
    /// <summary>For no reason more specific.</summary>
    Failed,

    /// <summary>What it's about isn't there, such as a transfer that was removed.</summary>
    NotFound,

    /// <summary>Something with the same name is already there.</summary>
    AlreadyExists,

    /// <summary>A value isn't valid.</summary>
    InvalidArgument,

    /// <summary>It can't be done in the state it's in, such as resuming a completed transfer.</summary>
    InvalidState,

    /// <summary>What does it can't, such as an engine that can't pause.</summary>
    NotSupported,

    /// <summary>Nothing handles the link, such as one of a protocol no plugin offers.</summary>
    UnsupportedLink,

    /// <summary>
    /// What it's about needs an account at the service <see cref="NaqelException.Service"/> names, such as a video for
    /// members only, or the account's sign-in ended (<see cref="IAccountOperations.SignInAsync"/>).
    /// </summary>
    SignInNeeded,

    /// <summary>The events weren't read fast enough, and some were lost.</summary>
    FellBehind,

    /// <summary>
    /// A Naqel Server with a password wasn't given it or one of its API keys, or not a valid one. Only an operation
    /// over a server's API fails this way.
    /// </summary>
    Unauthorized
}
