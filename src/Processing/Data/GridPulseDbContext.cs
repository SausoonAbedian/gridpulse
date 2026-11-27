using Microsoft.EntityFrameworkCore;

namespace GridPulse.Processing.Data;

/// <summary>
/// EF Core owns the schema (migrations) and later the read side. The hot write
/// path goes through <see cref="Storage.ReadingStore"/> with set-based SQL,
/// because EF change tracking is the wrong tool for thousands of rows a second.
/// </summary>
public sealed class GridPulseDbContext(DbContextOptions<GridPulseDbContext> options) : DbContext(options)
{
    public DbSet<ReadingRow> Readings => Set<ReadingRow>();
    public DbSet<MinuteAggregateRow> MinuteAggregates => Set<MinuteAggregateRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ReadingRow>(e =>
        {
            e.ToTable(Schema.ReadingsTable);
            // TimescaleDB requires the time column in every unique index of a hypertable.
            e.HasKey(r => new { r.MeterId, r.Timestamp });
            e.Property(r => r.MeterId).HasColumnName("meter_id").HasMaxLength(64);
            e.Property(r => r.Timestamp).HasColumnName("ts");
            e.Property(r => r.Voltage).HasColumnName("voltage_v");
            e.Property(r => r.Current).HasColumnName("current_a");
            e.Property(r => r.Frequency).HasColumnName("frequency_hz");
        });

        modelBuilder.Entity<MinuteAggregateRow>(e =>
        {
            e.ToTable(Schema.AggregatesTable);
            e.HasKey(a => new { a.MeterId, a.Bucket });
            e.HasIndex(a => a.Bucket);
            e.Property(a => a.MeterId).HasColumnName("meter_id").HasMaxLength(64);
            e.Property(a => a.Bucket).HasColumnName("bucket");
            e.Property(a => a.Count).HasColumnName("reading_count");
            e.Property(a => a.VoltageSum).HasColumnName("voltage_sum");
            e.Property(a => a.VoltageMin).HasColumnName("voltage_min");
            e.Property(a => a.VoltageMax).HasColumnName("voltage_max");
            e.Property(a => a.CurrentSum).HasColumnName("current_sum");
            e.Property(a => a.CurrentMin).HasColumnName("current_min");
            e.Property(a => a.CurrentMax).HasColumnName("current_max");
            e.Property(a => a.FrequencySum).HasColumnName("frequency_sum");
            e.Property(a => a.FrequencyMin).HasColumnName("frequency_min");
            e.Property(a => a.FrequencyMax).HasColumnName("frequency_max");
        });
    }
}

public static class Schema
{
    public const string ReadingsTable = "readings";
    public const string AggregatesTable = "reading_aggregates_1m";
}

public sealed class ReadingRow
{
    public required string MeterId { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public double Voltage { get; set; }
    public double Current { get; set; }
    public double Frequency { get; set; }
}

public sealed class MinuteAggregateRow
{
    public required string MeterId { get; set; }
    public DateTimeOffset Bucket { get; set; }
    public int Count { get; set; }
    public double VoltageSum { get; set; }
    public double VoltageMin { get; set; }
    public double VoltageMax { get; set; }
    public double CurrentSum { get; set; }
    public double CurrentMin { get; set; }
    public double CurrentMax { get; set; }
    public double FrequencySum { get; set; }
    public double FrequencyMin { get; set; }
    public double FrequencyMax { get; set; }
}
