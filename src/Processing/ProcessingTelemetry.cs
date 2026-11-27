using System.Diagnostics;
using System.Diagnostics.Metrics;
using GridPulse.Processing.Domain;
using GridPulse.Processing.Storage;

namespace GridPulse.Processing;

public sealed class ProcessingMetrics
{
    public const string MeterName = "GridPulse.Processing";

    // Seconds. The OpenTelemetry default buckets are tuned for milliseconds.
    private static readonly double[] LatencyBuckets = [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30];

    private readonly Counter<long> _readings;
    private readonly Histogram<double> _batchDuration;
    private readonly Histogram<double> _pipelineLatency;

    public ProcessingMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        var meter = meterFactory.Create(MeterName);
        var advice = new InstrumentAdvice<double> { HistogramBucketBoundaries = LatencyBuckets };

        _readings = meter.CreateCounter<long>(
            "gridpulse.processing.readings", "{reading}",
            "Readings processed, by outcome: inserted, duplicate, or rejected (with reason).");
        _batchDuration = meter.CreateHistogram(
            "gridpulse.processing.batch.duration", "s",
            "Time to validate and persist one batch.", tags: null, advice);
        _pipelineLatency = meter.CreateHistogram(
            "gridpulse.pipeline.latency", "s",
            "Time from API acceptance to the batch being committed in the database.", tags: null, advice);
    }

    public void RecordBatch(BatchValidationResult validation, PersistResult persisted, TimeSpan processingTime, TimeSpan pipelineLatency)
    {
        ArgumentNullException.ThrowIfNull(validation);
        ArgumentNullException.ThrowIfNull(persisted);

        if (persisted.Inserted > 0)
        {
            _readings.Add(persisted.Inserted, new KeyValuePair<string, object?>("outcome", "inserted"));
        }

        if (persisted.Duplicates > 0)
        {
            _readings.Add(persisted.Duplicates, new KeyValuePair<string, object?>("outcome", "duplicate"));
        }

        foreach (var (reason, count) in validation.Rejected)
        {
            _readings.Add(
                count,
                new KeyValuePair<string, object?>("outcome", "rejected"),
                new KeyValuePair<string, object?>("reason", reason.ToString()));
        }

        _batchDuration.Record(processingTime.TotalSeconds);
        _pipelineLatency.Record(Math.Max(0, pipelineLatency.TotalSeconds));
    }
}

public static class ProcessingTelemetry
{
    public const string ActivitySourceName = "GridPulse.Processing";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
}
