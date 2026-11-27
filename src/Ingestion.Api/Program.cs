using GridPulse.Ingestion.Api;
using GridPulse.Shared;
using GridPulse.Shared.Messages;
using MassTransit;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// A reading with a missing field must fail binding, not arrive as voltage = 0.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.RespectRequiredConstructorParameters = true);

builder.Services.AddOptions<IngestionOptions>()
    .BindConfiguration(IngestionOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<RabbitMqOptions>()
    .BindConfiguration(RabbitMqOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHealthChecks();

builder.Services.AddMassTransit(x =>
{
    x.SetKebabCaseEndpointNameFormatter();
    x.UsingRabbitMq((context, cfg) =>
    {
        var rabbit = context.GetRequiredService<IOptions<RabbitMqOptions>>().Value;
        cfg.Host(rabbit.Host, rabbit.Port, rabbit.VirtualHost, h =>
        {
            h.Username(rabbit.Username);
            h.Password(rabbit.Password);
        });
        cfg.ConfigureEndpoints(context);
    });
});

var app = builder.Build();

app.MapPost("/readings", async Task<Results<Accepted<BatchAccepted>, ValidationProblem>> (
    MeterReading?[]? readings,
    IPublishEndpoint publisher,
    IOptions<IngestionOptions> options,
    TimeProvider clock,
    CancellationToken cancellationToken) =>
{
    var errors = BatchValidator.Validate(readings, options.Value.MaxBatchSize);
    if (errors.Count > 0)
    {
        return TypedResults.ValidationProblem(errors);
    }

    // Validate() guarantees a non-empty array with no null items.
    MeterReading[] accepted = readings!.Select(r => r!).ToArray();
    var batch = new ReadingsBatchReceived(Guid.NewGuid(), clock.GetUtcNow(), accepted);
    await publisher.Publish(batch, cancellationToken);

    return TypedResults.Accepted((string?)null, new BatchAccepted(batch.BatchId, accepted.Length));
});

// /health checks the broker connection too; /health/live only says the process is up.
app.MapHealthChecks("/health");
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });

await app.RunAsync();
