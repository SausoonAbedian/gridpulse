using System.Diagnostics;
using GridPulse.Processing.Domain;
using GridPulse.Processing.Storage;
using GridPulse.ServiceDefaults;
using GridPulse.Shared.Messages;
using MassTransit;
using Microsoft.Extensions.Options;

namespace GridPulse.Processing.Consumers;

public sealed partial class ReadingsBatchConsumer(
    ReadingValidator validator,
    IReadingStore store,
    ProcessingMetrics metrics,
    TimeProvider clock,
    ILogger<ReadingsBatchConsumer> logger) : IConsumer<ReadingsBatchReceived>
{
    public async Task Consume(ConsumeContext<ReadingsBatchReceived> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var batch = context.Message;
        var started = clock.GetTimestamp();
        var correlationId = Correlation.Sanitize(context.Headers.Get<string>(Correlation.HeaderName)) ?? batch.BatchId.ToString();

        // Activity.Current is MassTransit's consume span, a child of the API's
        // publish span via the traceparent header on the message.
        var activity = Activity.Current;
        activity?
            .SetTag(Correlation.BatchIdTag, batch.BatchId.ToString())
            .SetTag(Correlation.CorrelationIdTag, correlationId)
            .SetTag("gridpulse.reading_count", batch.Readings.Count);

        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["BatchId"] = batch.BatchId,
            ["CorrelationId"] = correlationId,
        });

        var validation = validator.Validate(batch.Readings, clock.GetUtcNow());
        var persisted = await store.PersistAsync(validation.Valid, context.CancellationToken);

        activity?
            .SetTag("gridpulse.readings.inserted", persisted.Inserted)
            .SetTag("gridpulse.readings.duplicates", persisted.Duplicates)
            .SetTag("gridpulse.readings.rejected", validation.RejectedCount);

        metrics.RecordBatch(validation, persisted, clock.GetElapsedTime(started), clock.GetUtcNow() - batch.ReceivedAt);

        if (validation.RejectedCount > 0)
        {
            LogRejected(logger, validation.RejectedCount, batch.Readings.Count, validation.Rejected);
        }

        LogProcessed(logger, persisted.Inserted, persisted.Duplicates, validation.RejectedCount);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected {RejectedCount} of {Total} readings {@Reasons}")]
    private static partial void LogRejected(ILogger logger, int rejectedCount, int total, IReadOnlyDictionary<RejectionReason, int> reasons);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Batch processed: inserted {Inserted}, duplicates {Duplicates}, rejected {Rejected}")]
    private static partial void LogProcessed(ILogger logger, int inserted, int duplicates, int rejected);
}

public sealed class ReadingsBatchConsumerDefinition : ConsumerDefinition<ReadingsBatchConsumer>
{
    private readonly ProcessingOptions _options;

    public ReadingsBatchConsumerDefinition(IOptions<ProcessingOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        ConcurrentMessageLimit = _options.ConcurrentMessageLimit;
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<ReadingsBatchConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        endpointConfigurator.PrefetchCount = _options.PrefetchCount;

        // Transient failures (DB restart, lock timeout) are retried in place;
        // after that the message goes to the readings-batch_error queue.
        endpointConfigurator.UseMessageRetry(r => r.Exponential(
            retryLimit: 5,
            minInterval: TimeSpan.FromMilliseconds(200),
            maxInterval: TimeSpan.FromSeconds(10),
            intervalDelta: TimeSpan.FromMilliseconds(500)));
    }
}
