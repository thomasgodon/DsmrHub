using System.Text.Json;
using DsmrHub.Domain;
using DsmrHub.Domain.ValueObjects;
using DsmrHub.Infrastructure.Dsmr;
using DsmrHub.Infrastructure.Mqtt;
using Xunit;

namespace DsmrHub.Tests;

public class MeterHistoryBuilderTests
{
    private static MeterReading Reading(ElectricityReading electricity) =>
        new(null, null, null, electricity, GasReading.Empty);

    private static DateTimeOffset Winter(int year, int month, int day, int hour = 0, int minute = 0, int second = 0) =>
        new(year, month, day, hour, minute, second, TimeSpan.FromHours(1));

    [Fact]
    public void MeterWithoutEitherList_HasNoHistory()
    {
        Assert.Null(MeterHistoryBuilder.Build(Reading(ElectricityReading.Empty)));
    }

    [Fact]
    public void SampleTelegram_AnEmptyPeakHistoryAndNoFailureLog()
    {
        var json = MeterHistoryBuilder.Build(TelegramMappingTests.Parse(TelegramMappingTests.SampleTelegram));

        // Not delivered is null, delivered but empty is [].
        Assert.Equal("{\"power_failure_log\":null,\"max_demand_history\":[]}", json);
    }

    [Fact]
    public void BothLists_InTheOrderTheMeterDeliversThem()
    {
        var json = MeterHistoryBuilder.Build(Reading(ElectricityReading.Empty with
        {
            PowerFailureLog =
            [
                new PowerFailureEvent(Winter(2023, 12, 20, 11, 40, 23), TimeSpan.FromSeconds(3540)),
                new PowerFailureEvent(Winter(2024, 1, 5, 18, 30, 12), TimeSpan.FromSeconds(180)),
            ],
            MaxDemandHistory =
            [
                new MonthlyPeakDemand(Winter(2024, 2, 1), Winter(2024, 1, 17, 18, 15), PowerValue.FromKilowatts(4.329m)),
                new MonthlyPeakDemand(Winter(2024, 1, 1), Winter(2023, 12, 9, 7, 30), PowerValue.FromKilowatts(5.6715m)),
            ],
        }));

        const string expected =
            "{" +
            "\"power_failure_log\":[" +
            "{\"end\":\"2023-12-20T11:40:23+01:00\",\"duration\":3540}," +
            "{\"end\":\"2024-01-05T18:30:12+01:00\",\"duration\":180}" +
            "]," +
            "\"max_demand_history\":[" +
            "{\"period_end\":\"2024-02-01T00:00:00+01:00\",\"peak_timestamp\":\"2024-01-17T18:15:00+01:00\",\"peak\":4329}," +
            "{\"period_end\":\"2024-01-01T00:00:00+01:00\",\"peak_timestamp\":\"2023-12-09T07:30:00+01:00\",\"peak\":5672}" +
            "]" +
            "}";

        Assert.Equal(expected, json);
    }

    [Fact]
    public void TwoReadingsWithTheSameLists_GiveIdenticalJson()
    {
        ElectricityReading With(decimal kilowatts) => ElectricityReading.Empty with
        {
            PowerDelivered = PowerValue.FromKilowatts(kilowatts),
            MaxDemandHistory = [new MonthlyPeakDemand(Winter(2024, 2, 1), Winter(2024, 1, 17, 18, 15), PowerValue.FromKilowatts(4.329m))],
        };

        Assert.Equal(MeterHistoryBuilder.Build(Reading(With(0.5m))), MeterHistoryBuilder.Build(Reading(With(0.9m))));
    }

    [Fact]
    public void TheSimulator_DeliversBothLists_AndTheyStayTheSameFromTelegramToTelegram()
    {
        var generator = new SyntheticTelegramGenerator();
        var parser = new DsmrTelegramParser();
        Assert.True(parser.TryParse(generator.Next(), out var first));
        Assert.True(parser.TryParse(generator.Next(), out var second));

        var history = JsonDocument.Parse(MeterHistoryBuilder.Build(first!)!).RootElement;

        Assert.Equal(2, history.GetProperty("power_failure_log").GetArrayLength());
        Assert.Equal(3, history.GetProperty("max_demand_history").GetArrayLength());
        Assert.Equal(MeterHistoryBuilder.Build(first!), MeterHistoryBuilder.Build(second!));

        // As on a real meter: a month is stamped when it is closed, and its peak lies before that.
        foreach (var month in history.GetProperty("max_demand_history").EnumerateArray())
        {
            var closed = month.GetProperty("period_end").GetDateTimeOffset();
            var peak = month.GetProperty("peak_timestamp").GetDateTimeOffset();
            Assert.True(peak < closed && peak > closed.AddMonths(-1).AddDays(-1), $"peak {peak} is not in the month closed at {closed}");
        }
    }
}
