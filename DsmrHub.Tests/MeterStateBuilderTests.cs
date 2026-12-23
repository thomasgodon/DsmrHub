using System.Globalization;
using System.Text.Json;
using DsmrHub.Domain;
using DsmrHub.Domain.ValueObjects;
using DsmrHub.Infrastructure.Mqtt;
using Xunit;

namespace DsmrHub.Tests;

public class MeterStateBuilderTests
{
    private static MeterReading Reading(
        ElectricityReading? electricity = null,
        GasReading? gas = null,
        WaterReading? water = null,
        DateTimeOffset? timestamp = null,
        string? identification = null,
        int? dsmrVersion = null,
        string? serial = null,
        string? textMessage = null,
        string? ean = null) =>
        new(identification, dsmrVersion, timestamp, electricity ?? ElectricityReading.Empty, gas ?? GasReading.Empty,
            electricityEquipmentId: serial, textMessage: textMessage, water: water, electricityEan: ean);

    private static JsonElement State(MeterReading reading) =>
        JsonDocument.Parse(MeterStateBuilder.Build(reading)).RootElement;

    [Fact]
    public void SampleTelegram_GivesTheDocumentedState_WithAll57Keys()
    {
        var json = MeterStateBuilder.Build(TelegramMappingTests.Parse(TelegramMappingTests.SampleTelegram));

        // Single phase, gas, no water: everything the meter does not deliver is null.
        const string expected =
            "{" +
            "\"energy_delivered_tariff1\":3457.591," +
            "\"energy_delivered_tariff2\":4282.456," +
            "\"energy_returned_tariff1\":447.891," +
            "\"energy_returned_tariff2\":203.818," +
            "\"electricity_tariff\":\"tariff1\"," +
            "\"electricity_tariff_code\":1," +
            "\"power_delivered\":524," +
            "\"power_returned\":0," +
            "\"power_delivered_current_avg\":32," +
            "\"power_delivered_max_running_month\":3716," +
            "\"power_delivered_max_running_month_timestamp\":\"2022-12-03T17:45:00+01:00\"," +
            "\"voltage_l1\":231.6," +
            "\"voltage_l2\":null," +
            "\"voltage_l3\":null," +
            "\"current_l1\":2.72," +
            "\"current_l2\":null," +
            "\"current_l3\":null," +
            "\"power_delivered_l1\":524," +
            "\"power_delivered_l2\":null," +
            "\"power_delivered_l3\":null," +
            "\"power_returned_l1\":0," +
            "\"power_returned_l2\":null," +
            "\"power_returned_l3\":null," +
            "\"gas_delivered\":4761.307," +
            "\"gas_valve_open\":true," +
            "\"water_delivered\":null," +
            "\"voltage_sags_l1\":null," +
            "\"voltage_sags_l2\":null," +
            "\"voltage_sags_l3\":null," +
            "\"voltage_swells_l1\":null," +
            "\"voltage_swells_l2\":null," +
            "\"voltage_swells_l3\":null," +
            "\"power_failures_count\":null," +
            "\"long_power_failures_count\":null," +
            "\"breaker_state\":\"connected\"," +
            "\"breaker_state_code\":1," +
            "\"limiter_threshold\":999900," +
            "\"fuse_threshold\":999," +
            // An empty peak history and no failure log: no newest entry of either.
            "\"power_delivered_max_last_month\":null," +
            "\"last_long_power_failure_timestamp\":null," +
            "\"grid_configuration\":null," +
            "\"virtual_relay1_connected\":null," +
            "\"virtual_relay2_connected\":null," +
            "\"virtual_relay3_connected\":null," +
            "\"virtual_relay4_connected\":null," +
            "\"gas_delivered_timestamp\":\"2022-12-20T20:39:58+01:00\"," +
            "\"gas_equipment_id\":\"7FLO2119098432\"," +
            "\"gas_ean\":null," +
            "\"water_delivered_timestamp\":null," +
            "\"water_equipment_id\":null," +
            "\"water_ean\":null," +
            "\"identification\":\"/FLU5\\\\253770234_A\"," +
            "\"electricity_equipment_id\":\"1SAG1100057729\"," +
            "\"electricity_ean\":null," +
            "\"dsmr_version\":50217," +
            "\"text_message\":null," +
            "\"telegram_timestamp\":\"2022-12-20T20:45:56+01:00\"" +
            "}";

        Assert.Equal(expected, json);
        Assert.Equal(57, JsonDocument.Parse(json).RootElement.EnumerateObject().Count());
    }

