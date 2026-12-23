using Naqel.Contracts;
using Naqel.Plugins;

namespace Naqel.Application;

internal sealed class AccountOperations(NaqelApp app) : IAccountOperations
{
    public Task<IReadOnlyList<AccountInfo>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(app.Manager.Accounts.All);

    public Task<IReadOnlyList<ServiceInfo>> ListServicesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ServiceInfo>>([.. app.Manager.Accounts.Providers.Select(provider => new ServiceInfo(provider.Service, provider.Title)
        {
            PluginId = app.PluginIdOf(registrations => registrations.AccountProviders.Contains(provider))
        })]);

    public Task<AccountInfo> SignInAsync(string service, Uri? reference = null, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        var account = await app.Manager.Accounts.SignInAsync(service, reference, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new AccountsChanged { Time = app.Now });
        return account;
    });

    public Task SignOutAsync(string service, string accountId, CancellationToken cancellationToken = default) => Errors.Guard(async () =>
    {
        await app.Manager.Accounts.SignOutAsync(service, accountId, cancellationToken).ConfigureAwait(false);
        app.Events.Publish(new AccountsChanged { Time = app.Now });
    });
}
