using DsmrHub.Infrastructure.Mqtt;
using DsmrHub.Infrastructure.Options;
using Xunit;

namespace DsmrHub.Tests;

/// <summary>
/// The topics, the JSON keys, the unique ids and the enumeration option values are a public interface:
/// people build automations and dashboards on them. This test holds them as literals, so a rename fails
/// here first.
/// </summary>
public class MqttPublicInterfaceTests
{
    private const string BreakingChange =
        "This is a BREAKING CHANGE of the MQTT public interface: topics, state keys, unique ids and option values " +
        "may only change in a major version. If the change is intended, update this list, the README and the upgrade notes.";

    /// <summary>Key (= state JSON key = discovery component key) and unique id with the default prefix.</summary>
    private static readonly (string Key, string UniqueId)[] Entities =
    [
        ("energy_delivered_tariff1", "dsmrhub_meter_energy_delivered_tariff1"),
        ("energy_delivered_tariff2", "dsmrhub_meter_energy_delivered_tariff2"),
        ("energy_returned_tariff1", "dsmrhub_meter_energy_returned_tariff1"),
        ("energy_returned_tariff2", "dsmrhub_meter_energy_returned_tariff2"),
        ("electricity_tariff", "dsmrhub_meter_electricity_tariff"),
        ("electricity_tariff_code", "dsmrhub_meter_electricity_tariff_code"),
        ("power_delivered", "dsmrhub_meter_power_delivered"),
        ("power_returned", "dsmrhub_meter_power_returned"),
        ("power_delivered_current_avg", "dsmrhub_meter_power_delivered_current_avg"),
        ("power_delivered_max_running_month", "dsmrhub_meter_power_delivered_max_running_month"),
        ("power_delivered_max_running_month_timestamp", "dsmrhub_meter_power_delivered_max_running_month_timestamp"),
        ("voltage_l1", "dsmrhub_meter_voltage_l1"),
        ("voltage_l2", "dsmrhub_meter_voltage_l2"),
        ("voltage_l3", "dsmrhub_meter_voltage_l3"),
        ("current_l1", "dsmrhub_meter_current_l1"),
        ("current_l2", "dsmrhub_meter_current_l2"),
        ("current_l3", "dsmrhub_meter_current_l3"),
        ("power_delivered_l1", "dsmrhub_meter_power_delivered_l1"),
        ("power_delivered_l2", "dsmrhub_meter_power_delivered_l2"),
        ("power_delivered_l3", "dsmrhub_meter_power_delivered_l3"),
        ("power_returned_l1", "dsmrhub_meter_power_returned_l1"),
        ("power_returned_l2", "dsmrhub_meter_power_returned_l2"),
        ("power_returned_l3", "dsmrhub_meter_power_returned_l3"),
        ("gas_delivered", "dsmrhub_meter_gas_delivered"),
        ("gas_valve_open", "dsmrhub_meter_gas_valve_open"),
        ("water_delivered", "dsmrhub_meter_water_delivered"),
        ("voltage_sags_l1", "dsmrhub_meter_voltage_sags_l1"),
        ("voltage_sags_l2", "dsmrhub_meter_voltage_sags_l2"),
        ("voltage_sags_l3", "dsmrhub_meter_voltage_sags_l3"),
        ("voltage_swells_l1", "dsmrhub_meter_voltage_swells_l1"),
        ("voltage_swells_l2", "dsmrhub_meter_voltage_swells_l2"),
        ("voltage_swells_l3", "dsmrhub_meter_voltage_swells_l3"),
        ("power_failures_count", "dsmrhub_meter_power_failures_count"),
        ("long_power_failures_count", "dsmrhub_meter_long_power_failures_count"),
        ("breaker_state", "dsmrhub_meter_breaker_state"),
        ("breaker_state_code", "dsmrhub_meter_breaker_state_code"),
        ("limiter_threshold", "dsmrhub_meter_limiter_threshold"),
        ("fuse_threshold", "dsmrhub_meter_fuse_threshold"),

        // Added in 3.1.0, after the existing keys.
        ("power_delivered_max_last_month", "dsmrhub_meter_power_delivered_max_last_month"),
        ("last_long_power_failure_timestamp", "dsmrhub_meter_last_long_power_failure_timestamp"),
        ("grid_configuration", "dsmrhub_meter_grid_configuration"),
        ("virtual_relay1_connected", "dsmrhub_meter_virtual_relay1_connected"),
        ("virtual_relay2_connected", "dsmrhub_meter_virtual_relay2_connected"),
        ("virtual_relay3_connected", "dsmrhub_meter_virtual_relay3_connected"),
        ("virtual_relay4_connected", "dsmrhub_meter_virtual_relay4_connected"),
        ("gas_delivered_timestamp", "dsmrhub_meter_gas_delivered_timestamp"),
        ("gas_equipment_id", "dsmrhub_meter_gas_equipment_id"),
        ("gas_ean", "dsmrhub_meter_gas_ean"),
        ("water_delivered_timestamp", "dsmrhub_meter_water_delivered_timestamp"),
        ("water_equipment_id", "dsmrhub_meter_water_equipment_id"),
        ("water_ean", "dsmrhub_meter_water_ean"),
        ("identification", "dsmrhub_meter_identification"),
        ("electricity_equipment_id", "dsmrhub_meter_electricity_equipment_id"),
        ("electricity_ean", "dsmrhub_meter_electricity_ean"),
        ("dsmr_version", "dsmrhub_meter_dsmr_version"),
        ("text_message", "dsmrhub_meter_text_message"),
        ("telegram_timestamp", "dsmrhub_meter_telegram_timestamp"),
    ];

