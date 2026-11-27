using System.Net;
using System.Net.Http.Json;
using GridPulse.ServiceDefaults;
using GridPulse.Shared;
using GridPulse.Shared.Messages;
using MassTransit;
using MassTransit.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace GridPulse.Ingestion.Api.Tests;

/// <summary>
/// Runs the real API in memory with MassTransit's in-memory test harness in place
/// of RabbitMQ, so these tests need no broker.
/// </summary>
public sealed class ReadingsEndpointTests : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> _factory = new WebApplicationFactory<Program>()
        .WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddMassTransitTestHarness()));

    private ITestHarness Harness => _factory.Services.GetTestHarness();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Valid_batch_is_accepted_and_published()
    {
        using var client = _factory.CreateClient();
        var readings = new[]
        {
            new MeterReading("meter-0001", DateTimeOffset.UtcNow, 230.1, 12.5, 50.01),
            new MeterReading("meter-0002", DateTimeOffset.UtcNow, 229.8, 7.2, 49.99),
        };

        using var response = await client.PostAsJsonAsync("/readings", readings, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<BatchAccepted>(TestContext.Current.CancellationToken);
        Assert.NotNull(body);
        Assert.Equal(2, body.Count);

        var published = Harness.Published.Select<ReadingsBatchReceived>(TestContext.Current.CancellationToken).Single();
        Assert.Equal(body.BatchId, published.Context.Message.BatchId);
        Assert.Equal(readings, published.Context.Message.Readings);
    }

    [Fact]
    public async Task Client_correlation_id_is_echoed_and_carried_on_the_message()
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/readings")
        {
            Content = JsonContent.Create(new[] { new MeterReading("meter-0001", DateTimeOffset.UtcNow, 230, 10, 50) }),
        };
        request.Headers.Add(Correlation.HeaderName, "client-req-42");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("client-req-42", Assert.Single(response.Headers.GetValues(Correlation.HeaderName)));
        var published = Harness.Published.Select<ReadingsBatchReceived>(TestContext.Current.CancellationToken).Single();
        Assert.Equal("client-req-42", published.Context.Headers.Get<string>(Correlation.HeaderName));
        Assert.Equal(published.Context.Message.BatchId, published.Context.CorrelationId);
    }

    [Fact]
    public async Task Missing_or_unsafe_correlation_id_falls_back_to_the_batch_id()
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/readings")
        {
            Content = JsonContent.Create(new[] { new MeterReading("meter-0001", DateTimeOffset.UtcNow, 230, 10, 50) }),
        };
        request.Headers.Add(Correlation.HeaderName, "not safe!");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var body = await response.Content.ReadFromJsonAsync<BatchAccepted>(TestContext.Current.CancellationToken);
        Assert.NotNull(body);
        Assert.Equal(body.BatchId.ToString(), Assert.Single(response.Headers.GetValues(Correlation.HeaderName)));
    }

    [Fact]
    public async Task Empty_batch_returns_400_and_publishes_nothing()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/readings", Array.Empty<MeterReading>(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await Harness.Published.Any<ReadingsBatchReceived>(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Reading_with_missing_field_returns_400()
    {
        using var client = _factory.CreateClient();
        using var content = new StringContent(
            """[{"meterId":"meter-0001","timestamp":"2026-11-27T12:00:00Z","current":10,"frequency":50}]""",
            System.Text.Encoding.UTF8,
            "application/json");

        using var response = await client.PostAsync("/readings", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Liveness_endpoint_responds()
    {
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
