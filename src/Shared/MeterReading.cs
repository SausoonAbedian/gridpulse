namespace GridPulse.Shared;

/// <summary>One measurement from one meter.</summary>
/// <param name="MeterId">Stable meter identifier, e.g. "meter-0001".</param>
/// <param name="Timestamp">When the meter took the reading (UTC).</param>
/// <param name="Voltage">RMS voltage in volts.</param>
/// <param name="Current">RMS current in amperes. Negative means export to the grid.</param>
/// <param name="Frequency">Grid frequency in hertz.</param>
public sealed record MeterReading(
    string MeterId,
    DateTimeOffset Timestamp,
    double Voltage,
    double Current,
    double Frequency);
