using System.Net.Http.Json;
using GridPulse.Shared;
using Microsoft.Extensions.Options;

namespace GridPulse.Simulator;

/// <summary>
/// Generates readings at a fixed rate and POSTs them to the ingestion API in batches.
/// Failed batches are logged and dropped: this is a load source, not a meter with a
/// local buffer, and a stalled simulator would distort throughput measurements.
/// </summary>
public sealed partial class SimulatorWorker(
    HttpClient http,
    IOptions<SimulatorOptions> options,
    TimeProvider clock,
    ILogger<SimulatorWorker> logger) : BackgroundService
{
    private readonly SimulatorOptions _options = options.Value;
    private long _sent;
    private long _failed;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var generator = new ReadingGenerator(_options.MeterCount, _options.Seed);
        var maxCatchUp = TimeSpan.FromMilliseconds(_options.MaxCatchUpMilliseconds);
        LogStarting(logger, _options.MeterCount, _options.ReadingsPerSecond, _options.BatchSize, _options.IngestionUrl);

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_options.TickMilliseconds), clock);
        var windowStart = clock.GetUtcNow();
        var lastReport = windowStart;
        double carry = 0;

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var now = clock.GetUtcNow();
            if (now - windowStart > maxCatchUp)
            {
                windowStart = now - maxCatchUp;
            }

            var window = now - windowStart;
            var exact = (_options.ReadingsPerSecond * window.TotalSeconds) + carry;
            var count = (int)exact;
            carry = exact - count;

            var readings = generator.Generate(windowStart, window, count);
            windowStart = now;

            await Task.WhenAll(readings.Chunk(_options.BatchSize).Select(b => SendAsync(b, stoppingToken)));

            if (now - lastReport >= TimeSpan.FromSeconds(10))
            {
                var sent = Interlocked.Read(ref _sent);
                var failed = Interlocked.Read(ref _failed);
                LogProgress(logger, sent, failed);
                lastReport = now;
            }
        }
    }

    private async Task SendAsync(MeterReading[] batch, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(new Uri("/readings", UriKind.Relative), batch, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                Interlocked.Add(ref _sent, batch.Length);
                return;
            }

            Interlocked.Add(ref _failed, batch.Length);
            LogRejectedByApi(logger, (int)response.StatusCode, batch.Length);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            Interlocked.Add(ref _failed, batch.Length);
            LogSendFailed(logger, batch.Length, ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Simulating {Meters} meters at {Rate} readings/sec, batch size {BatchSize}, target {Url}")]
    private static partial void LogStarting(ILogger logger, int meters, int rate, int batchSize, Uri url);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sent {Sent} readings total, {Failed} failed")]
    private static partial void LogProgress(ILogger logger, long sent, long failed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ingestion returned {StatusCode} for a batch of {Count}")]
    private static partial void LogRejectedByApi(ILogger logger, int statusCode, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not send a batch of {Count}: {Error}")]
    private static partial void LogSendFailed(ILogger logger, int count, string error);
}