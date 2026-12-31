using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Naqel.Manager;

namespace Naqel.Data;

/// <summary>
/// The app's database, a SQLite file: the transfer store, settings, secrets and storage locations. Each call uses a
/// context of its own, so the stores can be used from several threads at once; writes take turns.
/// </summary>
public sealed class NaqelDatabase : IAsyncDisposable
{
    /// <summary>The database's name in the data folder.</summary>
    public const string FileName = "naqel.db";

    private readonly string _connectionString;
    private readonly DbContextOptions<NaqelDbContext> _options;
    private readonly SemaphoreSlim _writes = new(1, 1);

    private NaqelDatabase(string connectionString, ISecretProtector protector)
    {
        _connectionString = connectionString;
        _options = new DbContextOptionsBuilder<NaqelDbContext>().UseSqlite(connectionString).Options;
        Protector = protector;
        Transfers = new SqliteTransferStore(this);
        Settings = new SqliteSettingsStore(this);
        Secrets = new SqliteSecretStore(this);
        PluginEntries = new SqlitePluginEntryStore(this);
    }

    /// <summary>The transfers and the engines' state for them.</summary>
    public ITransferStore Transfers { get; }

    /// <summary>Settings by scope; secret ones are kept encrypted.</summary>
    public ISettingsStore Settings { get; }

    /// <summary>
    /// The entries of the plugins' lists, their secret values encrypted.
    /// </summary>
    public IPluginEntryStore PluginEntries { get; }

    /// <summary>Secrets by scope, such as account tokens, kept encrypted.</summary>
    public ISecretStore Secrets { get; }

    internal ISecretProtector Protector { get; }

    /// <summary>
    /// Opens the database at <paramref name="path"/>, creating it when it isn't there, and brings its tables up to
    /// this version.
    /// </summary>
    /// <param name="path">The database file</param>
    /// <param name="protector">Encrypts the secrets</param>
    /// <param name="cancellationToken">Stops opening</param>
    public static async Task<NaqelDatabase> OpenAsync(string path, ISecretProtector protector, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(protector);
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var connectionString = new SqliteConnectionStringBuilder { DataSource = full, Pooling = true }.ToString();
        var database = new NaqelDatabase(connectionString, protector);
        await using (var context = database.Context())
        {
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            // Readers don't wait for a writer, such as the UI listing transfers while a checkpoint is saved
            await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
        }
        return database;
    }

    /// <summary>
    /// The storage locations kept, in the order they were added.
    /// </summary>
    public async Task<IReadOnlyList<StoredLocation>> LoadLocationsAsync(CancellationToken cancellationToken = default)
    {
        await using var context = Context();
        var rows = await context.Locations.AsNoTracking().OrderBy(row => row.Position).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(row => new StoredLocation(row.Name, row.Kind)
        {
            Title = row.Title,
            MaxActiveTransfers = row.MaxActiveTransfers,
            Settings = DataJson.Read<Dictionary<string, string>>(row.Settings) ?? [],
            Secrets = (row.Secrets is { } secrets ? DataJson.Read<Dictionary<string, string>>(TryUnprotect(secrets) ?? "{}") : null) ?? []
        })];
    }

    /// <summary>
    /// Keeps a storage location, replacing the one with the same name.
    /// </summary>
    public Task SaveLocationAsync(StoredLocation location, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);
        return WriteAsync(async context =>
        {
            var row = await context.Locations.FirstOrDefaultAsync(row => row.Name == location.Name, cancellationToken).ConfigureAwait(false);
            if (row == null)
            {
                row = new LocationRow { Name = location.Name };
                context.Locations.Add(row);
            }
            row.Title = location.Title;
            row.Kind = location.Kind;
            row.MaxActiveTransfers = location.MaxActiveTransfers;
            row.Settings = DataJson.Write(location.Settings);
            row.Secrets = location.Secrets.Count == 0 ? null : Protector.Protect(DataJson.Write(location.Secrets));
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>
    /// Forgets a storage location.
    /// </summary>
    /// <returns>Whether it was kept</returns>
    public async Task<bool> DeleteLocationAsync(string name, CancellationToken cancellationToken = default)
    {
        var deleted = 0;
        await WriteAsync(async context =>
            deleted = await context.Locations.Where(row => row.Name == name).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        return deleted > 0;
    }

    /// <summary>
    /// Closes the database's connections, so its file can be moved or deleted.
    /// </summary>
    public ValueTask DisposeAsync()
    {
        using (var connection = new SqliteConnection(_connectionString))
        {
            SqliteConnection.ClearPool(connection);
        }
        _writes.Dispose();
        return ValueTask.CompletedTask;
    }

    internal NaqelDbContext Context() => new(_options);

    // SQLite has one writer at a time; taking turns here saves waiting on its lock
    internal async Task WriteAsync(Func<NaqelDbContext, Task> write, CancellationToken cancellationToken)
    {
        await _writes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var context = Context();
            await write(context).ConfigureAwait(false);
        }
        finally
        {
            _writes.Release();
        }
    }

    // A secret that can't be decrypted, such as after its key was lost, is as good as gone
    internal string? TryUnprotect(string value)
    {
        try
        {
            return Protector.Unprotect(value);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}

internal static class DataJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T? Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}
