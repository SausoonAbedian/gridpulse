using System.ComponentModel.DataAnnotations;

namespace GridPulse.Processing;

public sealed class ValidationOptions
{
    public const string SectionName = "Validation";

    public double MinVoltage { get; set; }
    public double MaxVoltage { get; set; } = 500;
    public double MaxAbsCurrent { get; set; } = 1_000;
    public double MinFrequency { get; set; } = 45;
    public double MaxFrequency { get; set; } = 65;
    public TimeSpan MaxClockSkew { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromDays(7);

    /// <summary>Batches at least this large are validated with Parallel.For.</summary>
    [Range(1, int.MaxValue)]
    public int ParallelThreshold { get; set; } = 2_048;
}

public sealed class ProcessingOptions
{
    public const string SectionName = "Processing";

    /// <summary>How many batches one instance processes at the same time.</summary>
    [Range(1, 64)]
    public int ConcurrentMessageLimit { get; set; } = 4;

    [Range(1, 1_000)]
    public int PrefetchCount { get; set; } = 16;
}

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    [Required]
    public string Host { get; set; } = "localhost";

    [Range(1, 65535)]
    public ushort Port { get; set; } = 5672;

    public string VirtualHost { get; set; } = "/";

    [Required]
    public string Username { get; set; } = "guest";

    [Required]
    public string Password { get; set; } = "guest";
}
