using GridPulse.Shared;

namespace GridPulse.Ingestion.Api;

/// <summary>
/// Structural checks on an incoming batch. Physical plausibility (voltage range,
/// clock skew) is the processing service's job; the API only rejects requests
/// that are malformed, so a bad client gets a 400 instead of silent data loss.
/// </summary>
public static class BatchValidator
{
    public const int MaxMeterIdLength = 64;

    /// <summary>Stops a huge malformed batch from producing a huge error response.</summary>
    public const int MaxReportedErrors = 20;

    public static Dictionary<string, string[]> Validate(IReadOnlyList<MeterReading?>? readings, int maxBatchSize)
    {
        var errors = new Dictionary<string, string[]>();

        if (readings is null || readings.Count == 0)
        {
            errors["readings"] = ["At least one reading is required."];
            return errors;
        }

        if (readings.Count > maxBatchSize)
        {
            errors["readings"] = [$"A batch may hold at most {maxBatchSize} readings; got {readings.Count}."];
            return errors;
        }

        for (var i = 0; i < readings.Count && errors.Count < MaxReportedErrors; i++)
        {
            var problem = Check(readings[i]);
            if (problem is not null)
            {
                errors[$"readings[{i}]"] = [problem];
            }
        }

        return errors;
    }

    private static string? Check(MeterReading? reading)
    {
        if (reading is null)
        {
            return "Reading must not be null.";
        }

        if (string.IsNullOrWhiteSpace(reading.MeterId))
        {
            return "meterId is required.";
        }

        if (reading.MeterId.Length > MaxMeterIdLength)
        {
            return $"meterId must be at most {MaxMeterIdLength} characters.";
        }

        if (reading.Timestamp == default)
        {
            return "timestamp is required.";
        }

        if (!double.IsFinite(reading.Voltage) || !double.IsFinite(reading.Current) || !double.IsFinite(reading.Frequency))
        {
            return "voltage, current and frequency must be finite numbers.";
        }

        return null;
    }
}
