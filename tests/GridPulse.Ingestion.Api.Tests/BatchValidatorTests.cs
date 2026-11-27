using GridPulse.Shared;

namespace GridPulse.Ingestion.Api.Tests;

public class BatchValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static MeterReading Valid(string meterId = "meter-0001") => new(meterId, Now, 230, 10, 50);

    [Fact]
    public void Valid_batch_has_no_errors()
    {
        Assert.Empty(BatchValidator.Validate([Valid(), Valid("meter-0002")], maxBatchSize: 10));
    }

    [Fact]
    public void Null_or_empty_batch_is_rejected()
    {
        Assert.Contains("readings", BatchValidator.Validate(null, 10).Keys);
        Assert.Contains("readings", BatchValidator.Validate([], 10).Keys);
    }

    [Fact]
    public void Batch_over_the_limit_is_rejected()
    {
        var errors = BatchValidator.Validate(Enumerable.Repeat<MeterReading?>(Valid(), 11).ToArray(), maxBatchSize: 10);
        Assert.Contains("at most 10", Assert.Single(errors["readings"]), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(InvalidReadings))]
    public void Invalid_reading_is_reported_by_index(MeterReading reading)
    {
        var errors = BatchValidator.Validate([Valid(), reading], 10);
        Assert.Equal("readings[1]", Assert.Single(errors).Key);
    }

    [Fact]
    public void Null_item_is_reported_by_index()
    {
        var errors = BatchValidator.Validate([Valid(), null], 10);
        Assert.Equal("readings[1]", Assert.Single(errors).Key);
    }

    public static TheoryData<MeterReading> InvalidReadings() => new()
    {
        Valid() with { MeterId = "" },
        Valid() with { MeterId = "   " },
        Valid() with { MeterId = new string('x', BatchValidator.MaxMeterIdLength + 1) },
        Valid() with { Timestamp = default },
        Valid() with { Voltage = double.NaN },
        Valid() with { Frequency = double.NegativeInfinity },
    };

    [Fact]
    public void Error_list_is_capped()
    {
        var batch = Enumerable.Repeat<MeterReading?>(null, 100).ToArray();
        Assert.Equal(BatchValidator.MaxReportedErrors, BatchValidator.Validate(batch, 1_000).Count);
    }
}
