using DsmrHub.Domain;
using DsmrHub.Domain.ValueObjects;
using DsmrHub.Infrastructure.Mqtt;
using Xunit;

namespace DsmrHub.Tests;

public class ReconnectBackoffTests
{
    [Fact]
    public void Sequence_DoublesUpToTheCap()
    {
        var backoff = new ReconnectBackoff();

        var waits = Enumerable.Range(0, 8).Select(_ => backoff.Next().TotalSeconds).ToArray();

        Assert.Equal([1, 2, 4, 8, 16, 30, 30, 30], waits);
    }

    [Fact]
    public void Reset_StartsAtOneSecondAgain()
    {
        var backoff = new ReconnectBackoff();
        backoff.Next();
        backoff.Next();
        backoff.Next();

        backoff.Reset();

        Assert.Equal(TimeSpan.FromSeconds(1), backoff.Next());
        Assert.Equal(TimeSpan.FromSeconds(2), backoff.Next());
    }
}

public class LatestReadingSlotTests
{
    private static MeterReading Reading(string id) => new(id, null, null, ElectricityReading.Empty, GasReading.Empty);

    [Fact]
    public void NewerReading_ReplacesAnOlderOne()
    {
        var slot = new LatestReadingSlot();
        var t0 = DateTimeOffset.UnixEpoch;

        slot.Offer(Reading("old"), t0);
        slot.Offer(Reading("new"), t0.AddSeconds(1));

        var taken = slot.Take();
        Assert.Equal("new", taken!.Reading.Identification);
        Assert.Equal(t0.AddSeconds(1), taken.ReceivedAt);
    }

    [Fact]
    public void Take_EmptiesTheSlot()
    {
        var slot = new LatestReadingSlot();
        slot.Offer(Reading("only"), DateTimeOffset.UnixEpoch);

        Assert.NotNull(slot.Take());
        Assert.Null(slot.Take());
    }

    [Fact]
    public void EmptySlot_GivesNothing()
    {
        Assert.Null(new LatestReadingSlot().Take());
    }
}
