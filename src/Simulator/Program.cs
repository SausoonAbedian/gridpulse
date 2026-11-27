using GridPulse.Simulator;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<SimulatorOptions>()
    .BindConfiguration(SimulatorOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpClient<SimulatorWorker>((sp, client) =>
{
    client.BaseAddress = sp.GetRequiredService<IOptions<SimulatorOptions>>().Value.IngestionUrl;
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHostedService(sp => sp.GetRequiredService<SimulatorWorker>());
builder.Services.AddHealthChecks();

var app = builder.Build();
app.MapHealthChecks("/health");
await app.RunAsync();
