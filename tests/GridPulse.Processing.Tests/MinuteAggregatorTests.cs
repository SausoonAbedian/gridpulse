using GridPulse.Processing.Domain;
using GridPulse.Shared;

namespace GridPulse.Processing.Tests;

public class MinuteAggregatorTests
{
    private static readonly DateTimeOffset Minute = new(2026, 11, 27, 12, 30, 0, TimeSpan.Zero);

    [Fact]
    public void BucketOf_truncates_to_the_utc_minute()
    {
        var local = new DateTimeOffset(2026, 11, 27, 16, 30, 59, 999, TimeSpan.FromHours(4));
        var bucket = MinuteAggregator.BucketOf(local);

        Assert.Equal(Minute, bucket);
        Assert.Equal(TimeSpan.Zero, bucket.Offset);
    }

    [Fact]
    public void Readings_are_grouped_by_meter_and_minute()
    {
        var readings = new[]
        {
            new MeterReading("b", Minute.AddSeconds(1), 230, 10, 50),
            new MeterReading("a", Minute.AddSeconds(2), 231, 11, 50.01),
            new MeterReading("a", Minute.AddSeconds(59), 229, 9, 49.99),
            new MeterReading("a", Minute.AddMinutes(1), 232, 12, 50),
        };

        var result = MinuteAggregator.Aggregate(readings);

        Assert.Collection(
            result,
            first =>
            {
                Assert.Equal(("a", Minute, 2), (first.MeterId, first.Bucket, first.Count));
                Assert.Equal(460, first.VoltageSum, 9);
                Assert.Equal(229, first.VoltageMin);
                Assert.Equal(231, first.VoltageMax);
                Assert.Equal(230, first.VoltageAvg, 9);
                Assert.Equal(10, first.CurrentAvg, 9);
                Assert.Equal(49.99, first.FrequencyMin);
                Assert.Equal(50.01, first.FrequencyMax);
            },
            second => Assert.Equal(("a", Minute.AddMinutes(1), 1), (second.MeterId, second.Bucket, second.Count)),
            third => Assert.Equal(("b", Minute, 1), (third.MeterId, third.Bucket, third.Count)));
    }

    [Fact]
    public void Output_is_sorted_ordinally_by_meter_then_bucket()
    {
        // Ordinal: uppercase sorts before lowercase. A culture-aware sort would differ,
        // and the order must match across every consumer to avoid lock-order deadlocks.
        var readings = new[]
        {
            new MeterReading("b", Minute.AddMinutes(1), 230, 1, 50),
            new MeterReading("b", Minute, 230, 1, 50),
            new MeterReading("B", Minute, 230, 1, 50),
            new MeterReading("a", Minute, 230, 1, 50),
        };

        var keys = MinuteAggregator.Aggregate(readings).Select(a => (a.MeterId, a.Bucket)).ToArray();

        Assert.Equal([("B", Minute), ("a", Minute), ("b", Minute), ("b", Minute.AddMinutes(1))], keys);
    }

    [Fact]
    public void Merging_partial_aggregates_equals_aggregating_everything_at_once()
    {
        var random = new Random(11);
        var readings = Enumerable.Range(0, 1_000)
            .Select(i => new MeterReading(
                "m1",
                Minute.AddMilliseconds(i * 10),
                220 + (random.NextDouble() * 20),
                random.NextDouble() * 40,
                49.9 + (random.NextDouble() * 0.2)))
            .ToArray();

        var whole = Assert.Single(MinuteAggregator.Aggregate(readings));
        var left = Assert.Single(MinuteAggregator.Aggregate(readings[..400]));
        var right = Assert.Single(MinuteAggregator.Aggregate(readings[400..]));
        var merged = left.Merge(right);

        Assert.Equal(whole.Count, merged.Count);
        Assert.Equal(whole.VoltageSum, merged.VoltageSum, 6);
        Assert.Equal(whole.VoltageMin, merged.VoltageMin);
        Assert.Equal(whole.VoltageMax, merged.VoltageMax);
        Assert.Equal(whole.CurrentSum, merged.CurrentSum, 6);
        Assert.Equal(whole.FrequencyMin, merged.FrequencyMin);
        Assert.Equal(whole.FrequencyMax, merged.FrequencyMax);
    }

    [Fact]
    public void Merging_different_keys_throws()
    {
        var a = Assert.Single(MinuteAggregator.Aggregate([new MeterReading("a", Minute, 230, 1, 50)]));
        var b = Assert.Single(MinuteAggregator.Aggregate([new MeterReading("b", Minute, 230, 1, 50)]));

        Assert.Throws<ArgumentException>(() => a.Merge(b));
    }

    [Fact]
    public void No_readings_gives_no_aggregates()
    {
        Assert.Empty(MinuteAggregator.Aggregate([]));
    }
}
