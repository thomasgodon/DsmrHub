namespace DsmrHub.Domain.ValueObjects;

/// <summary>
/// Gas-related measurements taken from a DSMR telegram.
/// </summary>
public sealed record GasReading(
    int? DeviceType,
    string? EquipmentId,
    int? ValvePosition,
    GasVolume? Delivered,
    DateTimeOffset? DeliveredTimestamp,
    // EAN code of the gas connection (OBIS 0-n:96.1.2; e-MUCS 2.x).
    string? Ean = null)
{
    public static readonly GasReading Empty = new(null, null, null, null, null);

    /// <summary>True when the meter reports the gas valve as open (position 1).</summary>
    public bool? IsValveOpen => ValvePosition is null ? null : ValvePosition == 1;
}
