using GridPulse.Processing.Domain;
using GridPulse.Shared;
using Microsoft.Extensions.Options;

namespace GridPulse.Processing.Tests;

public class ReadingValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static ReadingValidator CreateValidator(int parallelThreshold = 2_048) =>
        new(Options.Create(new ValidationOptions { ParallelThreshold = parallelThreshold }));

    private static MeterReading Reading(
        double voltage = 230, double current = 10, double frequency = 50, DateTimeOffset? timestamp = null) =>
        new("meter-0001", timestamp ?? Now.AddSeconds(-1), voltage, current, frequency);

    [Fact]
    public void Plausible_reading_is_valid()
    {
        Assert.Null(CreateValidator().Check(Reading(), Now));
    }

    [Theory]
    [InlineData(double.NaN, 10, 50, RejectionReason.NonFiniteValue)]
    [InlineData(230, double.PositiveInfinity, 50, RejectionReason.NonFiniteValue)]
    [InlineData(-1, 10, 50, RejectionReason.VoltageOutOfRange)]
    [InlineData(500.1, 10, 50, RejectionReason.VoltageOutOfRange)]
    [InlineData(230, 1_000.1, 50, RejectionReason.CurrentOutOfRange)]
    [InlineData(230, -1_000.1, 50, RejectionReason.CurrentOutOfRange)]
    [InlineData(230, 10, 44.9, RejectionReason.FrequencyOutOfRange)]
    [InlineData(230, 10, 65.1, RejectionReason.FrequencyOutOfRange)]
    public void Implausible_values_are_rejected(double voltage, double current, double frequency, RejectionReason expected)
    {
        Assert.Equal(expected, CreateValidator().Check(Reading(voltage, current, frequency), Now));
    }

    [Fact]
    public void Zero_voltage_and_negative_current_are_allowed()
    {
        // Outage (0 V) and export to the grid (negative current) are real conditions.
        Assert.Null(CreateValidator().Check(Reading(voltage: 0, current: -50), Now));
    }

    [Fact]
    public void Timestamp_beyond_clock_skew_is_rejected()
    {
        var reading = Reading(timestamp: Now.AddMinutes(5).AddSeconds(1));
        Assert.Equal(RejectionReason.TimestampInFuture, CreateValidator().Check(reading, Now));
    }

    [Fact]
    public void Timestamp_within_clock_skew_is_accepted()
    {
        Assert.Null(CreateValidator().Check(Reading(timestamp: Now.AddMinutes(4)), Now));
    }

    [Fact]
    public void Timestamp_older_than_max_age_is_rejected()
    {
        var reading = Reading(timestamp: Now.AddDays(-7).AddSeconds(-1));
        Assert.Equal(RejectionReason.TimestampTooOld, CreateValidator().Check(reading, Now));
    }

    [Fact]
    public void Validate_splits_batch_and_counts_reasons()
    {
        var batch = new[]
        {
            Reading(),
            Reading(voltage: 900),
            Reading(frequency: 10),
            Reading(voltage: 901),
            Reading(current: 5),
        };

        var result = CreateValidator().Validate(batch, Now);

        Assert.Equal([batch[0], batch[4]], result.Valid);
        Assert.Equal(3, result.RejectedCount);
        Assert.Equal(2, result.Rejected[RejectionReason.VoltageOutOfRange]);
        Assert.Equal(1, result.Rejected[RejectionReason.FrequencyOutOfRange]);
    }

    [Fact]
    public void Parallel_and_sequential_paths_give_identical_results()
    {
        var random = new Random(7);
        var batch = Enumerable.Range(0, 10_000)
            .Select(i => new MeterReading(
                $"meter-{i % 50}",
                Now.AddMilliseconds(-i),
                random.Next(-50, 600),
                random.Next(-1_200, 1_200),
                random.Next(40, 70)))
            .ToArray();

        var sequential = CreateValidator(parallelThreshold: int.MaxValue).Validate(batch, Now);
        var parallel = CreateValidator(parallelThreshold: 1).Validate(batch, Now);

        Assert.Equal(sequential.Valid, parallel.Valid);
        Assert.Equal(sequential.Rejected, parallel.Rejected);
        Assert.True(sequential.RejectedCount > 0);
        Assert.NotEmpty(sequential.Valid);
    }

    [Fact]
    public void Empty_batch_is_valid_and_empty()
    {
        var result = CreateValidator().Validate([], Now);
        Assert.Empty(result.Valid);
        Assert.Equal(0, result.RejectedCount);
    }
}
