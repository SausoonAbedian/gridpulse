namespace GridPulse.Shared.Messages;

/// <summary>
/// Published by the ingestion API for every accepted POST /readings call.
/// Readings travel in batches so the broker carries a few large messages
/// instead of thousands of tiny ones.
/// </summary>
public sealed record ReadingsBatchReceived(
    Guid BatchId,
    DateTimeOffset ReceivedAt,
    IReadOnlyList<MeterReading> Readings);
