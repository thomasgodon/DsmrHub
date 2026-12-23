using System.Text.Json;
using System.Text.Json.Nodes;
using DsmrHub.Domain;
using DsmrHub.Domain.ValueObjects;
using DsmrHub.Infrastructure.Dsmr;
using DsmrHub.Infrastructure.Mqtt;
using Xunit;

namespace DsmrHub.Tests;

public class DiscoveryBuilderTests
{
    private static readonly MqttTopics Topics = new("dsmrhub", "homeassistant");

    private static MeterReading Sample() => TelegramMappingTests.Parse(TelegramMappingTests.SampleTelegram);

    private static string BuildFor(MeterReading reading, MqttTopics? topics = null, string version = "2.0.0")
    {
        var announced = new AnnouncedKeys();
        announced.Observe(reading);
        return DiscoveryBuilder.Build(topics ?? Topics, MeterDeviceInfo.From(reading), version, announced.Keys);
    }

    private static JsonElement Payload(string json) => JsonDocument.Parse(json).RootElement;

    private static JsonElement AllComponents()
    {
        var everything = MeterEntities.All.Select(e => e.Key).ToHashSet();
        var json = DiscoveryBuilder.Build(Topics, new MeterDeviceInfo("model", "serial"), "2.0.0", everything);
        return Payload(json).GetProperty("cmps");
    }

