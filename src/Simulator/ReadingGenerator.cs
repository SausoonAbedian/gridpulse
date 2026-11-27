using GridPulse.Shared;

namespace GridPulse.Simulator;

/// <summary>
/// Produces plausible readings for a fixed fleet of meters. Not thread-safe:
/// one generator belongs to one worker loop.
/// </summary>
public sealed class ReadingGenerator
{
    private const double NominalVoltage = 230.0;
    private const double NominalFrequency = 50.0;

    private readonly Meter[] _meters;
    private readonly Random _random;
    private int _next;

    public ReadingGenerator(int meterCount, int seed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(meterCount, 1);
        _random = new Random(seed);
        _meters = Enumerable.Range(1, meterCount)
            .Select(i => new Meter(
                $"meter-{i:D4}",
                BaseLoadAmps: 5 + (_random.NextDouble() * 35),
                Phase: _random.NextDouble() * 2 * Math.PI))
            .ToArray();
    }

    public IReadOnlyList<string> MeterIds => _meters.Select(m => m.Id).ToArray();

    /// <summary>
    /// Spreads <paramref name="count"/> readings evenly over the window
    /// [<paramref name="windowStart"/>, windowStart + <paramref name="window"/>), cycling through
    /// the meters. Timestamps are strictly increasing and rounded to whole
    /// microseconds (PostgreSQL precision), so consecutive non-overlapping
    /// windows never produce two readings with the same (meter, timestamp).
    /// </summary>
    public IReadOnlyList<MeterReading> Generate(DateTimeOffset windowStart, TimeSpan window, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count == 0)
        {
            return [];
        }

        const long ticksPerMicrosecond = TimeSpan.TicksPerMillisecond / 1000;
        var spacing = Math.Max(ticksPerMicrosecond, window.Ticks / count);
        spacing -= spacing % ticksPerMicrosecond;
        var start = windowStart.UtcTicks - (windowStart.UtcTicks % ticksPerMicrosecond);

        var readings = new MeterReading[count];
        for (var k = 0; k < count; k++)
        {
            var meter = _meters[_next];
            _next = (_next + 1) % _meters.Length;

            var timestamp = new DateTimeOffset(start + (k * spacing), TimeSpan.Zero);
            readings[k] = Read(meter, timestamp);
        }

        return readings;
    }

    private MeterReading Read(Meter meter, DateTimeOffset timestamp)
    {
        // A slow daily-ish load cycle per meter, plus noise.
        var cycle = Math.Sin((timestamp.ToUnixTimeMilliseconds() / 600_000.0) + meter.Phase);

        var voltage = NominalVoltage + (3 * cycle) + Noise(0.8);
        var current = Math.Max(0, (meter.BaseLoadAmps * (1 + (0.3 * cycle))) + Noise(0.5));
        var frequency = NominalFrequency + Noise(0.02);

        return new MeterReading(meter.Id, timestamp, Math.Round(voltage, 3), Math.Round(current, 3), Math.Round(frequency, 4));
    }

    private double Noise(double amplitude) => ((_random.NextDouble() * 2) - 1) * amplitude;

    private sealed record Meter(string Id, double BaseLoadAmps, double Phase);
}
