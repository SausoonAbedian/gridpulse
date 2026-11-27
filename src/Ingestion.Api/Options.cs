using System.ComponentModel.DataAnnotations;

namespace GridPulse.Ingestion.Api;

public sealed class IngestionOptions
{
    public const string SectionName = "Ingestion";

    [Range(1, 50_000)]
    public int MaxBatchSize { get; set; } = 5_000;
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
