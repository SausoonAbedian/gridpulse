using System.Diagnostics;
using GridPulse.ServiceDefaults;
using GridPulse.Shared;
using GridPulse.Shared.Messages;
using MassTransit;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace GridPulse.Ingestion.Api;

public static partial class ReadingsEndpoint
{
    public static async Task<Results<Accepted<BatchAccepted>, ValidationProblem>> HandleAsync(
        MeterReading?[]? readings,
        HttpContext http,
        IPublishEndpoint publisher,
        IOptions<IngestionOptions> options,
        TimeProvider clock,
        IngestionMetrics metrics,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        var logger = loggerFactory.CreateLogger(typeof(ReadingsEndpoint));

        var errors = BatchValidator.Validate(readings, options.Value.MaxBatchSize);
        if (errors.Count > 0)
        {
            metrics.Rejected();
            LogRejected(logger, readings?.Length ?? 0, errors.Count);
            return TypedResults.ValidationProblem(errors);
        }

        // Validate() guarantees a non-empty array with no null items.
        MeterReading[] accepted = readings!.Select(r => r!).ToArray();
        var batchId = Guid.NewGuid();
        var correlationId = Correlation.Sanitize(http.Request.Headers[Correlation.HeaderName]) ?? batchId.ToString();

        http.Response.Headers[Correlation.HeaderName] = correlationId;
        Activity.Current?
            .SetTag(Correlation.BatchIdTag, batchId.ToString())
            .SetTag(Correlation.CorrelationIdTag, correlationId)
            .SetTag("gridpulse.reading_count", accepted.Length);

        using (logger.BeginScope(new Dictionary<string, object> { ["BatchId"] = batchId, ["CorrelationId"] = correlationId }))
        {
            var batch = new ReadingsBatchReceived(batchId, clock.GetUtcNow(), accepted);
            await publisher.Publish(
                batch,
                ctx =>
                {
                    ctx.CorrelationId = batchId;
                    ctx.Headers.Set(Correlation.HeaderName, correlationId);
                },
                cancellationToken);

            metrics.Accepted(accepted.Length);
            LogAccepted(logger, accepted.Length);
        }

        return TypedResults.Accepted((string?)null, new BatchAccepted(batchId, accepted.Length));
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Accepted batch of {ReadingCount} readings")]
    private static partial void LogAccepted(ILogger logger, int readingCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected batch of {ReadingCount} readings with {ErrorCount} validation errors")]
    private static partial void LogRejected(ILogger logger, int readingCount, int errorCount);
}