    private static void AssertUnchanged<T>(T expected, T actual, string what)
    {
        Assert.True(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: expected '{expected}', but it is now '{actual}'. {BreakingChange}");
    }

    private static void AssertListUnchanged(IEnumerable<string> expected, IEnumerable<string> actual, string what)
    {
        AssertUnchanged(string.Join(", ", expected), string.Join(", ", actual), what);
    }

    [Fact]
    public void Keys_AndTheirOrder()
    {
        AssertListUnchanged(Entities.Select(e => e.Key), MeterEntities.All.Select(e => e.Key), "State keys");
        Assert.Equal(57, Entities.Length);
    }

    [Fact]
    public void HistoryFieldNames()
    {
        var reading = new DsmrHub.Domain.MeterReading(
            null, null, null,
            DsmrHub.Domain.ValueObjects.ElectricityReading.Empty with
            {
                PowerFailureLog = [new(new DateTimeOffset(2026, 1, 5, 18, 30, 12, TimeSpan.FromHours(1)), TimeSpan.FromSeconds(180))],
                MaxDemandHistory =
                [
                    new(
                        new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.FromHours(1)),
                        new DateTimeOffset(2026, 1, 17, 18, 15, 0, TimeSpan.FromHours(1)),
                        DsmrHub.Domain.ValueObjects.PowerValue.FromKilowatts(4.329m)),
                ],
            },
            DsmrHub.Domain.ValueObjects.GasReading.Empty);

        AssertUnchanged(
            "{\"power_failure_log\":[{\"end\":\"2026-01-05T18:30:12+01:00\",\"duration\":180}]," +
            "\"max_demand_history\":[{\"period_end\":\"2026-02-01T00:00:00+01:00\",\"peak_timestamp\":\"2026-01-17T18:15:00+01:00\",\"peak\":4329}]}",
            MeterHistoryBuilder.Build(reading),
            "History JSON");
    }

    [Fact]
    public void UniqueIds()
    {
        var topics = new MqttTopics(MqttOptions.DefaultTopicPrefix, MqttOptions.DefaultDiscoveryPrefix);

        AssertListUnchanged(
            Entities.Select(e => e.UniqueId),
            MeterEntities.All.Select(e => DiscoveryBuilder.UniqueId(topics, e.Key)),
            "Unique ids");
    }

    [Fact]
    public void EnumerationOptionValues()
    {
        AssertListUnchanged(["tariff1", "tariff2"], MeterEntities.TariffOptions, "Options of electricity_tariff");
        AssertListUnchanged(["disconnected", "connected", "ready_for_reconnection"], MeterEntities.BreakerStateOptions, "Options of breaker_state");

        AssertListUnchanged(
            ["tariff1", "tariff2"],
            MeterEntities.All.Single(e => e.Key == "electricity_tariff").Options!,
            "Options announced for electricity_tariff");
        AssertListUnchanged(
            ["disconnected", "connected", "ready_for_reconnection"],
            MeterEntities.All.Single(e => e.Key == "breaker_state").Options!,
            "Options announced for breaker_state");
    }

    [Fact]
    public void TopicNames_AndDefaults()
    {
        AssertUnchanged("dsmrhub", MqttOptions.DefaultTopicPrefix, "Default topic prefix");
        AssertUnchanged("homeassistant", MqttOptions.DefaultDiscoveryPrefix, "Default discovery prefix");
        AssertUnchanged("dsmrhub", new MqttOptions().TopicPrefix, "Default MqttOptions:TopicPrefix");
        AssertUnchanged("homeassistant", new MqttOptions().DiscoveryPrefix, "Default MqttOptions:DiscoveryPrefix");

        var topics = new MqttTopics(MqttOptions.DefaultTopicPrefix, MqttOptions.DefaultDiscoveryPrefix);

        AssertUnchanged("dsmrhub_meter", topics.DeviceId, "Device id");
        AssertUnchanged("dsmrhub/status", topics.Status, "Status topic");
        AssertUnchanged("dsmrhub/meter/availability", topics.Availability, "Availability topic");
        AssertUnchanged("dsmrhub/meter/state", topics.State, "State topic");
        AssertUnchanged("dsmrhub/meter/history", topics.History, "History topic");
        AssertUnchanged("homeassistant/device/dsmrhub_meter/config", topics.Discovery, "Discovery topic");
        AssertUnchanged("homeassistant/status", topics.DiscoveryStatus, "Birth message topic");
        AssertUnchanged("online", MqttTopics.Online, "Online payload");
        AssertUnchanged("offline", MqttTopics.Offline, "Offline payload");
    }

    [Fact]
    public void Units()
    {
        (string Key, string? Unit)[] units =
        [
            ("energy_delivered_tariff1", "kWh"), ("energy_returned_tariff1", "kWh"),
            ("power_delivered", "W"), ("power_returned", "W"), ("power_delivered_current_avg", "W"),
            ("power_delivered_max_running_month", "W"), ("power_delivered_l1", "W"), ("limiter_threshold", "W"),
            ("voltage_l1", "V"), ("current_l1", "A"), ("fuse_threshold", "A"),
            ("gas_delivered", "m³"), ("water_delivered", "m³"),
            ("electricity_tariff", null), ("voltage_sags_l1", null), ("power_failures_count", null),
        ];

        foreach (var (key, unit) in units)
        {
            AssertUnchanged(unit, MeterEntities.All.Single(e => e.Key == key).Unit, $"Unit of {key}");
        }
    }
}
