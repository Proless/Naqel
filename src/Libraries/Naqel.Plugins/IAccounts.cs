namespace Naqel.Plugins;

/// <summary>
/// The user's accounts, as a plugin uses them: to list them, and to get tokens for them. It gets those of the services it
/// signs in to itself (<see cref="IPluginRegistry.AddAccountProvider"/>); another plugin's accounts aren't there for it.
/// </summary>
public interface IAccounts
{
    /// <summary>
    /// The accounts for <paramref name="service"/>, in the order they were signed in to.
    /// </summary>
    IReadOnlyList<AccountInfo> OfService(string service);

    /// <summary>
    /// A token for an account: the current one, or with <paramref name="refresh"/> a fresh one, such as when the service
    /// refused the current one.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There's no such account</exception>
    /// <exception cref="TransferException">The account needs signing in again (<see cref="TransferErrorKind.Unauthorized"/>)</exception>
    Task<string> GetTokenAsync(string service, string accountId, bool refresh, CancellationToken cancellationToken);
}
