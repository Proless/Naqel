using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Naqel.Data;

internal sealed class NaqelDbContext(DbContextOptions<NaqelDbContext> options) : DbContext(options)
{
    public DbSet<TransferRow> Transfers => Set<TransferRow>();

    public DbSet<EngineStateRow> EngineState => Set<EngineStateRow>();

    public DbSet<SettingRow> Settings => Set<SettingRow>();

    public DbSet<SecretRow> Secrets => Set<SecretRow>();

    public DbSet<LocationRow> Locations => Set<LocationRow>();

    public DbSet<PluginEntryRow> PluginEntries => Set<PluginEntryRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TransferRow>(transfer =>
        {
            transfer.ToTable("Transfers");
            transfer.HasKey(row => row.Position);
            transfer.HasIndex(row => row.Id).IsUnique();
            transfer.Property(row => row.State).HasConversion<string>();
            transfer.Property(row => row.WriteMode).HasConversion<string>();
        });
        modelBuilder.Entity<EngineStateRow>(state =>
        {
            state.ToTable("EngineState");
            state.HasKey(row => new { row.TransferId, row.Key });
        });
        modelBuilder.Entity<SettingRow>(setting =>
        {
            setting.ToTable("Settings");
            setting.HasKey(row => new { row.Scope, row.Key });
        });
        modelBuilder.Entity<SecretRow>(secret =>
        {
            secret.ToTable("Secrets");
            secret.HasKey(row => new { row.Scope, row.Key });
        });
        modelBuilder.Entity<LocationRow>(location =>
        {
            location.ToTable("Locations");
            location.HasKey(row => row.Position);
            location.HasIndex(row => row.Name).IsUnique();
        });
        modelBuilder.Entity<PluginEntryRow>(entry =>
        {
            entry.ToTable("PluginEntries");
            entry.HasKey(row => row.Position);
            entry.HasIndex(row => new { row.PluginId, row.Id }).IsUnique();
        });
    }
}

// For dotnet ef, which writes the migrations; the app never uses it
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<NaqelDbContext>
{
    public NaqelDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<NaqelDbContext>().UseSqlite("Data Source=design.db").Options);
}
