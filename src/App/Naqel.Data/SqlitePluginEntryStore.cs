using Microsoft.EntityFrameworkCore;
using Naqel.Manager;

namespace Naqel.Data;

/// <summary>
/// The entries of the plugins' lists in the database, their secret values encrypted together.
/// </summary>
internal sealed class SqlitePluginEntryStore(NaqelDatabase database) : IPluginEntryStore
{
    public async Task<IReadOnlyList<StoredPluginEntry>> GetAllAsync(string pluginId, CancellationToken cancellationToken)
    {
        await using var context = database.Context();
        var rows = await context.PluginEntries.AsNoTracking().Where(row => row.PluginId == pluginId).OrderBy(row => row.Position)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(row => new StoredPluginEntry(row.Id, row.Kind, row.Name)
        {
            Settings = DataJson.Read<Dictionary<string, string>>(row.Settings) ?? [],
            Secrets = (row.Secrets is { } secrets ? DataJson.Read<Dictionary<string, string>>(database.TryUnprotect(secrets) ?? "{}") : null) ?? []
        })];
    }

    public Task SaveAsync(string pluginId, StoredPluginEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return database.WriteAsync(async context =>
        {
            var row = await context.PluginEntries.FirstOrDefaultAsync(row => row.PluginId == pluginId && row.Id == entry.Id, cancellationToken).ConfigureAwait(false);
            if (row == null)
            {
                row = new PluginEntryRow { PluginId = pluginId, Id = entry.Id };
                context.PluginEntries.Add(row);
            }
            row.Kind = entry.Kind;
            row.Name = entry.Name;
            row.Settings = DataJson.Write(entry.Settings);
            row.Secrets = entry.Secrets.Count == 0 ? null : database.Protector.Protect(DataJson.Write(entry.Secrets));
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task RemoveAsync(string pluginId, string id, CancellationToken cancellationToken) => database.WriteAsync(async context =>
        await context.PluginEntries.Where(row => row.PluginId == pluginId && row.Id == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false),
        cancellationToken);
}
