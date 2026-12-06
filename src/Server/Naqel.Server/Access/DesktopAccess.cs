using System.Security.Cryptography;

namespace Naqel.Server.Access;

/// <summary>
/// Who may use the desktop app's own API: only its window, signed in with a link the app hands it
/// (<see cref="SignInLinks"/>), for a cookie that lasts as long as the app runs; there's no password and there are no
/// API keys. The cookie's keys are kept in memory only, so a sign-in never outlives the app.
/// </summary>
internal sealed class DesktopAccess
{
    /// <summary>This run's, so a cookie from another run, or another app's, isn't taken.</summary>
    public string Stamp { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
}
