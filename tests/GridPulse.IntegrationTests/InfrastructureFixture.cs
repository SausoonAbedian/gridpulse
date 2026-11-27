using GridPulse.IntegrationTests;
using GridPulse.Processing.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

[assembly: AssemblyFixture(typeof(InfrastructureFixture))]

namespace GridPulse.IntegrationTests;

/// <summary>
/// One TimescaleDB and one RabbitMQ container for the whole test run, with the
/// real EF Core migrations applied. Tests isolate themselves by using unique meter ids.
/// </summary>
public sealed class InfrastructureFixture : IAsyncLifetime
{
    // Same images as deploy/compose/docker-compose.yml.
    private const string PostgresImage = "timescale/timescaledb:2.17.2-pg16";
    private const string RabbitMqImage = "rabbitmq:4.0-management-alpine";

    public const string User = "gridpulse";
    public const string Password = "gridpulse";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder(PostgresImage)
        .WithDatabase("gridpulse")
        .WithUsername(User)
        .WithPassword(Password)
        .Build();

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder(RabbitMqImage)
        .WithUsername(User)
        .WithPassword(Password)
        .Build();

    private NpgsqlDataSource? _dataSource;

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public string RabbitMqHost => _rabbitMq.Hostname;

    public ushort RabbitMqPort => _rabbitMq.GetMappedPublicPort(5672);

    public NpgsqlDataSource DataSource => _dataSource ?? throw new InvalidOperationException("Fixture not initialized.");

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _rabbitMq.StartAsync());

        var options = new DbContextOptionsBuilder<GridPulseDbContext>().UseNpgsql(PostgresConnectionString).Options;
        await using (var db = new GridPulseDbContext(options))
        {
            await db.Database.MigrateAsync();
        }

        _dataSource = NpgsqlDataSource.Create(PostgresConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
        }

        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _rabbitMq.DisposeAsync().AsTask());
    }

    public async Task<long> CountReadingsAsync(string meterIdPrefix)
    {
        await using var command = DataSource.CreateCommand("SELECT count(*) FROM readings WHERE meter_id LIKE @p || '%'");
        command.Parameters.AddWithValue("p", meterIdPrefix);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    public async Task<IReadOnlyList<AggregateRow>> GetAggregatesAsync(string meterIdPrefix)
    {
        await using var command = DataSource.CreateCommand("""
            SELECT meter_id, bucket, reading_count, voltage_sum, voltage_min, voltage_max
            FROM reading_aggregates_1m
            WHERE meter_id LIKE @p || '%'
            ORDER BY meter_id, bucket
            """);
        command.Parameters.AddWithValue("p", meterIdPrefix);

        var rows = new List<AggregateRow>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(new AggregateRow(
                reader.GetString(0),
                reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetInt32(2),
                reader.GetDouble(3),
                reader.GetDouble(4),
                reader.GetDouble(5)));
        }

        return rows;
    }
}

public sealed record AggregateRow(
    string MeterId, DateTimeOffset Bucket, int Count, double VoltageSum, double VoltageMin, double VoltageMax);

public static class TestData
{
    /// <summary>A prefix no other test uses, so tests can share one database.</summary>
    public static string UniquePrefix() => $"t{Guid.NewGuid():N}"[..13] + "-";

    /// <summary>Current time rounded down to the microsecond, PostgreSQL's precision.</summary>
    public static DateTimeOffset NowMicros()
    {
        var ticks = DateTimeOffset.UtcNow.UtcTicks;
        return new DateTimeOffset(ticks - (ticks % 10), TimeSpan.Zero);
    }

    /// <summary>Start of the current UTC minute, so a test's readings land in one bucket.</summary>
    public static DateTimeOffset CurrentMinute()
    {
        var ticks = DateTimeOffset.UtcNow.UtcTicks;
        return new DateTimeOffset(ticks - (ticks % TimeSpan.TicksPerMinute), TimeSpan.Zero);
    }

    public static async Task EventuallyAsync(Func<Task<bool>> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"Condition not met within {timeout ?? TimeSpan.FromSeconds(20)}.");
    }
}
