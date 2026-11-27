namespace GridPulse.Ingestion.Api;

/// <summary>Response body for an accepted batch.</summary>
public sealed record BatchAccepted(Guid BatchId, int Count);
