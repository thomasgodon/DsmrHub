namespace DsmrHub.Domain.ValueObjects;

/// <summary>
/// Electricity-related measurements taken from a DSMR / Fluvius e-MUCS telegram.
/// </summary>
public sealed record ElectricityReading(
    ElectricityTariff Tariff,
    EnergyValue? EnergyDeliveredTariff1,
    EnergyValue? EnergyDeliveredTariff2,
    EnergyValue? EnergyReturnedTariff1,
    EnergyValue? EnergyReturnedTariff2,
    // Running-month peak quarter-hourly average demand (OBIS 1-0:1.6.0), a power in kW.
    PowerValue? PowerDeliveredMaxRunningMonth,
    DateTimeOffset? PowerDeliveredMaxRunningMonthTimestamp,
    PowerValue? PowerDelivered,
    PowerValue? PowerReturned,
    PowerValue? PowerDeliveredCurrentAvg,
    ElectricityPhase PhaseL1,
    ElectricityPhase PhaseL2,
    ElectricityPhase PhaseL3,
    // --- Fluvius e-MUCS additions (all optional) ---
    int? PowerFailuresCount = null,
    int? LongPowerFailuresCount = null,
    IReadOnlyList<PowerFailureEvent>? PowerFailureLog = null,
    ElectricityBreakerState BreakerState = ElectricityBreakerState.Unknown,
    PowerValue? LimiterThreshold = null,
    CurrentValue? FuseThreshold = null,
    IReadOnlyList<MonthlyPeakDemand>? MaxDemandHistory = null,
    // --- e-MUCS 2.x additions (all optional) ---
    // Grid configuration of a polyphase meter (OBIS 1-0:94.32.1): 230 = 3x230 V, 400 = 3N400 V.
    int? GridConfiguration = null,
    // The virtual relays the telegram reports (OBIS 0-n:96.3.10); null when it reports none.
    IReadOnlyList<VirtualRelay>? VirtualRelays = null)
{
    public static readonly ElectricityReading Empty = new(
        ElectricityTariff.Unknown,
        null, null, null, null, null, null, null, null, null,
        ElectricityPhase.Empty, ElectricityPhase.Empty, ElectricityPhase.Empty);
}
