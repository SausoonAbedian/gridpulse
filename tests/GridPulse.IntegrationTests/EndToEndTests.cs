extern alias ingestion;

using System.Net;
using System.Net.Http.Json;
using GridPulse.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using IngestionProgram = ingestion::Program;
using ProcessingProgram = Program;

namespace GridPulse.IntegrationTests;

/// <summary>
/// Runs the real ingestion API and processing service in memory against real
/// RabbitMQ and TimescaleDB containers: HTTP in, rows out.
/// </summary>
public sealed class PipelineFixture(InfrastructureFixture infra) : IAsyncLifetime
{
    private WebApplicationFactory<ProcessingProgram>? _processing;
    private WebApplicationFactory<IngestionProgram>? _ingestion;

    public HttpClient CreateIngestionClient() =>
        (_ingestion ?? throw new InvalidOperationException("Fixture not initialized.")).CreateClient();

    public ValueTask InitializeAsync()
    {
        _processing = new WebApplicationFactory<ProcessingProgram>().WithWebHostBuilder(b =>
        {
            ConfigureBroker(b);
            b.UseSetting("ConnectionStrings:Postgres", infra.PostgresConnectionString);
        });

        // Start processing first and wait for it: its startup declares the
        // readings-batch queue, so nothing ingestion publishes is dropped.
        _ = _processing.Services;

        _ingestion = new WebApplicationFactory<IngestionProgram>().WithWebHostBuilder(ConfigureBroker);
        _ = _ingestion.Services;
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_ingestion is not null)
        {
            await _ingestion.DisposeAsync();
        }

        if (_processing is not null)
        {
            await _processing.DisposeAsync();
        }
    }

    private void ConfigureBroker(IWebHostBuilder builder)
    {
        builder.UseSetting("RabbitMq:Host", infra.RabbitMqHost);
        builder.UseSetting("RabbitMq:Port", infra.RabbitMqPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("RabbitMq:Username", InfrastructureFixture.User);
        builder.UseSetting("RabbitMq:Password", InfrastructureFixture.Password);
    }
}

[Trait("Category", "Integration")]
public sealed class EndToEndTests(InfrastructureFixture infra, PipelineFixture pipeline) : IClassFixture<PipelineFixture>
{
    [Fact]
    public async Task Posted_readings_land_in_the_database_with_aggregates()
    {
        var prefix = TestData.UniquePrefix();
        var now = TestData.NowMicros();
        var readings = Enumerable.Range(0, 100)
            .Select(i => new MeterReading($"{prefix}{i % 4}", now.AddMilliseconds(-i), 230 + (i % 3), 10, 50))
            .ToArray();
        using var client = pipeline.CreateIngestionClient();

        using var response = await client.PostAsJsonAsync("/readings", readings, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await TestData.EventuallyAsync(async () => await infra.CountReadingsAsync(prefix) == 100);
        var aggregates = await infra.GetAggregatesAsync(prefix);
        Assert.Equal(100, aggregates.Sum(a => a.Count));
        Assert.Equal(4, aggregates.Select(a => a.MeterId).Distinct().Count());
    }

    [Fact]
    public async Task Implausible_readings_are_dropped_and_the_rest_are_stored()
    {
        var prefix = TestData.UniquePrefix();
        var now = TestData.NowMicros();
        var readings = new[]
        {
            new MeterReading(prefix + "ok", now, 230, 10, 50),
            new MeterReading(prefix + "bad-voltage", now, 900, 10, 50),
            new MeterReading(prefix + "bad-frequency", now, 230, 10, 70),
            new MeterReading(prefix + "future", now.AddHours(1), 230, 10, 50),
        };
        using var client = pipeline.CreateIngestionClient();

        using var response = await client.PostAsJsonAsync("/readings", readings, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await TestData.EventuallyAsync(async () => await infra.CountReadingsAsync(prefix) == 1);
        // Give a wrongly accepted reading time to show up before asserting it did not.
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Equal(1, await infra.CountReadingsAsync(prefix));
        Assert.Equal(prefix + "ok", Assert.Single(await infra.GetAggregatesAsync(prefix)).MeterId);
    }

    [Fact]
    public async Task Posting_the_same_readings_twice_stores_and_counts_them_once()
    {
        var prefix = TestData.UniquePrefix();
        var now = TestData.NowMicros();
        var readings = Enumerable.Range(0, 10)
            .Select(i => new MeterReading(prefix + "m", now.AddMilliseconds(-i), 230, 10, 50))
            .ToArray();
        using var client = pipeline.CreateIngestionClient();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var response = await client.PostAsJsonAsync("/readings", readings, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }

        await TestData.EventuallyAsync(async () => await infra.CountReadingsAsync(prefix) == 10);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Equal(10, await infra.CountReadingsAsync(prefix));
        Assert.Equal(10, (await infra.GetAggregatesAsync(prefix)).Sum(a => a.Count));
    }
}
