namespace GridPulse.Processing;

internal static partial class ProgramLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Database migrations applied")]
    public static partial void MigrationsApplied(ILogger logger);
}
