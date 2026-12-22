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
        DateTimeOffset? timestamp = null) =>
        new("/TEST5\\1_A", 50217, timestamp, electricity ?? ElectricityReading.Empty, gas ?? GasReading.Empty, water: water);

    private static JsonElement State(MeterReading reading) =>
        JsonDocument.Parse(MeterStateBuilder.Build(reading)).RootElement;

    [Fact]
    public void SampleTelegram_GivesTheDocumentedState_WithAll38Keys()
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
            "\"fuse_threshold\":999" +
            "}";

        Assert.Equal(expected, json);
        Assert.Equal(38, JsonDocument.Parse(json).RootElement.EnumerateObject().Count());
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
    public void TwoReadingsThatDifferOnlyInTheirTimestamp_GiveIdenticalJson()
    {
        var electricity = ElectricityReading.Empty with { PowerDelivered = PowerValue.FromKilowatts(0.5m) };
        var first = Reading(electricity, timestamp: new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
        var second = Reading(electricity, timestamp: new DateTimeOffset(2026, 12, 22, 12, 0, 1, TimeSpan.Zero));

        Assert.Equal(MeterStateBuilder.Build(first), MeterStateBuilder.Build(second));
    }

    [Fact]
    public void NoiseBelowTheRounding_GivesIdenticalJson()
    {
        var first = Reading(ElectricityReading.Empty with { PowerDelivered = PowerValue.FromKilowatts(0.5001m) });
        var second = Reading(ElectricityReading.Empty with { PowerDelivered = PowerValue.FromKilowatts(0.5003m) });

        Assert.Equal(MeterStateBuilder.Build(first), MeterStateBuilder.Build(second));
    }
}
