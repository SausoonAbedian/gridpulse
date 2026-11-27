namespace GridPulse.Simulator.Tests;

public class ReadingGeneratorTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Generates_requested_count_cycling_through_meters()
    {
        var generator = new ReadingGenerator(meterCount: 3, seed: 1);

        var readings = generator.Generate(Start, TimeSpan.FromMilliseconds(200), 7);

        Assert.Equal(7, readings.Count);
        Assert.Equal(
            ["meter-0001", "meter-0002", "meter-0003", "meter-0001", "meter-0002", "meter-0003", "meter-0001"],
            readings.Select(r => r.MeterId));
    }

    [Fact]
    public void Timestamps_are_strictly_increasing_whole_microseconds_inside_the_window()
    {
        var window = TimeSpan.FromMilliseconds(200);
        var readings = new ReadingGenerator(10, 1).Generate(Start, window, 2_000);

        for (var i = 1; i < readings.Count; i++)
        {
            Assert.True(readings[i].Timestamp > readings[i - 1].Timestamp);
        }

        Assert.All(readings, r =>
        {
            Assert.InRange(r.Timestamp, Start, Start + window);
            Assert.Equal(0, r.Timestamp.UtcTicks % 10);
        });
    }

    [Fact]
    public void Consecutive_windows_never_repeat_a_meter_timestamp_pair()
    {
        var generator = new ReadingGenerator(meterCount: 5, seed: 1);
        var window = TimeSpan.FromMilliseconds(200);

        var all = Enumerable.Range(0, 50)
            .SelectMany(i => generator.Generate(Start + (window * i), window, 2_000))
            .ToList();

        Assert.Equal(all.Count, all.Select(r => (r.MeterId, r.Timestamp)).Distinct().Count());
    }

    [Fact]
    public void Same_seed_gives_same_readings()
    {
        var a = new ReadingGenerator(10, 99).Generate(Start, TimeSpan.FromSeconds(1), 100);
        var b = new ReadingGenerator(10, 99).Generate(Start, TimeSpan.FromSeconds(1), 100);

        Assert.Equal(a, b);
    }

    [Fact]
    public void Values_stay_in_a_plausible_range()
    {
        var readings = new ReadingGenerator(100, 3).Generate(Start, TimeSpan.FromMinutes(30), 10_000);

        Assert.All(readings, r =>
        {
            Assert.InRange(r.Voltage, 225, 235);
            Assert.InRange(r.Current, 0, 60);
            Assert.InRange(r.Frequency, 49.97, 50.03);
        });
    }

    [Fact]
    public void Zero_count_gives_empty_list()
    {
        Assert.Empty(new ReadingGenerator(1, 1).Generate(Start, TimeSpan.FromSeconds(1), 0));
    }
}
