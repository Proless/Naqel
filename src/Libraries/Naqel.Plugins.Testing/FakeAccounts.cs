namespace Naqel.Plugins.Testing;

/// <summary>
/// The user's accounts in a test.
/// </summary>
public sealed class FakeAccounts : IAccounts
{
    private readonly List<(AccountInfo Account, string Token, string? Refreshed)> _accounts = [];

    /// <summary>
    /// Signs in to an account.
    /// </summary>
    /// <param name="account">The account</param>
    /// <param name="token">The token a plugin gets for it</param>
    /// <param name="refreshed">The one it gets when it asks for a fresh one, or <c>null</c> where the account then has to be
    /// signed in to again</param>
    public void Add(AccountInfo account, string token, string? refreshed = null)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(token);
        _accounts.Add((account, token, refreshed));
    }

    /// <summary>
    /// Signs out of every account.
    /// </summary>
    public void Clear() => _accounts.Clear();

    /// <inheritdoc />
    public IReadOnlyList<AccountInfo> OfService(string service) => [.. _accounts.Where(known => known.Account.Service == service).Select(known => known.Account)];

    /// <inheritdoc />
    public Task<string> GetTokenAsync(string service, string accountId, bool refresh, CancellationToken cancellationToken)
    {
        var (account, token, refreshed) = _accounts.Find(known => known.Account.Service == service && known.Account.Id == accountId);
        return account == null ? Task.FromException<string>(new KeyNotFoundException($"There's no account {accountId} for {service}"))
            : !refresh ? Task.FromResult(token)
            : refreshed != null ? Task.FromResult(refreshed)
            : Task.FromException<string>(new TransferException($"Sign in to {service} again", TransferErrorKind.Unauthorized, isTransient: false));
    }
}
