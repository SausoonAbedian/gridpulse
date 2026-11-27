using GridPulse.Processing;
using GridPulse.Processing.Consumers;
using GridPulse.Processing.Data;
using GridPulse.Processing.Domain;
using GridPulse.Processing.Storage;
using MassTransit;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<ValidationOptions>()
    .BindConfiguration(ValidationOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<ProcessingOptions>()
    .BindConfiguration(ProcessingOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<RabbitMqOptions>()
    .BindConfiguration(RabbitMqOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
// Resolved lazily so test hosts and environment overrides are applied first.
builder.Services.AddSingleton(sp => NpgsqlDataSource.Create(
    sp.GetRequiredService<IConfiguration>().GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured.")));
builder.Services.AddDbContext<GridPulseDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()));
builder.Services.AddSingleton<ReadingValidator>();
builder.Services.AddSingleton<IReadingStore, ReadingStore>();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<GridPulseDbContext>("postgres", tags: ["ready"]);

builder.Services.AddMassTransit(x =>
{
    x.SetKebabCaseEndpointNameFormatter();
    x.AddConsumer<ReadingsBatchConsumer, ReadingsBatchConsumerDefinition>();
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

// Do not report the host as started until the bus is connected and the
// readings-batch queue is declared; otherwise early publishes have no queue.
builder.Services.Configure<MassTransitHostOptions>(o => o.WaitUntilStarted = true);

var app = builder.Build();

// `--migrate` applies EF Core migrations and exits. docker-compose runs it as a
// one-shot service before the consumers start, so scaled-out instances never
// race each other on schema changes.
if (args.Contains("--migrate", StringComparer.Ordinal))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<GridPulseDbContext>();
    await db.Database.MigrateAsync();
    app.Logger.LogInformation("Database migrations applied");
    return;
}

app.MapHealthChecks("/health");
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });

await app.RunAsync();