    [Fact]
    public void SampleTelegram_GivesTheFullPayload()
    {
        // Single phase with gas, e-MUCS 1.x, an empty peak history and no text message: 27 of the 57 entities.
        const string expected = """
            {
              "dev": { "ids": ["dsmrhub_meter"], "name": "DSMR meter", "mdl": "/FLU5\\253770234_A", "sn": "1SAG1100057729" },
              "o": { "name": "DsmrHub", "sw": "2.0.0", "url": "https://github.com/thomasgodon/DsmrHub" },
              "availability": [ { "topic": "dsmrhub/status" }, { "topic": "dsmrhub/meter/availability" } ],
              "availability_mode": "all",
              "state_topic": "dsmrhub/meter/state",
              "cmps": {
                "energy_delivered_tariff1": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_energy_delivered_tariff1", "name": "Energy delivered tariff 1",
                  "unit_of_measurement": "kWh", "device_class": "energy", "state_class": "total_increasing",
                  "value_template": "{{ value_json.energy_delivered_tariff1 }}"
                },
                "energy_delivered_tariff2": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_energy_delivered_tariff2", "name": "Energy delivered tariff 2",
                  "unit_of_measurement": "kWh", "device_class": "energy", "state_class": "total_increasing",
                  "value_template": "{{ value_json.energy_delivered_tariff2 }}"
                },
                "energy_returned_tariff1": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_energy_returned_tariff1", "name": "Energy returned tariff 1",
                  "unit_of_measurement": "kWh", "device_class": "energy", "state_class": "total_increasing",
                  "value_template": "{{ value_json.energy_returned_tariff1 }}"
                },
                "energy_returned_tariff2": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_energy_returned_tariff2", "name": "Energy returned tariff 2",
                  "unit_of_measurement": "kWh", "device_class": "energy", "state_class": "total_increasing",
                  "value_template": "{{ value_json.energy_returned_tariff2 }}"
                },
                "electricity_tariff": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_electricity_tariff", "name": "Electricity tariff",
                  "device_class": "enum", "options": ["tariff1", "tariff2"],
                  "value_template": "{{ value_json.electricity_tariff }}"
                },
                "electricity_tariff_code": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_electricity_tariff_code", "name": "Electricity tariff code",
                  "value_template": "{{ value_json.electricity_tariff_code }}",
                  "enabled_by_default": false, "entity_category": "diagnostic"
                },
                "power_delivered": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_power_delivered", "name": "Power delivered",
                  "unit_of_measurement": "W", "device_class": "power", "state_class": "measurement",
                  "value_template": "{{ value_json.power_delivered }}"
                },
                "power_returned": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_power_returned", "name": "Power returned",
                  "unit_of_measurement": "W", "device_class": "power", "state_class": "measurement",
                  "value_template": "{{ value_json.power_returned }}"
                },
                "power_delivered_current_avg": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_power_delivered_current_avg", "name": "Quarter-hour average demand",
                  "unit_of_measurement": "W", "device_class": "power", "state_class": "measurement",
                  "value_template": "{{ value_json.power_delivered_current_avg }}"
                },
                "power_delivered_max_running_month": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_power_delivered_max_running_month", "name": "Peak demand this month",
                  "unit_of_measurement": "W", "device_class": "power", "state_class": "measurement",
                  "value_template": "{{ value_json.power_delivered_max_running_month }}"
                },
                "power_delivered_max_running_month_timestamp": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_power_delivered_max_running_month_timestamp", "name": "Peak demand this month time",
                  "device_class": "timestamp",
                  "value_template": "{{ value_json.power_delivered_max_running_month_timestamp }}"
                },
                "voltage_l1": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_voltage_l1", "name": "Voltage L1",
                  "unit_of_measurement": "V", "device_class": "voltage", "state_class": "measurement",
                  "value_template": "{{ value_json.voltage_l1 }}"
                },
                "current_l1": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_current_l1", "name": "Current L1",
                  "unit_of_measurement": "A", "device_class": "current", "state_class": "measurement",
                  "value_template": "{{ value_json.current_l1 }}"
                },
                "power_delivered_l1": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_power_delivered_l1", "name": "Power delivered L1",
                  "unit_of_measurement": "W", "device_class": "power", "state_class": "measurement",
                  "value_template": "{{ value_json.power_delivered_l1 }}",
                  "enabled_by_default": false
                },
                "power_returned_l1": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_power_returned_l1", "name": "Power returned L1",
                  "unit_of_measurement": "W", "device_class": "power", "state_class": "measurement",
                  "value_template": "{{ value_json.power_returned_l1 }}",
                  "enabled_by_default": false
                },
                "gas_delivered": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_gas_delivered", "name": "Gas delivered",
                  "unit_of_measurement": "m\u00b3", "device_class": "gas", "state_class": "total_increasing",
                  "value_template": "{{ value_json.gas_delivered }}"
                },
                "gas_valve_open": {
                  "p": "binary_sensor", "unique_id": "dsmrhub_meter_gas_valve_open", "name": "Gas valve",
                  "device_class": "opening",
                  "value_template": "{{ 'None' if value_json.gas_valve_open is none else ('ON' if value_json.gas_valve_open else 'OFF') }}",
                  "enabled_by_default": false, "entity_category": "diagnostic"
                },
                "breaker_state": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_breaker_state", "name": "Breaker state",
                  "device_class": "enum", "options": ["disconnected", "connected", "ready_for_reconnection"],
                  "value_template": "{{ value_json.breaker_state }}",
                  "enabled_by_default": false, "entity_category": "diagnostic"
                },
                "breaker_state_code": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_breaker_state_code", "name": "Breaker state code",
                  "value_template": "{{ value_json.breaker_state_code }}",
                  "enabled_by_default": false, "entity_category": "diagnostic"
                },
                "limiter_threshold": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_limiter_threshold", "name": "Limiter threshold",
                  "unit_of_measurement": "W", "device_class": "power",
                  "value_template": "{{ value_json.limiter_threshold }}",
                  "enabled_by_default": false, "entity_category": "diagnostic"
                },
                "fuse_threshold": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_fuse_threshold", "name": "Fuse threshold",
                  "unit_of_measurement": "A", "device_class": "current",
                  "value_template": "{{ value_json.fuse_threshold }}",
                  "enabled_by_default": false, "entity_category": "diagnostic"
                },
                "gas_delivered_timestamp": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_gas_delivered_timestamp", "name": "Gas delivered time",
                  "device_class": "timestamp",
                  "value_template": "{{ value_json.gas_delivered_timestamp }}",
                  "enabled_by_default": false
                },
                "gas_equipment_id": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_gas_equipment_id", "name": "Gas serial number",
                  "value_template": "{{ value_json.gas_equipment_id }}",
                  "enabled_by_default": false, "entity_category": "diagnostic"
                },
                "identification": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_identification", "name": "Identification",
                  "value_template": "{{ value_json.identification }}",
                  "enabled_by_default": false, "entity_category": "diagnostic"
                },
                "electricity_equipment_id": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_electricity_equipment_id", "name": "Electricity serial number",
                  "value_template": "{{ value_json.electricity_equipment_id }}",
                  "enabled_by_default": false, "entity_category": "diagnostic"
                },
                "dsmr_version": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_dsmr_version", "name": "Protocol version",
                  "value_template": "{{ value_json.dsmr_version }}",
                  "enabled_by_default": false, "entity_category": "diagnostic"
                },
                "telegram_timestamp": {
                  "p": "sensor", "unique_id": "dsmrhub_meter_telegram_timestamp", "name": "Telegram time",
                  "device_class": "timestamp",
                  "value_template": "{{ value_json.telegram_timestamp }}",
                  "enabled_by_default": false, "entity_category": "diagnostic"
                }
              }
            }
            """;

        var actual = BuildFor(Sample());

        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)),
            $"The discovery payload differs from the expected one. Actual:{Environment.NewLine}{actual}");
        Assert.Equal(27, Payload(actual).GetProperty("cmps").EnumerateObject().Count());
    }

    [Fact]
    public void TheNewestEntryOfAList_HasTheWholeListAsItsAttributes_FromTheHistoryTopic()
    {
        var components = AllComponents();

        var peak = components.GetProperty("power_delivered_max_last_month");
        Assert.Equal("W", peak.GetProperty("unit_of_measurement").GetString());
        Assert.Equal("power", peak.GetProperty("device_class").GetString());
        Assert.Equal("dsmrhub/meter/history", peak.GetProperty("json_attributes_topic").GetString());
        Assert.Equal("{{ {'months': value_json.max_demand_history} | tojson }}", peak.GetProperty("json_attributes_template").GetString());

        var failure = components.GetProperty("last_long_power_failure_timestamp");
        Assert.Equal("timestamp", failure.GetProperty("device_class").GetString());
        Assert.Equal("dsmrhub/meter/history", failure.GetProperty("json_attributes_topic").GetString());
        Assert.Equal("{{ {'events': value_json.power_failure_log} | tojson }}", failure.GetProperty("json_attributes_template").GetString());

        // The templates name the fields the history builder writes.
        Assert.Equal("max_demand_history", MeterHistoryBuilder.MaxDemandHistory);
        Assert.Equal("power_failure_log", MeterHistoryBuilder.PowerFailureLog);

        // Nothing else has attributes.
        Assert.Equal(
            ["power_delivered_max_last_month", "last_long_power_failure_timestamp"],
            components.EnumerateObject().Where(c => c.Value.TryGetProperty("json_attributes_topic", out _)).Select(c => c.Name));
    }

    [Fact]
    public void TextMessage_IsCutToWhatAStateCanHold_AndStaysUnknownWhenThereIsNone()
    {
        var template = AllComponents().GetProperty("text_message").GetProperty("value_template").GetString();

        Assert.Equal("{{ value_json.text_message if value_json.text_message is none else value_json.text_message[:255] }}", template);
    }

    [Fact]
    public void VirtualRelays_AreBinarySensors()
    {
        var components = AllComponents();

        for (var relay = 1; relay <= 4; relay++)
        {
            var component = components.GetProperty($"virtual_relay{relay}_connected");
            Assert.Equal("binary_sensor", component.GetProperty("p").GetString());
            Assert.Equal($"Virtual relay {relay}", component.GetProperty("name").GetString());
            Assert.Contains("'None' if value_json.virtual_relay", component.GetProperty("value_template").GetString());
        }
    }

    [Fact]
    public void CustomPrefixes_ShowUpInDeviceId_UniqueIds_AndTopics()
    {
        var payload = Payload(BuildFor(Sample(), new MqttTopics("dsmrhub_test", "ha")));

        Assert.Equal("dsmrhub_test_meter", payload.GetProperty("dev").GetProperty("ids")[0].GetString());
        Assert.Equal("dsmrhub_test/status", payload.GetProperty("availability")[0].GetProperty("topic").GetString());
        Assert.Equal("dsmrhub_test/meter/availability", payload.GetProperty("availability")[1].GetProperty("topic").GetString());
        Assert.Equal("dsmrhub_test/meter/state", payload.GetProperty("state_topic").GetString());
        Assert.Equal(
            "dsmrhub_test_meter_power_delivered",
            payload.GetProperty("cmps").GetProperty("power_delivered").GetProperty("unique_id").GetString());
    }

    [Fact]
    public void UniqueId_IsDeviceIdPlusKey_ForEveryEntity()
    {
        foreach (var component in AllComponents().EnumerateObject())
        {
            Assert.Equal($"dsmrhub_meter_{component.Name}", component.Value.GetProperty("unique_id").GetString());
        }
    }

    [Fact]
    public void NoComponentSetsAnEntityId()
    {
        foreach (var component in AllComponents().EnumerateObject())
        {
            Assert.False(component.Value.TryGetProperty("default_entity_id", out _));
            Assert.False(component.Value.TryGetProperty("object_id", out _));
            Assert.False(component.Value.TryGetProperty("obj_id", out _));
            Assert.False(component.Value.TryGetProperty("def_ent_id", out _));
        }
    }

    [Fact]
    public void Names_AreShort_AndDoNotRepeatTheDeviceName()
    {
        foreach (var component in AllComponents().EnumerateObject())
        {
            var name = component.Value.GetProperty("name").GetString()!;
            Assert.DoesNotContain("DSMR", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("meter", name, StringComparison.OrdinalIgnoreCase);
            Assert.True(char.IsUpper(name[0]), name);
        }
    }

    [Fact]
    public void EveryValueTemplate_RefersToAKeyTheStateBuilderWrites()
    {
        var stateKeys = JsonDocument.Parse(MeterStateBuilder.Build(Sample())).RootElement
            .EnumerateObject().Select(p => p.Name).ToHashSet();

        foreach (var component in AllComponents().EnumerateObject())
        {
            var template = component.Value.GetProperty("value_template").GetString()!;
            Assert.Contains(component.Name, stateKeys);
            Assert.Contains($"value_json.{component.Name} ", template);
        }
    }

    [Fact]
    public void Enumerations_AreEnumSensorsWithOptions_AndTheirCodesAreDiagnosticAndDisabled()
    {
        var components = AllComponents();

        foreach (var (key, options) in new[]
                 {
                     ("electricity_tariff", new[] { "tariff1", "tariff2" }),
                     ("breaker_state", new[] { "disconnected", "connected", "ready_for_reconnection" }),
                 })
        {
            var enumeration = components.GetProperty(key);
            Assert.Equal("sensor", enumeration.GetProperty("p").GetString());
            Assert.Equal("enum", enumeration.GetProperty("device_class").GetString());
            Assert.Equal(options, enumeration.GetProperty("options").EnumerateArray().Select(o => o.GetString()));
            Assert.False(enumeration.TryGetProperty("state_class", out _));
            Assert.False(enumeration.TryGetProperty("unit_of_measurement", out _));

            var code = components.GetProperty($"{key}_code");
            Assert.Equal("sensor", code.GetProperty("p").GetString());
            Assert.Equal("diagnostic", code.GetProperty("entity_category").GetString());
            Assert.False(code.GetProperty("enabled_by_default").GetBoolean());
        }
    }

    [Fact]
    public void GasValve_IsABinarySensor_OnOffOrUnknown()
    {
        var valve = AllComponents().GetProperty("gas_valve_open");

        Assert.Equal("binary_sensor", valve.GetProperty("p").GetString());
        Assert.Equal("opening", valve.GetProperty("device_class").GetString());

        var template = valve.GetProperty("value_template").GetString()!;
        Assert.Contains("'ON'", template);
        Assert.Contains("'OFF'", template);
        Assert.Contains("'None' if value_json.gas_valve_open is none", template);
    }

    [Fact]
    public void EnabledByDefault_IsAsDocumented()
    {
        string[] enabled =
        [
            "energy_delivered_tariff1", "energy_delivered_tariff2", "energy_returned_tariff1", "energy_returned_tariff2",
            "electricity_tariff",
            "power_delivered", "power_returned", "power_delivered_current_avg", "power_delivered_max_running_month",
            "power_delivered_max_running_month_timestamp",
            "voltage_l1", "voltage_l2", "voltage_l3", "current_l1", "current_l2", "current_l3",
            "gas_delivered", "water_delivered",
            "power_delivered_max_last_month",
        ];

        foreach (var component in AllComponents().EnumerateObject())
        {
            var isEnabled = component.Value.TryGetProperty("enabled_by_default", out var flag) is false || flag.GetBoolean();
            Assert.True(enabled.Contains(component.Name) == isEnabled, $"{component.Name}: enabled by default is {isEnabled}");
        }
    }

    [Fact]
    public void DiagnosticCategory_IsAsDocumented()
    {
        string[] diagnostic =
        [
            "electricity_tariff_code", "gas_valve_open",
            "voltage_sags_l1", "voltage_sags_l2", "voltage_sags_l3",
            "voltage_swells_l1", "voltage_swells_l2", "voltage_swells_l3",
            "power_failures_count", "long_power_failures_count",
            "breaker_state", "breaker_state_code", "limiter_threshold", "fuse_threshold",
            "last_long_power_failure_timestamp", "grid_configuration",
            "virtual_relay1_connected", "virtual_relay2_connected", "virtual_relay3_connected", "virtual_relay4_connected",
            "gas_equipment_id", "gas_ean", "water_equipment_id", "water_ean",
            "identification", "electricity_equipment_id", "electricity_ean", "dsmr_version", "text_message", "telegram_timestamp",
        ];

        foreach (var component in AllComponents().EnumerateObject())
        {
            var isDiagnostic = component.Value.TryGetProperty("entity_category", out var category) && category.GetString() == "diagnostic";
            Assert.True(diagnostic.Contains(component.Name) == isDiagnostic, $"{component.Name}: diagnostic is {isDiagnostic}");
        }
    }

    [Fact]
    public void EnergyGasAndWater_CanFeedTheEnergyDashboard()
    {
        var components = AllComponents();

        foreach (var (key, unit, deviceClass) in new[]
                 {
                     ("energy_delivered_tariff1", "kWh", "energy"),
                     ("energy_returned_tariff2", "kWh", "energy"),
                     ("gas_delivered", "m³", "gas"),
                     ("water_delivered", "m³", "water"),
                 })
        {
            var component = components.GetProperty(key);
            Assert.Equal(unit, component.GetProperty("unit_of_measurement").GetString());
            Assert.Equal(deviceClass, component.GetProperty("device_class").GetString());
            Assert.Equal("total_increasing", component.GetProperty("state_class").GetString());
        }
    }

    [Fact]
    public void MissingSerialOrModel_IsLeftOut_NotSentEmpty()
    {
        var reading = new MeterReading(
            identification: null,
            dsmrVersion: null,
            timestamp: null,
            ElectricityReading.Empty with { PowerDelivered = PowerValue.FromKilowatts(1m) },
            GasReading.Empty,
            electricityEquipmentId: "  ");

        var device = Payload(BuildFor(reading)).GetProperty("dev");

        Assert.False(device.TryGetProperty("sn", out _));
        Assert.False(device.TryGetProperty("mdl", out _));
        Assert.False(device.TryGetProperty("mf", out _));
        Assert.Equal("DSMR meter", device.GetProperty("name").GetString());
    }

    [Fact]
    public void OnlyAnnouncedKeys_BecomeComponents()
    {
        var json = DiscoveryBuilder.Build(Topics, new MeterDeviceInfo(null, null), "2.0.0", new HashSet<string> { "power_delivered", "gas_delivered" });

        Assert.Equal(["power_delivered", "gas_delivered"], Payload(json).GetProperty("cmps").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void TheSimulator_AnnouncesEveryEntity()
    {
        var parser = new DsmrTelegramParser();
        Assert.True(parser.TryParse(new SyntheticTelegramGenerator().Next(), out var reading));

        var components = Payload(BuildFor(reading!)).GetProperty("cmps");

        Assert.Equal(MeterEntities.All.Select(e => e.Key), components.EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData("2.0.0+3f2a9c1", "2.0.0")]
    [InlineData("2.0.0", "2.0.0")]
    [InlineData("unstable", "unstable")]
    [InlineData("1.0.0-rc.1+abc", "1.0.0-rc.1")]
    [InlineData("", "0.0.0-dev")]
    [InlineData(null, "0.0.0-dev")]
    public void HubVersion_DropsTheCommitSuffix(string? informational, string expected)
    {
        Assert.Equal(expected, HubVersion.Clean(informational));
    }

    [Fact]
    public void HubVersion_OfABuildWithoutAStampedVersion_IsRecognisablyNotARelease()
    {
        // The SDK's own default would be "1.0.0": a local build must never pass for a release.
        // A release build is stamped by the Dockerfile (-p:InformationalVersion=<version>).
        Assert.Equal("0.0.0-dev", HubVersion.Current);
    }
}

public class AnnouncedKeysTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 22, 12, 0, 0, TimeSpan.FromHours(1));

    /// <summary>Only the measurements: nothing of what a telegram says about the meter itself.</summary>
    private static MeterReading Reading(ElectricityReading? electricity = null, GasReading? gas = null, WaterReading? water = null) =>
        new(null, null, null, electricity ?? ElectricityReading.Empty, gas ?? GasReading.Empty, water: water);

    /// <summary>A whole telegram: also identification, version, timestamp, serial, EAN and a text message.</summary>
    private static MeterReading Telegram(ElectricityReading electricity, GasReading? gas = null, WaterReading? water = null) =>
        new("/TEST5\\1_A", 50221, At, electricity, gas ?? GasReading.Empty, "serial", "a message", water, electricityEan: "541440000000000001");

    private static ElectricityPhase Phase() => new(
        PowerValue.FromKilowatts(0.5m), PowerValue.FromKilowatts(0m), VoltageValue.FromVolts(230m), CurrentValue.FromAmperes(2m), 0, 0);

    /// <summary>A plain Dutch DSMR meter: no quarter-hour demand, monthly peak, breaker, limiter or fuse.</summary>
    private static ElectricityReading DutchSinglePhase() => ElectricityReading.Empty with
    {
        Tariff = ElectricityTariff.Tariff1,
        EnergyDeliveredTariff1 = EnergyValue.FromKilowattHours(1m),
        EnergyDeliveredTariff2 = EnergyValue.FromKilowattHours(2m),
        EnergyReturnedTariff1 = EnergyValue.FromKilowattHours(0m),
        EnergyReturnedTariff2 = EnergyValue.FromKilowattHours(0m),
        PowerDelivered = PowerValue.FromKilowatts(0.5m),
        PowerReturned = PowerValue.FromKilowatts(0m),
        PhaseL1 = Phase(),
        PowerFailuresCount = 1,
        LongPowerFailuresCount = 0,
    };

    private static ElectricityReading BelgianThreePhase() => DutchSinglePhase() with
    {
        PhaseL2 = Phase(),
        PhaseL3 = Phase(),
        PowerDeliveredCurrentAvg = PowerValue.FromKilowatts(0.4m),
        PowerDeliveredMaxRunningMonth = PowerValue.FromKilowatts(3m),
        PowerDeliveredMaxRunningMonthTimestamp = new DateTimeOffset(2026, 12, 3, 17, 45, 0, TimeSpan.FromHours(1)),
        BreakerState = ElectricityBreakerState.Connected,
        LimiterThreshold = PowerValue.FromKilowatts(999.9m),
        FuseThreshold = CurrentValue.FromAmperes(999m),
        PowerFailureLog = [new PowerFailureEvent(At, TimeSpan.FromSeconds(240))],
        MaxDemandHistory = [new MonthlyPeakDemand(At, At, PowerValue.FromKilowatts(3m))],
        GridConfiguration = 400,
        VirtualRelays = [new VirtualRelay(1, 1), new VirtualRelay(2, 0), new VirtualRelay(3, 0), new VirtualRelay(4, 0)],
    };

    private static GasReading Gas() => new(3, "gas-serial", 1, GasVolume.FromCubicMeters(10m), At, "541440000000000002");

    private static WaterReading Water() => new(7, "water-serial", WaterVolume.FromCubicMeters(5m), At, "541440000000000003");

    [Fact]
    public void SinglePhaseWithoutGas_NoL2L3_NoGas_NoWater()
    {
        var announced = new AnnouncedKeys();

        Assert.True(announced.Observe(Reading(DutchSinglePhase())));

        Assert.Contains("voltage_l1", announced.Keys);
        Assert.Contains("power_delivered", announced.Keys);
        Assert.DoesNotContain(announced.Keys, k => k.EndsWith("_l2") || k.EndsWith("_l3"));
        Assert.DoesNotContain(announced.Keys, k => k.StartsWith("gas_"));
        Assert.DoesNotContain(announced.Keys, k => k.StartsWith("water_"));
    }

    [Fact]
    public void DutchMeter_NoBelgianExtensions()
    {
        var announced = new AnnouncedKeys();
        announced.Observe(Reading(DutchSinglePhase(), Gas()));

        Assert.Contains("gas_delivered", announced.Keys);
        Assert.DoesNotContain("power_delivered_current_avg", announced.Keys);
        Assert.DoesNotContain("power_delivered_max_running_month", announced.Keys);
        Assert.DoesNotContain("power_delivered_max_running_month_timestamp", announced.Keys);
        Assert.DoesNotContain("breaker_state", announced.Keys);
        Assert.DoesNotContain("breaker_state_code", announced.Keys);
        Assert.DoesNotContain("limiter_threshold", announced.Keys);
        Assert.DoesNotContain("fuse_threshold", announced.Keys);
        Assert.DoesNotContain("power_delivered_max_last_month", announced.Keys);
        Assert.DoesNotContain("grid_configuration", announced.Keys);
        Assert.DoesNotContain(announced.Keys, k => k.StartsWith("virtual_relay"));
    }

    [Fact]
    public void ThreePhaseWithGas_AllPhasesAndGas_NoWater()
    {
        var announced = new AnnouncedKeys();
        announced.Observe(Telegram(BelgianThreePhase(), Gas()));

        Assert.Equal(
            MeterEntities.All.Select(e => e.Key).Where(k => k.StartsWith("water_") is false),
            MeterEntities.All.Select(e => e.Key).Where(announced.Keys.Contains));
    }

    [Fact]
    public void WaterMeterOnAnMBusChannel_AddsWater()
    {
        var announced = new AnnouncedKeys();
        announced.Observe(Telegram(BelgianThreePhase(), Gas(), Water()));

        Assert.Equal(57, announced.Count);
        Assert.Contains("water_delivered", announced.Keys);
    }

    [Fact]
    public void TelegramWithoutTheNewerObjects_AnnouncesNoneOfThem()
    {
        var announced = new AnnouncedKeys();
        announced.Observe(Reading(DutchSinglePhase() with { MaxDemandHistory = [], PowerFailureLog = [] }));

        // Empty lists have no newest entry; no EAN, relays or grid configuration before e-MUCS 2.x.
        Assert.DoesNotContain("power_delivered_max_last_month", announced.Keys);
        Assert.DoesNotContain("last_long_power_failure_timestamp", announced.Keys);
        Assert.DoesNotContain(announced.Keys, k => k.EndsWith("_ean"));
        Assert.DoesNotContain("text_message", announced.Keys);
        Assert.DoesNotContain("telegram_timestamp", announced.Keys);
    }

    [Fact]
    public void ValueThatAppearsLater_GrowsTheSetOnce()
    {
        var announced = new AnnouncedKeys();
        announced.Observe(Reading(DutchSinglePhase()));
        var before = announced.Count;

        Assert.False(announced.Observe(Reading(DutchSinglePhase())));
        Assert.True(announced.Observe(Reading(DutchSinglePhase(), Gas())));
        Assert.False(announced.Observe(Reading(DutchSinglePhase(), Gas())));

        // gas_delivered, gas_valve_open, gas_delivered_timestamp, gas_equipment_id and gas_ean
        Assert.Equal(before + 5, announced.Count);
    }

    [Fact]
    public void ValueThatTurnsNull_StaysAnnounced()
    {
        var announced = new AnnouncedKeys();
        announced.Observe(Reading(DutchSinglePhase(), Gas()));

        Assert.False(announced.Observe(Reading(DutchSinglePhase())));
        Assert.False(announced.Observe(Reading()));

        Assert.Contains("gas_delivered", announced.Keys);
        Assert.Contains("voltage_l1", announced.Keys);
    }

    [Fact]
    public void EmptyReading_AnnouncesNothing()
    {
        var announced = new AnnouncedKeys();

        Assert.False(announced.Observe(Reading()));
        Assert.Empty(announced.Keys);
    }
}
