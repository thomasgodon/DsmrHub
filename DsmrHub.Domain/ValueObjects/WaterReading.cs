namespace DsmrHub.Domain.ValueObjects;

/// <summary>
/// Water-related measurements taken from an M-Bus device on a DSMR/e-MUCS telegram
/// (M-Bus device type 007).
/// </summary>
public sealed record WaterReading(
    int? DeviceType,
    string? EquipmentId,
    WaterVolume? Delivered,
    DateTimeOffset? DeliveredTimestamp,
    // EAN code of the water connection (OBIS 0-n:96.1.2; e-MUCS 2.x).
    string? Ean = null)
{
    public static readonly WaterReading Empty = new(null, null, null, null);
}
