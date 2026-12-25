using Microsoft.EntityFrameworkCore;
using Naqel.Manager;
using Naqel.Plugins;

namespace Naqel.Data;

internal sealed class SqliteJobStore(NaqelDatabase database) : IJobStore
{
    public async Task<IReadOnlyList<StoredJob>> LoadAsync(CancellationToken cancellationToken)
    {
        await using var context = database.Context();
        var rows = await context.Jobs.AsNoTracking().OrderBy(row => row.Position).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(ToStored)];
    }

    // Saving the context's changes is one transaction
    public Task AddAsync(IReadOnlyCollection<StoredJob> jobs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        return database.WriteAsync(async context =>
        {
            foreach (var job in jobs)
            {
                var row = new JobRow { Id = job.Job.Id };
                Fill(row, job);
                context.Jobs.Add(row);
            }
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task SaveAsync(IReadOnlyCollection<StoredJob> jobs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var ids = jobs.Select(job => job.Job.Id).ToList();
        return database.WriteAsync(async context =>
        {
            var rows = await context.Jobs.Where(row => ids.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken).ConfigureAwait(false);
            foreach (var job in jobs)
            {
                if (!rows.TryGetValue(job.Job.Id, out var row))
                {
                    row = new JobRow { Id = job.Job.Id };
                    context.Jobs.Add(row);
                }
                Fill(row, job);
            }
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    private static void Fill(JobRow row, StoredJob job)
    {
        var info = job.Job;
        row.Reference = info.Reference.OriginalString;
        row.Destination = info.Destination.OriginalString;
        row.Engine = info.Engine;
        row.Resolver = info.Resolver;
        row.EngineJobId = job.EngineJobId;
        row.State = info.State;
        row.Added = info.Added;
        row.Completed = info.Completed;
        row.Progress = DataJson.Write(info.Progress);
        row.Limits = DataJson.Write(info.Limits);
        row.WriteMode = info.WriteMode;
        row.Settings = DataJson.Write(info.Settings);
        row.Labels = DataJson.Write(info.Labels.Order(StringComparer.Ordinal).ToList());
        row.Data = DataJson.Write(info.Data);
        row.Error = info.Error == null ? null : DataJson.Write(info.Error);
    }

    public Task DeleteAsync(IReadOnlyCollection<string> jobIds, CancellationToken cancellationToken) => database.WriteAsync(async context =>
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await context.Jobs.Where(row => jobIds.Contains(row.Id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await context.EngineState.Where(row => jobIds.Contains(row.JobId)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    public Task ClearEngineStateAsync(string jobId, CancellationToken cancellationToken) => database.WriteAsync(context =>
        context.EngineState.Where(row => row.JobId == jobId).ExecuteDeleteAsync(cancellationToken), cancellationToken);

    public async Task<string?> GetEngineStateAsync(string jobId, string key, CancellationToken cancellationToken)
    {
        await using var context = database.Context();
        return await context.EngineState.AsNoTracking()
            .Where(row => row.JobId == jobId && row.Key == key)
            .Select(row => row.Value)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task SetEngineStateAsync(string jobId, string key, string? value, CancellationToken cancellationToken) => database.WriteAsync(async context =>
    {
        var row = await context.EngineState.FirstOrDefaultAsync(row => row.JobId == jobId && row.Key == key, cancellationToken).ConfigureAwait(false);
        if (value == null)
        {
            if (row != null)
            {
                context.EngineState.Remove(row);
            }
        }
        else if (row == null)
        {
            context.EngineState.Add(new EngineStateRow { JobId = jobId, Key = key, Value = value });
        }
        else
        {
            row.Value = value;
        }
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    private static StoredJob ToStored(JobRow row) => new(new JobInfo
    {
        Id = row.Id,
        Reference = new Uri(row.Reference, UriKind.RelativeOrAbsolute),
        Destination = new Uri(row.Destination, UriKind.RelativeOrAbsolute),
        Engine = row.Engine,
        Resolver = row.Resolver,
        State = row.State,
        Added = row.Added,
        Completed = row.Completed,
        Progress = DataJson.Read<JobSnapshot>(row.Progress) ?? JobSnapshot.Empty,
        Limits = DataJson.Read<JobLimits>(row.Limits) ?? JobLimits.None,
        WriteMode = row.WriteMode,
        Settings = new Dictionary<string, string>(DataJson.Read<Dictionary<string, string>>(row.Settings) ?? [], StringComparer.Ordinal),
        Labels = new HashSet<string>(DataJson.Read<List<string>>(row.Labels) ?? [], StringComparer.Ordinal),
        Data = new Dictionary<string, string>(DataJson.Read<Dictionary<string, string>>(row.Data) ?? [], StringComparer.Ordinal),
        Error = row.Error == null ? null : DataJson.Read<JobError>(row.Error)
    }, row.EngineJobId);
}
