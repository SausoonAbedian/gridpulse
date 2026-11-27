using System.Diagnostics.Metrics;
using GridPulse.Processing.Domain;
using GridPulse.Processing.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

namespace GridPulse.Processing.Tests;

public sealed class ProcessingMetricsTests : IDisposable
{
    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly IMeterFactory _meterFactory;
    private readonly ProcessingMetrics _metrics;

    public ProcessingMetricsTests()
    {
        _meterFactory = _services.GetRequiredService<IMeterFactory>();
        _metrics = new ProcessingMetrics(_meterFactory);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public void Batch_outcomes_are_counted_by_outcome_and_reason()
    {
        using var readings = new MetricCollector<long>(_meterFactory, ProcessingMetrics.MeterName, "gridpulse.processing.readings");
        var validation = new BatchValidationResult(
            Valid: [],
            Rejected: new Dictionary<RejectionReason, int> { [RejectionReason.VoltageOutOfRange] = 2 });

        _metrics.RecordBatch(validation, new PersistResult(Inserted: 7, Duplicates: 1), TimeSpan.FromMilliseconds(12), TimeSpan.FromMilliseconds(40));

        var measurements = readings.GetMeasurementSnapshot();
        Assert.Equal(7, measurements.Single(m => Equals(m.Tags["outcome"], "inserted")).Value);
        Assert.Equal(1, measurements.Single(m => Equals(m.Tags["outcome"], "duplicate")).Value);
        var rejected = measurements.Single(m => Equals(m.Tags["outcome"], "rejected"));
        Assert.Equal(2, rejected.Value);
        Assert.Equal("VoltageOutOfRange", rejected.Tags["reason"]);
    }

    [Fact]
    public void Durations_are_recorded_in_seconds_and_latency_is_never_negative()
    {
        using var duration = new MetricCollector<double>(_meterFactory, ProcessingMetrics.MeterName, "gridpulse.processing.batch.duration");
        using var latency = new MetricCollector<double>(_meterFactory, ProcessingMetrics.MeterName, "gridpulse.pipeline.latency");
        var empty = new BatchValidationResult([], new Dictionary<RejectionReason, int>());

        _metrics.RecordBatch(empty, new PersistResult(0, 0), TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(-1));

        Assert.Equal(0.25, Assert.Single(duration.GetMeasurementSnapshot()).Value, 6);
        // Clock skew between API and processing hosts must not produce negative latency.
        Assert.Equal(0, Assert.Single(latency.GetMeasurementSnapshot()).Value);
    }
}