    [Fact]
    public void EveryEntityKey_IsPresentExactlyOnce()
    {
        var keys = State(Reading()).EnumerateObject().Select(p => p.Name).ToArray();

        Assert.Equal(MeterEntities.All.Select(e => e.Key), keys);
        Assert.Equal(keys.Length, keys.Distinct().Count());
    }

    [Fact]
    public void EmptyReading_IsAllNull_NeverZero()
    {
        var state = State(Reading());

        Assert.All(state.EnumerateObject(), p => Assert.Equal(JsonValueKind.Null, p.Value.ValueKind));
    }

    [Fact]
    public void Power_IsPublishedInWholeWatts()
    {
        var state = State(Reading(ElectricityReading.Empty with
        {
            PowerDelivered = PowerValue.FromKilowatts(0.524m),
            PowerReturned = PowerValue.FromKilowatts(1.2345m), // 1234.5 W rounds away from zero
            PowerDeliveredCurrentAvg = PowerValue.FromKilowatts(12m),
            PhaseL2 = ElectricityPhase.Empty with { PowerDelivered = PowerValue.FromKilowatts(0.0004m) },
        }));

        Assert.Equal("524", state.GetProperty("power_delivered").GetRawText());
        Assert.Equal("1235", state.GetProperty("power_returned").GetRawText());
        Assert.Equal("12000", state.GetProperty("power_delivered_current_avg").GetRawText());
        Assert.Equal("0", state.GetProperty("power_delivered_l2").GetRawText());
    }

    [Fact]
    public void Values_AreRounded_WithoutTrailingZeros()
    {
        var state = State(Reading(
            ElectricityReading.Empty with
            {
                EnergyDeliveredTariff1 = EnergyValue.FromKilowattHours(1.50000m),
                EnergyDeliveredTariff2 = EnergyValue.FromKilowattHours(2.0004m),
                EnergyReturnedTariff1 = EnergyValue.FromKilowattHours(123456.7895m),
                PhaseL1 = new ElectricityPhase(null, null, VoltageValue.FromVolts(230.04m), CurrentValue.FromAmperes(2.725m)),
                PhaseL2 = new ElectricityPhase(null, null, VoltageValue.FromVolts(230.05m), CurrentValue.FromAmperes(10.000m)),
                FuseThreshold = CurrentValue.FromAmperes(63.0m),
            },
            new GasReading(3, null, 1, GasVolume.FromCubicMeters(12.3400m), null),
            new WaterReading(7, null, WaterVolume.FromCubicMeters(0.0005m), null)));

        Assert.Equal("1.5", state.GetProperty("energy_delivered_tariff1").GetRawText());
        Assert.Equal("2", state.GetProperty("energy_delivered_tariff2").GetRawText());
        Assert.Equal("123456.79", state.GetProperty("energy_returned_tariff1").GetRawText());
        Assert.Equal("230", state.GetProperty("voltage_l1").GetRawText());
        Assert.Equal("2.73", state.GetProperty("current_l1").GetRawText());
        Assert.Equal("230.1", state.GetProperty("voltage_l2").GetRawText());
        Assert.Equal("10", state.GetProperty("current_l2").GetRawText());
        Assert.Equal("63", state.GetProperty("fuse_threshold").GetRawText());
        Assert.Equal("12.34", state.GetProperty("gas_delivered").GetRawText());
        Assert.Equal("0.001", state.GetProperty("water_delivered").GetRawText());
    }

