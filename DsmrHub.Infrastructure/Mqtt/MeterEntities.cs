using System.Globalization;
using DsmrHub.Domain;
using DsmrHub.Domain.ValueObjects;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>
/// One value the hub offers over MQTT: its key in the state JSON and everything Home Assistant needs to
/// know about it. <see cref="Read"/> gives the value in the unit the entity declares, already rounded:
/// a <see cref="decimal"/>, an <see cref="int"/>, a <see cref="string"/>, a <see cref="bool"/>, or
/// <c>null</c> when the meter does not deliver it.
/// </summary>
internal sealed record MeterEntity
{
    public const string Sensor = "sensor";
    public const string BinarySensor = "binary_sensor";

    /// <summary>State JSON key, discovery component key, and the last part of the unique id. Never renamed.</summary>
    public required string Key { get; init; }

    /// <summary>Short, in sentence case, without the device name.</summary>
    public required string Name { get; init; }

    public required Func<MeterReading, object?> Read { get; init; }

    public string Platform { get; init; } = Sensor;
    public string? Unit { get; init; }
    public string? DeviceClass { get; init; }
    public string? StateClass { get; init; }
    public bool EnabledByDefault { get; init; } = true;
    public bool Diagnostic { get; init; }

    /// <summary>For an enumeration: the values it can take. Part of the public interface.</summary>
    public IReadOnlyList<string>? Options { get; init; }

    /// <summary>
    /// The value differs in every telegram by nature (the telegram's own timestamp). It is published,
    /// but left out of the comparison that decides whether the state changed.
    /// </summary>
    public bool Volatile { get; init; }

    /// <summary>For free text: Home Assistant refuses a state longer than this, so the template cuts it.</summary>
    public int? MaxStateLength { get; init; }

    /// <summary>
    /// When set, the entity takes its attributes from the history topic: a template that turns that
    /// topic's JSON into a JSON object.
    /// </summary>
    public string? AttributesTemplate { get; init; }

    /// <summary>How Home Assistant takes the value out of the state JSON.</summary>
    public string ValueTemplate
    {
        get
        {
            // A binary sensor wants ON or OFF; "None" makes it unknown.
            if (Platform == BinarySensor)
            {
                return $"{{{{ 'None' if value_json.{Key} is none else ('ON' if value_json.{Key} else 'OFF') }}}}";
            }

            return MaxStateLength is { } max
                ? $"{{{{ value_json.{Key} if value_json.{Key} is none else value_json.{Key}[:{max}] }}}}"
                : $"{{{{ value_json.{Key} }}}}";
        }
    }
}

/// <summary>
/// The one table of everything the meter offers over MQTT, in the order of the state JSON. The state
/// builder and the discovery builder both read it, so state keys and discovery cannot drift apart.
/// The keys, the option values and the units are a public interface: renaming one is a breaking change.
/// A new key goes at the end, so the order of the existing ones never changes.
/// </summary>
internal static class MeterEntities
{
    private const string Energy = "energy";
    private const string Power = "power";
    private const string Voltage = "voltage";
    private const string Current = "current";
    private const string Timestamp = "timestamp";
    private const string Measurement = "measurement";
    private const string TotalIncreasing = "total_increasing";
    private const string Enumeration = "enum";

    /// <summary>Home Assistant's limit for a state.</summary>
    private const int MaxStateLength = 255;

    public static readonly IReadOnlyList<string> TariffOptions = ["tariff1", "tariff2"];
    public static readonly IReadOnlyList<string> BreakerStateOptions = ["disconnected", "connected", "ready_for_reconnection"];

    public static readonly IReadOnlyList<MeterEntity> All = Build();

