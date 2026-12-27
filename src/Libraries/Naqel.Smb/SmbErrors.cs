using SMBLibrary;

namespace Naqel.Smb;

/// <summary>
/// What an SMB server's answers mean to the engine: what can be tried again, and what can't.
/// </summary>
internal static class SmbErrors
{
    // Not among SMBLibrary's: the user's quota is used up
    private const NTStatus QuotaExceeded = (NTStatus)0xC0000044;
    private const NTStatus NotSameDevice = (NTStatus)0xC00000D4;

    /// <summary>Whether <paramref name="status"/> says there's nothing at a path.</summary>
    public static bool IsNotThere(NTStatus status) => status is
        NTStatus.STATUS_NO_SUCH_FILE or
        NTStatus.STATUS_OBJECT_NAME_NOT_FOUND or
        NTStatus.STATUS_OBJECT_PATH_NOT_FOUND or
        NTStatus.STATUS_OBJECT_NAME_INVALID or
        NTStatus.STATUS_NOT_A_DIRECTORY;

    /// <summary>Whether the connection can't be used after <paramref name="status"/>.</summary>
    public static bool EndsConnection(NTStatus status) => status is
        NTStatus.STATUS_IO_TIMEOUT or
        NTStatus.STATUS_INVALID_SMB or
        NTStatus.STATUS_NETWORK_NAME_DELETED or
        NTStatus.STATUS_USER_SESSION_DELETED;

    /// <summary>What <paramref name="status"/> means for <paramref name="what"/>, a path or a server.</summary>
    public static TransferException Of(NTStatus status, string what) => status switch
    {
        NTStatus.STATUS_NO_SUCH_FILE or NTStatus.STATUS_OBJECT_NAME_NOT_FOUND or NTStatus.STATUS_OBJECT_PATH_NOT_FOUND or NTStatus.STATUS_NOT_A_DIRECTORY =>
            new($"'{what}' not found", TransferErrorKind.NotFound),
        NTStatus.STATUS_OBJECT_NAME_INVALID or NTStatus.STATUS_OBJECT_PATH_INVALID or NTStatus.STATUS_OBJECT_PATH_SYNTAX_BAD =>
            new($"The server doesn't accept the name '{what}'", TransferErrorKind.Unsupported),
        NotSameDevice => new($"'{what}' is on another disk of the server", TransferErrorKind.Unsupported),
        NTStatus.STATUS_OBJECT_NAME_COLLISION => new($"There's something at '{what}' already", TransferErrorKind.AlreadyExists),
        NTStatus.STATUS_ACCESS_DENIED or NTStatus.STATUS_CANNOT_DELETE or NTStatus.STATUS_PRIVILEGE_NOT_HELD or NTStatus.STATUS_MEDIA_WRITE_PROTECTED =>
            new($"The server doesn't allow this on '{what}'", TransferErrorKind.AccessDenied),
        NTStatus.STATUS_SHARING_VIOLATION or NTStatus.STATUS_FILE_LOCK_CONFLICT or NTStatus.STATUS_DELETE_PENDING =>
            new($"'{what}' is in use on the server", TransferErrorKind.AccessDenied, isTransient: true),
        NTStatus.STATUS_DISK_FULL or QuotaExceeded => new("There's no room left on the server", TransferErrorKind.InsufficientStorage),
        NTStatus.STATUS_LOGON_FAILURE or NTStatus.STATUS_WRONG_PASSWORD => new("The server refused the user name or password", TransferErrorKind.Unauthorized),
        NTStatus.STATUS_ACCOUNT_RESTRICTION or NTStatus.STATUS_INVALID_LOGON_HOURS or NTStatus.STATUS_INVALID_WORKSTATION or
            NTStatus.STATUS_PASSWORD_EXPIRED or NTStatus.STATUS_PASSWORD_MUST_CHANGE or NTStatus.STATUS_ACCOUNT_DISABLED or
            NTStatus.STATUS_ACCOUNT_EXPIRED or NTStatus.STATUS_ACCOUNT_LOCKED_OUT or NTStatus.STATUS_LOGON_TYPE_NOT_GRANTED =>
            new($"The server rejected the sign-in ({status})", TransferErrorKind.Unauthorized),
        NTStatus.STATUS_IO_TIMEOUT => new($"The server didn't respond in time ({what})", TransferErrorKind.Timeout, isTransient: true),
        NTStatus.STATUS_INVALID_SMB or NTStatus.STATUS_NETWORK_NAME_DELETED or NTStatus.STATUS_USER_SESSION_DELETED =>
            new($"The connection to the server failed ({what})", TransferErrorKind.Network, isTransient: true),
        NTStatus.STATUS_TOO_MANY_SESSIONS or NTStatus.STATUS_REQUEST_NOT_ACCEPTED or NTStatus.STATUS_INSUFFICIENT_RESOURCES or
            NTStatus.STATUS_INSUFF_SERVER_RESOURCES or NTStatus.STATUS_TOO_MANY_OPENED_FILES =>
            new($"The server is too busy ({status})", TransferErrorKind.Protocol, isTransient: true),
        _ => new($"The server refused it ({what}): {status}", TransferErrorKind.Protocol)
    };
}
