namespace GridPulse.ServiceDefaults;

/// <summary>
/// Correlation id conventions. Trace context (W3C traceparent) already flows over
/// HTTP and through MassTransit headers; the correlation id is the human-friendly
/// handle a client can send, see in the response, and search for in logs and Jaeger.
/// </summary>
public static class Correlation
{
    public const string HeaderName = "X-Correlation-ID";
    public const string BatchIdTag = "gridpulse.batch_id";
    public const string CorrelationIdTag = "gridpulse.correlation_id";
    public const int MaxLength = 64;

    /// <summary>
    /// Returns <paramref name="candidate"/> if it is a safe id (1-64 chars of letters,
    /// digits, '-', '_', '.'), otherwise null. Keeps log injection and huge headers out.
    /// </summary>
    public static string? Sanitize(string? candidate)
    {
        if (string.IsNullOrEmpty(candidate) || candidate.Length > MaxLength)
        {
            return null;
        }

        foreach (var c in candidate)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            {
                return null;
            }
        }

        return candidate;
    }
}
