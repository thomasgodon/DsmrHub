using DsmrHub.Infrastructure.Mqtt;
using Xunit;

namespace DsmrHub.Tests;

public class StatePublishPolicyTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Min = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Heartbeat = TimeSpan.FromMinutes(1);

    private static bool ShouldPublish(string json, string? lastJson, double? secondsSinceLast, bool sourceOnline = true) =>
        StatePublishPolicy.ShouldPublish(
            json,
            lastJson,
            secondsSinceLast is null ? null : T0,
            sourceOnline,
            T0.AddSeconds(secondsSinceLast ?? 0),
            Min,
            Heartbeat);

    [Fact]
    public void FirstPublish_Goes()
    {
        Assert.True(ShouldPublish("{\"a\":1}", null, null));
    }

    [Fact]
    public void Changed_AfterTheMinimumInterval_Goes()
    {
        Assert.True(ShouldPublish("{\"a\":2}", "{\"a\":1}", 1));
        Assert.True(ShouldPublish("{\"a\":2}", "{\"a\":1}", 5));
    }

    [Fact]
    public void Changed_InsideTheMinimumInterval_Waits()
    {
        Assert.False(ShouldPublish("{\"a\":2}", "{\"a\":1}", 0.2));
        Assert.False(ShouldPublish("{\"a\":2}", "{\"a\":1}", 0.999));
    }

    [Fact]
    public void Unchanged_IsNotPublishedAgain_UntilTheHeartbeatIsDue()
    {
        Assert.False(ShouldPublish("{\"a\":1}", "{\"a\":1}", 1));
        Assert.False(ShouldPublish("{\"a\":1}", "{\"a\":1}", 59.9));
        Assert.True(ShouldPublish("{\"a\":1}", "{\"a\":1}", 60));
        Assert.True(ShouldPublish("{\"a\":1}", "{\"a\":1}", 120));
    }

    [Fact]
    public void SourceOffline_NothingGoes_NotEvenTheHeartbeatOrTheFirstPublish()
    {
        Assert.False(ShouldPublish("{\"a\":1}", null, null, sourceOnline: false));
        Assert.False(ShouldPublish("{\"a\":2}", "{\"a\":1}", 5, sourceOnline: false));
        Assert.False(ShouldPublish("{\"a\":1}", "{\"a\":1}", 120, sourceOnline: false));
    }

    [Fact]
    public void WaitForMinInterval_IsWhatIsLeftOfIt()
    {
        Assert.Equal(TimeSpan.Zero, StatePublishPolicy.WaitForMinInterval(null, T0, Min));
        Assert.Equal(TimeSpan.FromMilliseconds(700), StatePublishPolicy.WaitForMinInterval(T0, T0.AddMilliseconds(300), Min));
        Assert.Equal(TimeSpan.Zero, StatePublishPolicy.WaitForMinInterval(T0, T0.AddSeconds(1), Min));
        Assert.Equal(TimeSpan.Zero, StatePublishPolicy.WaitForMinInterval(T0, T0.AddSeconds(30), Min));
    }
}

public class SourceAvailabilityTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OfflineUntilTheFirstReading()
    {
        var availability = new SourceAvailability();

        Assert.False(availability.IsOnline);
        Assert.False(availability.Update(null, T0));
        Assert.False(availability.Update(null, T0.AddMinutes(5)));
        Assert.False(availability.IsOnline);
    }

    [Fact]
    public void OnlineWithTheFirstReading_AndTheChangeIsReportedOnce()
    {
        var availability = new SourceAvailability();

        Assert.True(availability.Update(T0, T0));
        Assert.True(availability.IsOnline);
        Assert.False(availability.Update(T0.AddSeconds(1), T0.AddSeconds(1)));
        Assert.True(availability.IsOnline);
    }

    [Fact]
    public void OfflineTenSecondsAfterTheLastReading_AndTheChangeIsReportedOnce()
    {
        var availability = new SourceAvailability();
        availability.Update(T0, T0);

        Assert.False(availability.Update(T0, T0.AddSeconds(9.9)));
        Assert.True(availability.IsOnline);

        Assert.True(availability.Update(T0, T0.AddSeconds(10)));
        Assert.False(availability.IsOnline);

        Assert.False(availability.Update(T0, T0.AddSeconds(60)));
        Assert.False(availability.IsOnline);
    }

    [Fact]
    public void OnlineAgainWithTheNextReading()
    {
        var availability = new SourceAvailability();
        availability.Update(T0, T0);
        availability.Update(T0, T0.AddSeconds(30));
        Assert.False(availability.IsOnline);

        Assert.True(availability.Update(T0.AddSeconds(31), T0.AddSeconds(31)));
        Assert.True(availability.IsOnline);
    }
}
