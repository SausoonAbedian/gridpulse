using GridPulse.Processing.Domain;
using GridPulse.Processing.Storage;
using GridPulse.Shared.Messages;
using MassTransit;
using Microsoft.Extensions.Options;

namespace GridPulse.Processing.Consumers;

public sealed class ReadingsBatchConsumer(
    ReadingValidator validator,
    IReadingStore store,
    TimeProvider clock,
    ILogger<ReadingsBatchConsumer> logger) : IConsumer<ReadingsBatchReceived>
{
    public async Task Consume(ConsumeContext<ReadingsBatchReceived> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var batch = context.Message;

        var validation = validator.Validate(batch.Readings, clock.GetUtcNow());
        var persisted = await store.PersistAsync(validation.Valid, context.CancellationToken);

        if (validation.RejectedCount > 0)
        {
            logger.LogWarning(
                "Batch {BatchId}: rejected {RejectedCount} of {Total} readings {@Reasons}",
                batch.BatchId, validation.RejectedCount, batch.Readings.Count, validation.Rejected);
        }

        logger.LogDebug(
            "Batch {BatchId}: inserted {Inserted}, duplicates {Duplicates}, rejected {Rejected}",
            batch.BatchId, persisted.Inserted, persisted.Duplicates, validation.RejectedCount);
    }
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
