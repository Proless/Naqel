using Microsoft.EntityFrameworkCore;
using Naqel.Manager;

namespace Naqel.Data;

internal sealed class SqliteSettingsStore(NaqelDatabase database) : ISettingsStore
{
    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(string scope, CancellationToken cancellationToken)
    {
        await using var context = database.Context();
        var rows = await context.Settings.AsNoTracking().Where(row => row.Scope == scope).ToListAsync(cancellationToken).ConfigureAwait(false);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if ((row.Secret ? database.TryUnprotect(row.Value) : row.Value) is { } value)
            {
                values[row.Key] = value;
            }
        }
        return values;
    }

    public Task SetAsync(string scope, string key, string? value, bool secret, CancellationToken cancellationToken) => database.WriteAsync(async context =>
    {
        var row = await context.Settings.FirstOrDefaultAsync(row => row.Scope == scope && row.Key == key, cancellationToken).ConfigureAwait(false);
        if (value == null)
        {
            if (row != null)
            {
                context.Settings.Remove(row);
            }
        }
        else
        {
            if (row == null)
            {
                row = new SettingRow { Scope = scope, Key = key };
                context.Settings.Add(row);
            }
            row.Value = secret ? database.Protector.Protect(value) : value;
            row.Secret = secret;
        }
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }, cancellationToken);
}
