using GridPulse.Shared;
using Microsoft.Extensions.Options;

namespace GridPulse.Processing.Domain;

public enum RejectionReason
{
    NonFiniteValue,
    VoltageOutOfRange,
    CurrentOutOfRange,
    FrequencyOutOfRange,
    TimestampInFuture,
    TimestampTooOld,
}

public sealed record BatchValidationResult(
    IReadOnlyList<MeterReading> Valid,
    IReadOnlyDictionary<RejectionReason, int> Rejected)
{
    public int RejectedCount => Rejected.Values.Sum();
}

/// <summary>
/// Physical plausibility checks. Large batches are checked in parallel; the
/// output keeps the input order either way, so results do not depend on
/// thread scheduling.
/// </summary>
public sealed class ReadingValidator(IOptions<ValidationOptions> options)
{
    private readonly ValidationOptions _options = options.Value;

    public BatchValidationResult Validate(IReadOnlyList<MeterReading> readings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(readings);

        var verdicts = new RejectionReason?[readings.Count];
        if (readings.Count >= _options.ParallelThreshold)
        {
            Parallel.For(0, readings.Count, i => verdicts[i] = Check(readings[i], now));
        }
        else
        {
            for (var i = 0; i < readings.Count; i++)
            {
                verdicts[i] = Check(readings[i], now);
            }
        }

        var valid = new List<MeterReading>(readings.Count);
        var rejected = new Dictionary<RejectionReason, int>();
        for (var i = 0; i < readings.Count; i++)
        {
            if (verdicts[i] is { } reason)
            {
                rejected[reason] = rejected.GetValueOrDefault(reason) + 1;
            }
            else
            {
                valid.Add(readings[i]);
            }
        }

        return new BatchValidationResult(valid, rejected);
    }

    public RejectionReason? Check(MeterReading reading, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reading);

        if (!double.IsFinite(reading.Voltage) || !double.IsFinite(reading.Current) || !double.IsFinite(reading.Frequency))
        {
            return RejectionReason.NonFiniteValue;
        }

        if (reading.Voltage < _options.MinVoltage || reading.Voltage > _options.MaxVoltage)
        {
            return RejectionReason.VoltageOutOfRange;
        }

        if (Math.Abs(reading.Current) > _options.MaxAbsCurrent)
        {
            return RejectionReason.CurrentOutOfRange;
        }

        if (reading.Frequency < _options.MinFrequency || reading.Frequency > _options.MaxFrequency)
        {
            return RejectionReason.FrequencyOutOfRange;
        }

        if (reading.Timestamp > now + _options.MaxClockSkew)
        {
            return RejectionReason.TimestampInFuture;
        }

        if (reading.Timestamp < now - _options.MaxAge)
        {
            return RejectionReason.TimestampTooOld;
        }

        return null;
    }
}
