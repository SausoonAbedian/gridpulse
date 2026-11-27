using System.Diagnostics.Metrics;

namespace GridPulse.Ingestion.Api;

public sealed class IngestionMetrics
{
    public const string MeterName = "GridPulse.Ingestion";

    private readonly Counter<long> _readings;
    private readonly Counter<long> _batches;

    public IngestionMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        var meter = meterFactory.Create(MeterName);
        _readings = meter.CreateCounter<long>(
            "gridpulse.ingestion.readings", "{reading}", "Readings accepted and published to the broker.");
        _batches = meter.CreateCounter<long>(
            "gridpulse.ingestion.batches", "{batch}", "Batches received, by outcome (accepted or rejected).");
    }

    public void Accepted(int readingCount)
    {
        _readings.Add(readingCount);
        _batches.Add(1, new KeyValuePair<string, object?>("outcome", "accepted"));
    }

    public void Rejected() => _batches.Add(1, new KeyValuePair<string, object?>("outcome", "rejected"));
}
