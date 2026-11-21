using Microsoft.EntityFrameworkCore;
using Naqel.Manager;

namespace Naqel.Data;

internal sealed class SqliteSecretStore(NaqelDatabase database) : ISecretStore
{
    public async Task<string?> GetAsync(string scope, string key, CancellationToken cancellationToken)
    {
        await using var context = database.Context();
        var value = await context.Secrets.AsNoTracking()
            .Where(row => row.Scope == scope && row.Key == key)
            .Select(row => row.Value)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return value == null ? null : database.TryUnprotect(value);
    }

    public Task SetAsync(string scope, string key, string? value, CancellationToken cancellationToken) => database.WriteAsync(async context =>
    {
        var row = await context.Secrets.FirstOrDefaultAsync(row => row.Scope == scope && row.Key == key, cancellationToken).ConfigureAwait(false);
        if (value == null)
        {
            if (row != null)
            {
                context.Secrets.Remove(row);
            }
        }
        else
        {
            if (row == null)
            {
                row = new SecretRow { Scope = scope, Key = key };
                context.Secrets.Add(row);
            }
            row.Value = database.Protector.Protect(value);
        }
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    public Task DeleteScopeAsync(string scope, CancellationToken cancellationToken) => database.WriteAsync(
        context => context.Secrets.Where(row => row.Scope == scope).ExecuteDeleteAsync(cancellationToken),
        cancellationToken);
}