    [Theory]
    [InlineData("nl-BE")]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public void Numbers_UseADecimalPoint_RegardlessOfTheThreadCulture(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            var json = MeterStateBuilder.Build(TelegramMappingTests.Parse(TelegramMappingTests.SampleTelegram));

            Assert.Contains("\"voltage_l1\":231.6,", json);
            Assert.Contains("\"energy_delivered_tariff1\":3457.591,", json);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(ElectricityTariff.Tariff1, "tariff1", 1)]
    [InlineData(ElectricityTariff.Tariff2, "tariff2", 2)]
    public void Tariff_IsPublishedAsTextAndAsCode(ElectricityTariff tariff, string text, int code)
    {
        var state = State(Reading(ElectricityReading.Empty with { Tariff = tariff }));

        Assert.Equal(text, state.GetProperty("electricity_tariff").GetString());
        Assert.Equal(code, state.GetProperty("electricity_tariff_code").GetInt32());
    }

    [Fact]
    public void UnknownTariff_IsNullInBothKeys_NotZero()
    {
        var state = State(Reading(ElectricityReading.Empty with { Tariff = ElectricityTariff.Unknown }));

        Assert.Equal(JsonValueKind.Null, state.GetProperty("electricity_tariff").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("electricity_tariff_code").ValueKind);
    }

    [Theory]
    [InlineData(ElectricityBreakerState.Disconnected, "disconnected", 0)]
    [InlineData(ElectricityBreakerState.Connected, "connected", 1)]
    [InlineData(ElectricityBreakerState.ReadyForReconnection, "ready_for_reconnection", 2)]
    public void BreakerState_IsPublishedAsTextAndAsCode(ElectricityBreakerState breaker, string text, int code)
    {
        var state = State(Reading(ElectricityReading.Empty with { BreakerState = breaker }));

        Assert.Equal(text, state.GetProperty("breaker_state").GetString());
        Assert.Equal(code, state.GetProperty("breaker_state_code").GetInt32());
    }

    [Fact]
    public void UnknownBreakerState_IsNullInBothKeys()
    {
        var state = State(Reading());

        Assert.Equal(JsonValueKind.Null, state.GetProperty("breaker_state").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("breaker_state_code").ValueKind);
    }

    [Fact]
    public void EnumerationTexts_AreAmongTheDeclaredOptions()
    {
        foreach (var tariff in Enum.GetValues<ElectricityTariff>().Where(t => t != ElectricityTariff.Unknown))
        {
            var text = State(Reading(ElectricityReading.Empty with { Tariff = tariff })).GetProperty("electricity_tariff").GetString();
            Assert.Contains(text, MeterEntities.TariffOptions);
        }

        foreach (var breaker in Enum.GetValues<ElectricityBreakerState>().Where(b => b != ElectricityBreakerState.Unknown))
        {
            var text = State(Reading(ElectricityReading.Empty with { BreakerState = breaker })).GetProperty("breaker_state").GetString();
            Assert.Contains(text, MeterEntities.BreakerStateOptions);
        }
    }

    [Fact]
    public void NoGasMeter_GivesNullForGasAndValve()
    {
        var state = State(Reading());

        Assert.Equal(JsonValueKind.Null, state.GetProperty("gas_delivered").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("gas_valve_open").ValueKind);
    }

    [Theory]
    [InlineData(1, JsonValueKind.True)]
    [InlineData(0, JsonValueKind.False)]
    [InlineData(2, JsonValueKind.False)]
    public void GasValve_IsAJsonBoolean(int position, JsonValueKind expected)
    {
        var state = State(Reading(gas: new GasReading(3, null, position, null, null)));

        Assert.Equal(expected, state.GetProperty("gas_valve_open").ValueKind);
    }

    [Fact]
    public void Counters_AreIntegers()
    {
        var state = State(Reading(ElectricityReading.Empty with
        {
            PowerFailuresCount = 7,
            LongPowerFailuresCount = 3,
            PhaseL1 = ElectricityPhase.Empty with { VoltageSags = 2, VoltageSwells = 1 },
        }));

        Assert.Equal("7", state.GetProperty("power_failures_count").GetRawText());
        Assert.Equal("3", state.GetProperty("long_power_failures_count").GetRawText());
        Assert.Equal("2", state.GetProperty("voltage_sags_l1").GetRawText());
        Assert.Equal("1", state.GetProperty("voltage_swells_l1").GetRawText());
    }

