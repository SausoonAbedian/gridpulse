using GridPulse.Processing.Domain;
using GridPulse.Shared;
using Npgsql;
using NpgsqlTypes;

namespace GridPulse.Processing.Storage;

public sealed record PersistResult(int Inserted, int Duplicates);

public interface IReadingStore
{
    Task<PersistResult> PersistAsync(IReadOnlyList<MeterReading> readings, CancellationToken cancellationToken);
}

/// <summary>
/// Writes raw readings and 1-minute aggregates in one transaction.
///
/// Idempotency: the broker delivers at least once, and HTTP clients retry, so the
/// same reading can arrive twice. Raw rows are inserted with ON CONFLICT DO NOTHING
/// and only the rows that were actually inserted (RETURNING) feed the aggregates.
/// A redelivered batch therefore changes nothing, and aggregates never double count.
/// </summary>
public sealed class ReadingStore(NpgsqlDataSource dataSource) : IReadingStore
{
    private const string InsertReadingsSql = """
        INSERT INTO readings (meter_id, ts, voltage_v, current_a, frequency_hz)
        SELECT * FROM unnest(@meter_ids, @timestamps, @voltages, @currents, @frequencies)
        ON CONFLICT (meter_id, ts) DO NOTHING
        RETURNING meter_id, ts, voltage_v, current_a, frequency_hz
        """;

    // ORDER BY gives every concurrent consumer the same row-lock order, which
    // prevents deadlocks when two batches touch the same (meter, minute) rows.
    private const string UpsertAggregatesSql = """
        INSERT INTO reading_aggregates_1m AS a (
            meter_id, bucket, reading_count,
            voltage_sum, voltage_min, voltage_max,
            current_sum, current_min, current_max,
            frequency_sum, frequency_min, frequency_max)
        SELECT * FROM unnest(
            @meter_ids, @buckets, @counts,
            @voltage_sums, @voltage_mins, @voltage_maxs,
            @current_sums, @current_mins, @current_maxs,
            @frequency_sums, @frequency_mins, @frequency_maxs)
        ORDER BY 1, 2
        ON CONFLICT (meter_id, bucket) DO UPDATE SET
            reading_count = a.reading_count + EXCLUDED.reading_count,
            voltage_sum   = a.voltage_sum + EXCLUDED.voltage_sum,
            voltage_min   = LEAST(a.voltage_min, EXCLUDED.voltage_min),
            voltage_max   = GREATEST(a.voltage_max, EXCLUDED.voltage_max),
            current_sum   = a.current_sum + EXCLUDED.current_sum,
            current_min   = LEAST(a.current_min, EXCLUDED.current_min),
            current_max   = GREATEST(a.current_max, EXCLUDED.current_max),
            frequency_sum = a.frequency_sum + EXCLUDED.frequency_sum,
            frequency_min = LEAST(a.frequency_min, EXCLUDED.frequency_min),
            frequency_max = GREATEST(a.frequency_max, EXCLUDED.frequency_max)
        """;

    public async Task<PersistResult> PersistAsync(IReadOnlyList<MeterReading> readings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(readings);
        if (readings.Count == 0)
        {
            return new PersistResult(0, 0);
        }

        // Parent span for the transaction, so the Npgsql command spans group under it in a trace.
        using var activity = ProcessingTelemetry.ActivitySource.StartActivity("persist readings");
        activity?.SetTag("db.system", "postgresql").SetTag("gridpulse.reading_count", readings.Count);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var inserted = await InsertReadingsAsync(connection, transaction, readings, cancellationToken);
        var aggregates = MinuteAggregator.Aggregate(inserted);
        await UpsertAggregatesAsync(connection, transaction, aggregates, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        activity?.SetTag("gridpulse.readings.inserted", inserted.Count).SetTag("gridpulse.aggregates.upserted", aggregates.Count);
        return new PersistResult(inserted.Count, readings.Count - inserted.Count);
    }

    private static async Task<List<MeterReading>> InsertReadingsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IReadOnlyList<MeterReading> readings,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(InsertReadingsSql, connection, transaction);
        command.Parameters.Add(Array("meter_ids", NpgsqlDbType.Text, readings.Select(r => r.MeterId).ToArray()));
        command.Parameters.Add(Array("timestamps", NpgsqlDbType.TimestampTz, readings.Select(r => r.Timestamp.UtcDateTime).ToArray()));
        command.Parameters.Add(Array("voltages", NpgsqlDbType.Double, readings.Select(r => r.Voltage).ToArray()));
        command.Parameters.Add(Array("currents", NpgsqlDbType.Double, readings.Select(r => r.Current).ToArray()));
        command.Parameters.Add(Array("frequencies", NpgsqlDbType.Double, readings.Select(r => r.Frequency).ToArray()));

        var inserted = new List<MeterReading>(readings.Count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            inserted.Add(new MeterReading(
                reader.GetString(0),
                reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetDouble(2),
                reader.GetDouble(3),
                reader.GetDouble(4)));
        }

        return inserted;
    }

    private static async Task UpsertAggregatesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IReadOnlyList<MinuteAggregate> aggregates,
        CancellationToken cancellationToken)
    {
        if (aggregates.Count == 0)
        {
            return;
        }

        await using var command = new NpgsqlCommand(UpsertAggregatesSql, connection, transaction);
        var p = command.Parameters;
        p.Add(Array("meter_ids", NpgsqlDbType.Text, aggregates.Select(a => a.MeterId).ToArray()));
        p.Add(Array("buckets", NpgsqlDbType.TimestampTz, aggregates.Select(a => a.Bucket.UtcDateTime).ToArray()));
        p.Add(Array("counts", NpgsqlDbType.Integer, aggregates.Select(a => a.Count).ToArray()));
        p.Add(Array("voltage_sums", NpgsqlDbType.Double, aggregates.Select(a => a.VoltageSum).ToArray()));
        p.Add(Array("voltage_mins", NpgsqlDbType.Double, aggregates.Select(a => a.VoltageMin).ToArray()));
        p.Add(Array("voltage_maxs", NpgsqlDbType.Double, aggregates.Select(a => a.VoltageMax).ToArray()));
        p.Add(Array("current_sums", NpgsqlDbType.Double, aggregates.Select(a => a.CurrentSum).ToArray()));
        p.Add(Array("current_mins", NpgsqlDbType.Double, aggregates.Select(a => a.CurrentMin).ToArray()));
        p.Add(Array("current_maxs", NpgsqlDbType.Double, aggregates.Select(a => a.CurrentMax).ToArray()));
        p.Add(Array("frequency_sums", NpgsqlDbType.Double, aggregates.Select(a => a.FrequencySum).ToArray()));
        p.Add(Array("frequency_mins", NpgsqlDbType.Double, aggregates.Select(a => a.FrequencyMin).ToArray()));
        p.Add(Array("frequency_maxs", NpgsqlDbType.Double, aggregates.Select(a => a.FrequencyMax).ToArray()));

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static NpgsqlParameter Array<T>(string name, NpgsqlDbType elementType, T[] values) =>
        new(name, NpgsqlDbType.Array | elementType) { Value = values };
}
