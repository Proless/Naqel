using Microsoft.EntityFrameworkCore;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Data;

internal sealed class SqliteTransferStore(NaqelDatabase database) : ITransferStore
{
    public async Task<IReadOnlyList<StoredTransfer>> LoadAsync(CancellationToken cancellationToken)
    {
        await using var context = database.Context();
        var rows = await context.Transfers.AsNoTracking().OrderBy(row => row.Position).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(ToStored)];
    }

    // Saving the context's changes is one transaction
    public Task AddAsync(IReadOnlyCollection<StoredTransfer> transfers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transfers);
        return database.WriteAsync(async context =>
        {
            foreach (var transfer in transfers)
            {
                var row = new TransferRow { Id = transfer.Transfer.Id };
                Fill(row, transfer);
                context.Transfers.Add(row);
            }
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task SaveAsync(IReadOnlyCollection<StoredTransfer> transfers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transfers);
        var ids = transfers.Select(transfer => transfer.Transfer.Id).ToList();
        return database.WriteAsync(async context =>
        {
            var rows = await context.Transfers.Where(row => ids.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken).ConfigureAwait(false);
            foreach (var transfer in transfers)
            {
                if (!rows.TryGetValue(transfer.Transfer.Id, out var row))
                {
                    row = new TransferRow { Id = transfer.Transfer.Id };
                    context.Transfers.Add(row);
                }
                Fill(row, transfer);
            }
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    private static void Fill(TransferRow row, StoredTransfer transfer)
    {
        var info = transfer.Transfer;
        row.Reference = info.Reference.OriginalString;
        row.Destination = info.Destination.OriginalString;
        row.Engine = info.Engine;
        row.Resolver = info.Resolver;
        row.EngineTransferId = transfer.EngineTransferId;
        row.State = info.State;
        row.Added = info.Added;
        row.Completed = info.Completed;
        row.Progress = DataJson.Write(info.Progress);
        row.Limits = DataJson.Write(info.Limits);
        row.WriteMode = info.WriteMode;
        row.Settings = DataJson.Write(info.Settings);
        row.Labels = DataJson.Write(info.Labels.Order(StringComparer.Ordinal).ToList());
        row.Data = DataJson.Write(NotesOf(info));
        row.Error = info.Error == null ? null : DataJson.Write(info.Error);
    }

    public Task DeleteAsync(IReadOnlyCollection<string> transferIds, CancellationToken cancellationToken) => database.WriteAsync(async context =>
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await context.Transfers.Where(row => transferIds.Contains(row.Id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await context.EngineState.Where(row => transferIds.Contains(row.TransferId)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    public Task ClearEngineStateAsync(string transferId, CancellationToken cancellationToken) => database.WriteAsync(context =>
        context.EngineState.Where(row => row.TransferId == transferId).ExecuteDeleteAsync(cancellationToken), cancellationToken);

    public async Task<string?> GetEngineStateAsync(string transferId, string key, CancellationToken cancellationToken)
    {
        await using var context = database.Context();
        return await context.EngineState.AsNoTracking()
            .Where(row => row.TransferId == transferId && row.Key == key)
            .Select(row => row.Value)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task SetEngineStateAsync(string transferId, string key, string? value, CancellationToken cancellationToken) => database.WriteAsync(async context =>
    {
        var row = await context.EngineState.FirstOrDefaultAsync(row => row.TransferId == transferId && row.Key == key, cancellationToken).ConfigureAwait(false);
        if (value == null)
        {
            if (row != null)
            {
                context.EngineState.Remove(row);
            }
        }
        else if (row == null)
        {
            context.EngineState.Add(new EngineStateRow { TransferId = transferId, Key = key, Value = value });
        }
        else
        {
            row.Value = value;
        }
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    // What few transfers have, by name, only where one has it
    private static Dictionary<string, string> NotesOf(TransferInfo transfer) => new (string Name, string? Value)[]
    {
        ("title", transfer.GivenTitle),
        ("addedBy", transfer.AddedBy),
        ("byRules", transfer.ByRules ? "true" : null),
        ("folder", transfer.Folder),
        ("move", transfer.Move ? "true" : null),
        ("movedTo", string.Join(',', transfer.MovedTo)),
        ("continuedAs", string.Join(',', transfer.ContinuedAs)),
        ("continuedFrom", transfer.ContinuedFrom),
        ("followUpProblem", transfer.FollowUpProblem),
        ("linkPasswords", transfer.HasLinkPasswords ? "true" : null)
    }.Where(note => !string.IsNullOrEmpty(note.Value)).ToDictionary(note => note.Name, note => note.Value!, StringComparer.Ordinal);

    private static string[] ListOf(string? note) => note?.Split(',') ?? [];

    private static StoredTransfer ToStored(TransferRow row)
    {
        var notes = DataJson.Read<Dictionary<string, string>>(row.Data) ?? [];
        return new(ToTransfer(row) with
        {
            GivenTitle = notes.GetValueOrDefault("title"),
            AddedBy = notes.GetValueOrDefault("addedBy"),
            ByRules = notes.ContainsKey("byRules"),
            Folder = notes.GetValueOrDefault("folder") ?? "",
            Move = notes.ContainsKey("move"),
            MovedTo = ListOf(notes.GetValueOrDefault("movedTo")),
            ContinuedAs = ListOf(notes.GetValueOrDefault("continuedAs")),
            ContinuedFrom = notes.GetValueOrDefault("continuedFrom"),
            FollowUpProblem = notes.GetValueOrDefault("followUpProblem"),
            HasLinkPasswords = notes.ContainsKey("linkPasswords")
        }, row.EngineTransferId);
    }

    private static TransferInfo ToTransfer(TransferRow row) => new()
    {
        Id = row.Id,
        Reference = new Uri(row.Reference, UriKind.RelativeOrAbsolute),
        Destination = new Uri(row.Destination, UriKind.RelativeOrAbsolute),
        Engine = row.Engine,
        Resolver = row.Resolver,
        State = row.State,
        Added = row.Added,
        Completed = row.Completed,
        Progress = DataJson.Read<TransferSnapshot>(row.Progress) ?? TransferSnapshot.Empty,
        Limits = DataJson.Read<TransferLimits>(row.Limits) ?? TransferLimits.None,
        WriteMode = row.WriteMode,
        Settings = new Dictionary<string, string>(DataJson.Read<Dictionary<string, string>>(row.Settings) ?? [], StringComparer.Ordinal),
        Labels = new HashSet<string>(DataJson.Read<List<string>>(row.Labels) ?? [], StringComparer.Ordinal),
        Error = row.Error == null ? null : DataJson.Read<TransferError>(row.Error)
    };
}