    [Fact]
    public void PeakTimestamp_IsIso8601WithOffset()
    {
        var state = State(Reading(ElectricityReading.Empty with
        {
            PowerDeliveredMaxRunningMonthTimestamp = new DateTimeOffset(2026, 7, 3, 9, 15, 0, TimeSpan.FromHours(2)),
        }));

        Assert.Equal("2026-07-03T09:15:00+02:00", state.GetProperty("power_delivered_max_running_month_timestamp").GetString());
    }

    [Fact]
    public void TwoReadingsThatDifferOnlyInTheirTimestamp_GiveIdenticalComparableJson()
    {
        var electricity = ElectricityReading.Empty with { PowerDelivered = PowerValue.FromKilowatts(0.5m) };
        var first = Reading(electricity, timestamp: new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
        var second = Reading(electricity, timestamp: new DateTimeOffset(2026, 12, 22, 12, 0, 1, TimeSpan.Zero));

        Assert.Equal(MeterStateBuilder.BuildComparable(first), MeterStateBuilder.BuildComparable(second));
        Assert.NotEqual(MeterStateBuilder.Build(first), MeterStateBuilder.Build(second));
    }

    [Fact]
    public void ComparableJson_IsTheStateWithoutTheVolatileKeys()
    {
        var reading = TelegramMappingTests.Parse(TelegramMappingTests.SampleTelegram);

        var published = JsonDocument.Parse(MeterStateBuilder.Build(reading)).RootElement.EnumerateObject().ToArray();
        var comparable = JsonDocument.Parse(MeterStateBuilder.BuildComparable(reading)).RootElement.EnumerateObject().ToArray();

        // The telegram's own timestamp is the only value that differs in every telegram by nature.
        Assert.Equal(["telegram_timestamp"], MeterEntities.All.Where(e => e.Volatile).Select(e => e.Key));
        Assert.Equal(
            published.Where(p => p.Name != "telegram_timestamp").Select(p => (p.Name, p.Value.GetRawText())),
            comparable.Select(p => (p.Name, p.Value.GetRawText())));
    }

    [Fact]
    public void NoiseBelowTheRounding_GivesIdenticalJson()
    {
        var first = Reading(ElectricityReading.Empty with { PowerDelivered = PowerValue.FromKilowatts(0.5001m) });
        var second = Reading(ElectricityReading.Empty with { PowerDelivered = PowerValue.FromKilowatts(0.5003m) });

        Assert.Equal(MeterStateBuilder.Build(first), MeterStateBuilder.Build(second));
    }

    [Fact]
    public void Identity_IsPublishedAsDelivered_TrimmedAndNeverEmpty()
    {
        var state = State(Reading(
            identification: "/TEST5\\1_A", dsmrVersion: 50221, serial: " 1SAG1100057729 ", textMessage: "   ", ean: "541440000000000001",
            timestamp: new DateTimeOffset(2026, 7, 3, 9, 15, 7, TimeSpan.FromHours(2))));

        Assert.Equal("/TEST5\\1_A", state.GetProperty("identification").GetString());
        Assert.Equal("50221", state.GetProperty("dsmr_version").GetRawText());
        Assert.Equal("1SAG1100057729", state.GetProperty("electricity_equipment_id").GetString());
        Assert.Equal("541440000000000001", state.GetProperty("electricity_ean").GetString());
        Assert.Equal("2026-07-03T09:15:07+02:00", state.GetProperty("telegram_timestamp").GetString());

        // A blank text message is what the meter sends when there is none.
        Assert.Equal(JsonValueKind.Null, state.GetProperty("text_message").ValueKind);
    }

    [Fact]
    public void TextMessage_IsPublishedInFull()
    {
        var message = new string('x', 1024);

        var state = State(Reading(textMessage: message));

        // Cutting it to what a Home Assistant state can hold is the value template's job.
        Assert.Equal(message, state.GetProperty("text_message").GetString());
    }

    [Fact]
    public void GasAndWater_SerialEanAndTimeOfTheReading()
    {
        var gasAt = new DateTimeOffset(2026, 12, 22, 12, 5, 0, TimeSpan.FromHours(1));
        var waterAt = new DateTimeOffset(2026, 12, 22, 12, 10, 0, TimeSpan.FromHours(1));

        var state = State(Reading(
            gas: new GasReading(3, "gas-serial", 1, GasVolume.FromCubicMeters(1m), gasAt, "541440000000000002"),
            water: new WaterReading(7, "water-serial", WaterVolume.FromCubicMeters(1m), waterAt, "541440000000000003")));

        Assert.Equal("gas-serial", state.GetProperty("gas_equipment_id").GetString());
        Assert.Equal("541440000000000002", state.GetProperty("gas_ean").GetString());
        Assert.Equal("2026-12-22T12:05:00+01:00", state.GetProperty("gas_delivered_timestamp").GetString());
        Assert.Equal("water-serial", state.GetProperty("water_equipment_id").GetString());
        Assert.Equal("541440000000000003", state.GetProperty("water_ean").GetString());
        Assert.Equal("2026-12-22T12:10:00+01:00", state.GetProperty("water_delivered_timestamp").GetString());
    }

    [Fact]
    public void NewestEntryOfEachList_IsInTheState_WhateverTheOrderTheMeterUses()
    {
        var march = new MonthlyPeakDemand(Local(2026, 4, 1), Local(2026, 3, 10, 18, 15), PowerValue.FromKilowatts(5.980m));
        var april = new MonthlyPeakDemand(Local(2026, 5, 1), Local(2026, 4, 23, 19, 30), PowerValue.FromKilowatts(3.6954m));
        var older = new PowerFailureEvent(Local(2025, 12, 8, 15, 10), TimeSpan.FromSeconds(301));
        var newer = new PowerFailureEvent(Local(2026, 1, 5, 18, 30), TimeSpan.FromSeconds(240));

        // One meter lists the newest month first, another the oldest.
        foreach (var (peaks, failures) in new[]
                 {
                     (new[] { april, march }, new[] { newer, older }),
                     (new[] { march, april }, new[] { older, newer }),
                 })
        {
            var state = State(Reading(ElectricityReading.Empty with { MaxDemandHistory = peaks, PowerFailureLog = failures }));

            Assert.Equal("3695", state.GetProperty("power_delivered_max_last_month").GetRawText());
            Assert.Equal("2026-01-05T18:30:00+02:00", state.GetProperty("last_long_power_failure_timestamp").GetString());
        }
    }

    [Fact]
    public void EmptyLists_GiveNull_NotZero()
    {
        var state = State(Reading(ElectricityReading.Empty with { MaxDemandHistory = [], PowerFailureLog = [] }));

        Assert.Equal(JsonValueKind.Null, state.GetProperty("power_delivered_max_last_month").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("last_long_power_failure_timestamp").ValueKind);
    }

    [Fact]
    public void GridConfigurationAndVirtualRelays_AreAsDelivered()
    {
        var state = State(Reading(ElectricityReading.Empty with
        {
            GridConfiguration = 400,
            VirtualRelays = [new VirtualRelay(1, 1), new VirtualRelay(2, 0), new VirtualRelay(4, 1)],
        }));

        Assert.Equal("400", state.GetProperty("grid_configuration").GetRawText());
        Assert.Equal(JsonValueKind.True, state.GetProperty("virtual_relay1_connected").ValueKind);
        Assert.Equal(JsonValueKind.False, state.GetProperty("virtual_relay2_connected").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("virtual_relay3_connected").ValueKind);
        Assert.Equal(JsonValueKind.True, state.GetProperty("virtual_relay4_connected").ValueKind);
    }

    private static DateTimeOffset Local(int year, int month, int day, int hour = 0, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(2));
}
