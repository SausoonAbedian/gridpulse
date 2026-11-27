using GridPulse.Processing.Storage;
using GridPulse.Shared;

namespace GridPulse.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class ReadingStoreTests(InfrastructureFixture infra)
{
    private readonly ReadingStore _store = new(infra.DataSource);

    private static MeterReading Reading(string meterId, DateTimeOffset ts, double voltage = 230) =>
        new(meterId, ts, voltage, 10, 50);

    [Fact]
    public async Task Persist_writes_raw_rows_and_minute_aggregates()
    {
        var prefix = TestData.UniquePrefix();
        var minute = TestData.CurrentMinute();
        var batch = new[]
        {
            Reading(prefix + "a", minute.AddSeconds(1), 229),
            Reading(prefix + "a", minute.AddSeconds(2), 231),
            Reading(prefix + "b", minute.AddSeconds(3), 230),
        };

        var result = await _store.PersistAsync(batch, TestContext.Current.CancellationToken);

        Assert.Equal(new PersistResult(3, 0), result);
        Assert.Equal(3, await infra.CountReadingsAsync(prefix));
        var aggregates = await infra.GetAggregatesAsync(prefix);
        Assert.Collection(
            aggregates,
            a => Assert.Equal((prefix + "a", minute, 2, 460.0, 229.0, 231.0), (a.MeterId, a.Bucket, a.Count, a.VoltageSum, a.VoltageMin, a.VoltageMax)),
            b => Assert.Equal((prefix + "b", minute, 1), (b.MeterId, b.Bucket, b.Count)));
    }

    [Fact]
    public async Task Persisting_the_same_batch_twice_changes_nothing()
    {
        var prefix = TestData.UniquePrefix();
        var minute = TestData.CurrentMinute();
        var batch = Enumerable.Range(0, 50).Select(i => Reading(prefix + "m", minute.AddMilliseconds(i))).ToArray();

        await _store.PersistAsync(batch, TestContext.Current.CancellationToken);
        var second = await _store.PersistAsync(batch, TestContext.Current.CancellationToken);

        Assert.Equal(new PersistResult(0, 50), second);
        Assert.Equal(50, await infra.CountReadingsAsync(prefix));
        Assert.Equal(50, Assert.Single(await infra.GetAggregatesAsync(prefix)).Count);
    }

    [Fact]
    public async Task Partially_duplicate_batch_only_adds_the_new_readings_to_aggregates()
    {
        var prefix = TestData.UniquePrefix();
        var minute = TestData.CurrentMinute();
        var first = new[] { Reading(prefix + "m", minute.AddSeconds(1), 220) };
        var second = new[] { first[0], Reading(prefix + "m", minute.AddSeconds(2), 240) };

        await _store.PersistAsync(first, TestContext.Current.CancellationToken);
        var result = await _store.PersistAsync(second, TestContext.Current.CancellationToken);

        Assert.Equal(new PersistResult(1, 1), result);
        var aggregate = Assert.Single(await infra.GetAggregatesAsync(prefix));
        Assert.Equal((2, 460.0, 220.0, 240.0), (aggregate.Count, aggregate.VoltageSum, aggregate.VoltageMin, aggregate.VoltageMax));
    }

    [Fact]
    public async Task Concurrent_batches_on_the_same_meters_and_minute_do_not_deadlock_or_lose_counts()
    {
        var prefix = TestData.UniquePrefix();
        var minute = TestData.CurrentMinute();
        var meters = Enumerable.Range(0, 20).Select(i => $"{prefix}{i:D2}").ToArray();
        const int batches = 16;
        const int perMeter = 25;

        // Each batch covers every meter, in a shuffled order, with timestamps no other batch uses.
        var work = Enumerable.Range(0, batches).Select(b =>
        {
            var readings = meters
                .SelectMany(m => Enumerable.Range(0, perMeter).Select(k => Reading(m, minute.AddMilliseconds((b * perMeter) + k))))
                .OrderBy(_ => Random.Shared.Next())
                .ToArray();
            return Task.Run(() => _store.PersistAsync(readings, TestContext.Current.CancellationToken));
        });

        var results = await Task.WhenAll(work);

        Assert.All(results, r => Assert.Equal(meters.Length * perMeter, r.Inserted));
        var aggregates = await infra.GetAggregatesAsync(prefix);
        Assert.Equal(meters.Length, aggregates.Count);
        Assert.All(aggregates, a => Assert.Equal(batches * perMeter, a.Count));
    }

    [Fact]
    public async Task Readings_table_is_a_timescale_hypertable()
    {
        await using var command = infra.DataSource.CreateCommand(
            "SELECT count(*) FROM timescaledb_information.hypertables WHERE hypertable_name = 'readings'");
        Assert.Equal(1L, await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
    }
}
