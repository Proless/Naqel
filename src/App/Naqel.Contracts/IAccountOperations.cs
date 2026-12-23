using Naqel.Plugins;

namespace Naqel.Contracts;

/// <summary>
/// The user's accounts with services, which plugins use to sign in.
/// </summary>
public interface IAccountOperations
{
    /// <summary>
    /// The accounts signed in.
    /// </summary>
    Task<IReadOnlyList<AccountInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The services an account can be signed in to, through the plugins.
    /// </summary>
    Task<IReadOnlyList<ServiceInfo>> ListServicesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Signs in to an account of <paramref name="service"/>. The service's plugin asks the user what it needs, such as
    /// to open a sign-in page, through questions (<see cref="INaqel.Interactions"/>), so this returns once they're
    /// answered.
    /// </summary>
    /// <param name="service">The service (<see cref="ServiceInfo.Service"/>)</param>
    /// <param name="reference">The link the account is for, such as one that couldn't be read for want of an account
    /// (<see cref="NaqelErrorCode.SignInNeeded"/>), or <c>null</c>; a service of many sites asks about its site then</param>
    /// <param name="cancellationToken">Stops signing in</param>
    /// <exception cref="NaqelException">No plugin signs in to the service (<see cref="NaqelErrorCode.NotFound"/>)</exception>
    Task<AccountInfo> SignInAsync(string service, Uri? reference = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Signs out of an account, and forgets it.
    /// </summary>
    Task SignOutAsync(string service, string accountId, CancellationToken cancellationToken = default);
}

/// <summary>
/// A service accounts can be signed in to.
/// </summary>
/// <param name="Service">Its name, such as <c>dropbox</c></param>
/// <param name="Title">What the UIs call it</param>
public sealed record ServiceInfo(string Service, string Title)
{
    /// <summary>The id of the plugin it comes from, whose catalogs word it.</summary>
    public string? PluginId { get; init; }
}
