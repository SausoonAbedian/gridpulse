using GridPulse.Shared;

namespace GridPulse.Processing.Domain;

/// <summary>
/// Per-meter, per-minute summary. Stores sums rather than averages so partial
/// aggregates from different batches can be merged exactly (the database does
/// the same merge in its upsert).
/// </summary>
public sealed record MinuteAggregate(
    string MeterId,
    DateTimeOffset Bucket,
    int Count,
    double VoltageSum,
    double VoltageMin,
    double VoltageMax,
    double CurrentSum,
    double CurrentMin,
    double CurrentMax,
    double FrequencySum,
    double FrequencyMin,
    double FrequencyMax)
{
    public double VoltageAvg => VoltageSum / Count;
    public double CurrentAvg => CurrentSum / Count;
    public double FrequencyAvg => FrequencySum / Count;

    public MinuteAggregate Merge(MinuteAggregate other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other.MeterId != MeterId || other.Bucket != Bucket)
        {
            throw new ArgumentException("Can only merge aggregates for the same meter and minute.", nameof(other));
        }

        return new MinuteAggregate(
            MeterId,
            Bucket,
            Count + other.Count,
            VoltageSum + other.VoltageSum,
            Math.Min(VoltageMin, other.VoltageMin),
            Math.Max(VoltageMax, other.VoltageMax),
            CurrentSum + other.CurrentSum,
            Math.Min(CurrentMin, other.CurrentMin),
            Math.Max(CurrentMax, other.CurrentMax),
            FrequencySum + other.FrequencySum,
            Math.Min(FrequencyMin, other.FrequencyMin),
            Math.Max(FrequencyMax, other.FrequencyMax));
    }
}

public static class MinuteAggregator
{
    /// <summary>Start of the UTC minute that contains <paramref name="timestamp"/>.</summary>
    public static DateTimeOffset BucketOf(DateTimeOffset timestamp)
    {
        var ticks = timestamp.UtcTicks;
        return new DateTimeOffset(ticks - (ticks % TimeSpan.TicksPerMinute), TimeSpan.Zero);
    }

    /// <summary>
    /// Groups readings by (meter, minute). The result is sorted by meter id
    /// (ordinal) then bucket, so concurrent writers touch rows in the same order.
    /// </summary>
    public static IReadOnlyList<MinuteAggregate> Aggregate(IEnumerable<MeterReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);

        var groups = new Dictionary<(string MeterId, DateTimeOffset Bucket), MinuteAggregate>();
        foreach (var r in readings)
        {
            var key = (r.MeterId, BucketOf(r.Timestamp));
            var single = new MinuteAggregate(
                key.MeterId, key.Item2, 1,
                r.Voltage, r.Voltage, r.Voltage,
                r.Current, r.Current, r.Current,
                r.Frequency, r.Frequency, r.Frequency);

            groups[key] = groups.TryGetValue(key, out var existing) ? existing.Merge(single) : single;
        }

        return groups.Values
            .OrderBy(a => a.MeterId, StringComparer.Ordinal)
            .ThenBy(a => a.Bucket)
            .ToList();
    }
}
