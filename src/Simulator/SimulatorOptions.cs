using System.ComponentModel.DataAnnotations;

namespace GridPulse.Simulator;

public sealed class SimulatorOptions
{
    public const string SectionName = "Simulator";

    [Required]
    public Uri IngestionUrl { get; set; } = new("http://localhost:5080");

    [Range(1, 100_000)]
    public int MeterCount { get; set; } = 100;

    [Range(1, 100_000)]
    public int ReadingsPerSecond { get; set; } = 1_000;

    [Range(1, 5_000)]
    public int BatchSize { get; set; } = 500;

    [Range(10, 5_000)]
    public int TickMilliseconds { get; set; } = 200;

    /// <summary>
    /// If the loop falls behind (ingestion down, slow responses), at most this much
    /// backlog is generated in one go; older gaps are skipped instead of sent as a burst.
    /// </summary>
    [Range(100, 60_000)]
    public int MaxCatchUpMilliseconds { get; set; } = 1_000;

    public int Seed { get; set; } = 42;
}