    private static List<MeterEntity> Build()
    {
        var entities = new List<MeterEntity>
        {
            EnergyRegister("energy_delivered_tariff1", "Energy delivered tariff 1", r => r.Electricity.EnergyDeliveredTariff1),
            EnergyRegister("energy_delivered_tariff2", "Energy delivered tariff 2", r => r.Electricity.EnergyDeliveredTariff2),
            EnergyRegister("energy_returned_tariff1", "Energy returned tariff 1", r => r.Electricity.EnergyReturnedTariff1),
            EnergyRegister("energy_returned_tariff2", "Energy returned tariff 2", r => r.Electricity.EnergyReturnedTariff2),

            // Which tariff is day or night differs per country, so the hub does not name them.
            new()
            {
                Key = "electricity_tariff", Name = "Electricity tariff", DeviceClass = Enumeration, Options = TariffOptions,
                Read = r => r.Electricity.Tariff switch
                {
                    ElectricityTariff.Tariff1 => "tariff1",
                    ElectricityTariff.Tariff2 => "tariff2",
                    _ => null,
                },
            },
            new()
            {
                Key = "electricity_tariff_code", Name = "Electricity tariff code", EnabledByDefault = false, Diagnostic = true,
                Read = r => r.Electricity.Tariff == ElectricityTariff.Unknown ? null : (int)r.Electricity.Tariff,
            },

            PowerSensor("power_delivered", "Power delivered", r => r.Electricity.PowerDelivered),
            PowerSensor("power_returned", "Power returned", r => r.Electricity.PowerReturned),
            PowerSensor("power_delivered_current_avg", "Quarter-hour average demand", r => r.Electricity.PowerDeliveredCurrentAvg),
            PowerSensor("power_delivered_max_running_month", "Peak demand this month", r => r.Electricity.PowerDeliveredMaxRunningMonth),
            new()
            {
                Key = "power_delivered_max_running_month_timestamp", Name = "Peak demand this month time",
                DeviceClass = Timestamp,
                Read = r => r.Electricity.PowerDeliveredMaxRunningMonthTimestamp is { } at ? Iso8601(at) : null,
            },
        };

        entities.AddRange(PerPhase((n, phase) => new MeterEntity
        {
            Key = $"voltage_l{n}", Name = $"Voltage L{n}", Unit = "V", DeviceClass = Voltage, StateClass = Measurement,
            Read = r => Rounded(phase(r).Voltage?.Volts, 1),
        }));
        entities.AddRange(PerPhase((n, phase) => new MeterEntity
        {
            Key = $"current_l{n}", Name = $"Current L{n}", Unit = "A", DeviceClass = Current, StateClass = Measurement,
            Read = r => Rounded(phase(r).Current?.Amperes, 2),
        }));
        entities.AddRange(PerPhase((n, phase) =>
            PowerSensor($"power_delivered_l{n}", $"Power delivered L{n}", r => phase(r).PowerDelivered) with { EnabledByDefault = false }));
        entities.AddRange(PerPhase((n, phase) =>
            PowerSensor($"power_returned_l{n}", $"Power returned L{n}", r => phase(r).PowerReturned) with { EnabledByDefault = false }));

        entities.Add(new MeterEntity
        {
            Key = "gas_delivered", Name = "Gas delivered", Unit = "m³", DeviceClass = "gas", StateClass = TotalIncreasing,
            Read = r => Rounded(r.Gas.Delivered?.CubicMeters, 3),
        });
        entities.Add(new MeterEntity
        {
            Key = "gas_valve_open", Name = "Gas valve", Platform = MeterEntity.BinarySensor, DeviceClass = "opening",
            EnabledByDefault = false, Diagnostic = true,
            Read = r => r.Gas.IsValveOpen,
        });
        entities.Add(new MeterEntity
        {
            Key = "water_delivered", Name = "Water delivered", Unit = "m³", DeviceClass = "water", StateClass = TotalIncreasing,
            Read = r => Rounded(r.Water.Delivered?.CubicMeters, 3),
        });

        entities.AddRange(PerPhase((n, phase) => Counter($"voltage_sags_l{n}", $"Voltage sags L{n}", r => phase(r).VoltageSags)));
        entities.AddRange(PerPhase((n, phase) => Counter($"voltage_swells_l{n}", $"Voltage swells L{n}", r => phase(r).VoltageSwells)));
        entities.Add(Counter("power_failures_count", "Power failures", r => r.Electricity.PowerFailuresCount));
        entities.Add(Counter("long_power_failures_count", "Long power failures", r => r.Electricity.LongPowerFailuresCount));

        entities.Add(new MeterEntity
        {
            Key = "breaker_state", Name = "Breaker state", DeviceClass = Enumeration, Options = BreakerStateOptions,
            EnabledByDefault = false, Diagnostic = true,
            Read = r => r.Electricity.BreakerState switch
            {
                ElectricityBreakerState.Disconnected => "disconnected",
                ElectricityBreakerState.Connected => "connected",
                ElectricityBreakerState.ReadyForReconnection => "ready_for_reconnection",
                _ => null,
            },
        });
        entities.Add(new MeterEntity
        {
            Key = "breaker_state_code", Name = "Breaker state code", EnabledByDefault = false, Diagnostic = true,
            Read = r => r.Electricity.BreakerState == ElectricityBreakerState.Unknown ? null : (int)r.Electricity.BreakerState,
        });
        entities.Add(new MeterEntity
        {
            Key = "limiter_threshold", Name = "Limiter threshold", Unit = "W", DeviceClass = Power,
            EnabledByDefault = false, Diagnostic = true,
            Read = r => Rounded(r.Electricity.LimiterThreshold?.Watts, 0),
        });
        entities.Add(new MeterEntity
        {
            Key = "fuse_threshold", Name = "Fuse threshold", Unit = "A", DeviceClass = Current,
            EnabledByDefault = false, Diagnostic = true,
            Read = r => r.Electricity.FuseThreshold?.Amperes, // as delivered
        });

        // ---- Added in 3.1.0: everything else the telegram carries. ----

        // The two lists themselves are on the history topic; the state has the newest entry of each, and
        // Home Assistant shows the whole list as the attributes of that entity.
        entities.Add(PowerSensor("power_delivered_max_last_month", "Peak demand last month", r => LatestPeak(r)?.Peak) with
        {
            AttributesTemplate = "{{ {'months': value_json.max_demand_history} | tojson }}",
        });
        entities.Add(new MeterEntity
        {
            Key = "last_long_power_failure_timestamp", Name = "Last long power failure", DeviceClass = Timestamp,
            EnabledByDefault = false, Diagnostic = true,
            AttributesTemplate = "{{ {'events': value_json.power_failure_log} | tojson }}",
            Read = r => LatestFailure(r) is { } failure ? Iso8601(failure.EndTime) : null,
        });

        // e-MUCS 2.x only. 230 = 3x230 V, 400 = 3N400 V: as delivered.
        entities.Add(new MeterEntity
        {
            Key = "grid_configuration", Name = "Grid configuration", EnabledByDefault = false, Diagnostic = true,
            Read = r => r.Electricity.GridConfiguration,
        });
        for (var number = 1; number <= 4; number++)
        {
            var relay = number;
            entities.Add(new MeterEntity
            {
                Key = $"virtual_relay{relay}_connected", Name = $"Virtual relay {relay}", Platform = MeterEntity.BinarySensor,
                EnabledByDefault = false, Diagnostic = true,
                Read = r => r.Electricity.VirtualRelays?.FirstOrDefault(v => v.Number == relay)?.IsConnected,
            });
        }

        entities.Add(new MeterEntity
        {
            Key = "gas_delivered_timestamp", Name = "Gas delivered time", DeviceClass = Timestamp, EnabledByDefault = false,
            Read = r => r.Gas.DeliveredTimestamp is { } at ? Iso8601(at) : null,
        });
        entities.Add(Text("gas_equipment_id", "Gas serial number", r => r.Gas.EquipmentId));
        entities.Add(Text("gas_ean", "Gas EAN", r => r.Gas.Ean));
        entities.Add(new MeterEntity
        {
            Key = "water_delivered_timestamp", Name = "Water delivered time", DeviceClass = Timestamp, EnabledByDefault = false,
            Read = r => r.Water.DeliveredTimestamp is { } at ? Iso8601(at) : null,
        });
        entities.Add(Text("water_equipment_id", "Water serial number", r => r.Water.EquipmentId));
        entities.Add(Text("water_ean", "Water EAN", r => r.Water.Ean));

        // Identification and electricity serial are also the model and serial number of the device.
        entities.Add(Text("identification", "Identification", r => r.Identification));
        entities.Add(Text("electricity_equipment_id", "Electricity serial number", r => r.ElectricityEquipmentId));
        entities.Add(Text("electricity_ean", "Electricity EAN", r => r.ElectricityEan));
        entities.Add(new MeterEntity
        {
            Key = "dsmr_version", Name = "Protocol version", EnabledByDefault = false, Diagnostic = true,
            Read = r => r.DsmrVersion, // as delivered
        });
        entities.Add(Text("text_message", "Text message", r => r.TextMessage) with { MaxStateLength = MaxStateLength });
        entities.Add(new MeterEntity
        {
            Key = "telegram_timestamp", Name = "Telegram time", DeviceClass = Timestamp,
            EnabledByDefault = false, Diagnostic = true, Volatile = true,
            Read = r => r.Timestamp is { } at ? Iso8601(at) : null,
        });

        return entities;
    }

    /// <summary>The newest month of the peak history: the last one that is complete.</summary>
    internal static MonthlyPeakDemand? LatestPeak(MeterReading reading) =>
        reading.Electricity.MaxDemandHistory?.MaxBy(month => month.PeriodStart);

    /// <summary>The newest entry of the long power-failure log.</summary>
    internal static PowerFailureEvent? LatestFailure(MeterReading reading) =>
        reading.Electricity.PowerFailureLog?.MaxBy(failure => failure.EndTime);

    /// <summary>Text as the meter delivers it; blank counts as not delivered.</summary>
    private static MeterEntity Text(string key, string name, Func<MeterReading, string?> read) => new()
    {
        Key = key, Name = name, EnabledByDefault = false, Diagnostic = true,
        Read = r => read(r) is { } text && string.IsNullOrWhiteSpace(text) is false ? text.Trim() : null,
    };

    private static MeterEntity EnergyRegister(string key, string name, Func<MeterReading, EnergyValue?> read) => new()
    {
        Key = key, Name = name, Unit = "kWh", DeviceClass = Energy, StateClass = TotalIncreasing,
        Read = r => Rounded(read(r)?.KilowattHours, 3),
    };

    /// <summary>The meter reports kW; the hub publishes whole watts.</summary>
    private static MeterEntity PowerSensor(string key, string name, Func<MeterReading, PowerValue?> read) => new()
    {
        Key = key, Name = name, Unit = "W", DeviceClass = Power, StateClass = Measurement,
        Read = r => Rounded(read(r)?.Watts, 0),
    };

    private static MeterEntity Counter(string key, string name, Func<MeterReading, int?> read) => new()
    {
        Key = key, Name = name, StateClass = TotalIncreasing, EnabledByDefault = false, Diagnostic = true,
        Read = r => read(r),
    };

    private static IEnumerable<MeterEntity> PerPhase(Func<int, Func<MeterReading, ElectricityPhase>, MeterEntity> create)
    {
        yield return create(1, r => r.Electricity.PhaseL1);
        yield return create(2, r => r.Electricity.PhaseL2);
        yield return create(3, r => r.Electricity.PhaseL3);
    }

    /// <summary>Rounds to what the unit deserves, so that measurement noise does not make every message different.</summary>
    internal static object? Rounded(decimal? value, int decimals) =>
        value is { } v ? Math.Round(v, decimals, MidpointRounding.AwayFromZero) : null;

    internal static string Iso8601(DateTimeOffset value) =>
        value.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
}
