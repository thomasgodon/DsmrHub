using DsmrHub.Domain;
using DsmrHub.Domain.ValueObjects;
using DsmrHub.Infrastructure.Mqtt;
using DsmrHub.Infrastructure.Options;
using Xunit;

namespace DsmrHub.Tests;

/// <summary>State topic and source availability, as <see cref="MqttPublisher"/> sends them to a fake connection.</summary>
public class MqttPublisherStateTests
{
    private const string Status = "dsmrhub/status";
    private const string Availability = "dsmrhub/meter/availability";
    private const string State = "dsmrhub/meter/state";
    private const string History = "dsmrhub/meter/history";

    private readonly FakeMqttConnection _connection = new();
    private readonly FakeTime _time = new();
    private readonly MqttPublisher _publisher;

    public MqttPublisherStateTests()
    {
        // Discovery has its own tests; here it would only add messages.
        var options = new MqttOptions { Enabled = true, Host = "localhost", DiscoveryEnabled = false };
        _publisher = new MqttPublisher(
            new RecordingLogger<MqttPublisher>(),
            Microsoft.Extensions.Options.Options.Create(options),
            Microsoft.Extensions.Options.Options.Create(new DsmrOptions()),
            _connection,
            _time);
    }

    private static MeterReading Reading(decimal kilowatts, DateTimeOffset? timestamp = null) => new(
        "/TEST5\\1_A",
        50217,
        timestamp,
        ElectricityReading.Empty with { PowerDelivered = PowerValue.FromKilowatts(kilowatts) },
        GasReading.Empty);

    private Task<TimeSpan> Pass() => _publisher.PassAsync(CancellationToken.None);

    private async Task OfferAndPass(decimal kilowatts)
    {
        _publisher.Offer(Reading(kilowatts));
        await Pass();
    }

    private IReadOnlyList<MqttMessage> Sent(string topic) => _connection.Published.Where(m => m.Topic == topic).ToArray();

    private static string Power(MqttMessage state) =>
        System.Text.Json.JsonDocument.Parse(state.Payload).RootElement.GetProperty("power_delivered").GetRawText();

    private static string? TelegramTimestamp(MqttMessage state) =>
        System.Text.Json.JsonDocument.Parse(state.Payload).RootElement.GetProperty("telegram_timestamp").GetString();

    /// <summary>A reading that carries a peak history of one month.</summary>
    private static MeterReading WithHistory(decimal kilowatts, decimal peakKilowatts) => new(
        "/TEST5\\1_A",
        50217,
        null,
        ElectricityReading.Empty with
        {
            PowerDelivered = PowerValue.FromKilowatts(kilowatts),
            MaxDemandHistory =
            [
                new MonthlyPeakDemand(
                    new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(1)),
                    new DateTimeOffset(2026, 11, 17, 18, 15, 0, TimeSpan.FromHours(1)),
                    PowerValue.FromKilowatts(peakKilowatts)),
            ],
        },
        GasReading.Empty);

    [Fact]
    public async Task AfterAConnect_WithTheSourceOnline_Status_Availability_State()
    {
        await OfferAndPass(0.5m);

        Assert.Equal([Status, Availability, State], _connection.PublishedTopics);
        Assert.Equal(new MqttMessage(Status, "online", 1, true), _connection.Published[0]);
        Assert.Equal(new MqttMessage(Availability, "online", 1, true), _connection.Published[1]);

        var state = _connection.Published[2];
        Assert.Equal(0, state.Qos);
        Assert.True(state.Retain);
        Assert.Equal(MeterStateBuilder.Build(Reading(0.5m)), state.Payload);
    }

    [Fact]
    public async Task AfterAConnect_WithTheSourceOffline_Status_Availability_AndNoState()
    {
        await Pass();

        Assert.Equal([Status, Availability], _connection.PublishedTopics);
        Assert.Equal(new MqttMessage(Availability, "offline", 1, true), _connection.Published[1]);
    }

    [Fact]
    public async Task FirstReading_MakesTheSourceOnline_AndTheStateFollowsAtOnce()
    {
        await Pass();
        _connection.ClearPublished();

        await OfferAndPass(0.5m);

        Assert.Equal([Availability, State], _connection.PublishedTopics);
        Assert.Equal("online", _connection.Published[0].Payload);
    }

    [Fact]
    public async Task UnchangedReading_IsNotPublishedAgain_UntilTheHeartbeat()
    {
        await OfferAndPass(0.5m);
        _connection.ClearPublished();

        for (var second = 1; second < 60; second++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            await OfferAndPass(0.5m);
        }

        Assert.Empty(_connection.Published);

        _time.Advance(TimeSpan.FromSeconds(1));
        await OfferAndPass(0.5m);

        Assert.Equal([State], _connection.PublishedTopics);
    }

    [Fact]
    public async Task ChangedReading_IsPublishedEverySecond()
    {
        await OfferAndPass(0.5m);

        _time.Advance(TimeSpan.FromSeconds(1));
        await OfferAndPass(0.6m);
        _time.Advance(TimeSpan.FromSeconds(1));
        await OfferAndPass(0.7m);

        Assert.Equal(["500", "600", "700"], Sent(State).Select(Power));
    }

    [Fact]
    public async Task TwoChangesInsideTheMinimumInterval_GiveOnePublish_WithTheNewerValues()
    {
        await OfferAndPass(0.5m);

        _time.Advance(TimeSpan.FromMilliseconds(300));
        _publisher.Offer(Reading(0.6m));
        var wait = await Pass();

        // Not yet, and the loop is told to come back exactly when the interval allows it.
        Assert.Single(Sent(State));
        Assert.Equal(TimeSpan.FromMilliseconds(700), wait);

        _time.Advance(TimeSpan.FromMilliseconds(300));
        _publisher.Offer(Reading(0.7m));
        await Pass();
        Assert.Single(Sent(State));

        _time.Advance(TimeSpan.FromMilliseconds(400));
        await Pass();

        Assert.Equal(["500", "700"], Sent(State).Select(Power));
    }

    [Fact]
    public async Task TelegramsThatDifferOnlyInTheirTimestamp_AreNotPublishedAgain()
    {
        _publisher.Offer(Reading(0.5m, new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero)));
        await Pass();

        _time.Advance(TimeSpan.FromSeconds(1));
        _publisher.Offer(Reading(0.5m, new DateTimeOffset(2026, 12, 22, 12, 0, 1, TimeSpan.Zero)));
        await Pass();

        Assert.Single(Sent(State));
    }

    [Fact]
    public async Task TheHeartbeat_CarriesTheNewestTelegramTimestamp()
    {
        var start = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        _publisher.Offer(Reading(0.5m, start));
        await Pass();

        for (var second = 1; second <= 60; second++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            _publisher.Offer(Reading(0.5m, start.AddSeconds(second)));
            await Pass();
        }

        // Nothing but the timestamp changed, so: the first state and one heartbeat.
        var states = Sent(State);
        Assert.Equal(2, states.Count);
        Assert.Equal(["2026-12-22T12:00:00+00:00", "2026-12-22T12:01:00+00:00"], states.Select(TelegramTimestamp));
    }

    [Fact]
    public async Task WithoutTheLists_NothingGoesToTheHistoryTopic()
    {
        await OfferAndPass(0.5m);
        _time.Advance(TimeSpan.FromMinutes(5));
        await OfferAndPass(0.6m);

        Assert.Empty(Sent(History));
    }

    [Fact]
    public async Task TheLists_GoToTheHistoryTopic_Retained_AfterTheState()
    {
        var reading = WithHistory(0.5m, peakKilowatts: 3m);

        _publisher.Offer(reading);
        await Pass();

        Assert.Equal([Status, Availability, State, History], _connection.PublishedTopics);
        Assert.Equal(new MqttMessage(History, MeterHistoryBuilder.Build(reading)!, 1, true), _connection.Published[3]);
    }

    [Fact]
    public async Task TheHistory_IsSentOnlyWhenItChanged_NotWithEveryState_AndNotWithTheHeartbeat()
    {
        _publisher.Offer(WithHistory(0.5m, peakKilowatts: 3m));
        await Pass();

        // Ten minutes of changing power and heartbeats: the lists are the same.
        for (var second = 1; second <= 600; second++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            _publisher.Offer(WithHistory(0.5m + ((second % 100) * 0.001m), peakKilowatts: 3m));
            await Pass();
        }

        Assert.Single(Sent(History));

        // A month ends: the meter adds it to the list.
        _time.Advance(TimeSpan.FromSeconds(1));
        _publisher.Offer(WithHistory(0.5m, peakKilowatts: 4m));
        await Pass();

        Assert.Equal(2, Sent(History).Count);
        Assert.Contains("\"peak\":4000", Sent(History)[1].Payload);
    }

    [Fact]
    public async Task ATelegramWithoutTheLists_DoesNotTakeBackTheHistory()
    {
        _publisher.Offer(WithHistory(0.5m, peakKilowatts: 3m));
        await Pass();

        _time.Advance(TimeSpan.FromSeconds(1));
        await OfferAndPass(0.6m);

        Assert.Single(Sent(History));
    }

    [Fact]
    public async Task AfterAReconnect_TheHistoryIsSentAgain()
    {
        _publisher.Offer(WithHistory(0.5m, peakKilowatts: 3m));
        await Pass();
        _connection.ClearPublished();

        _connection.Drop();
        await Pass();
        _time.Advance(TimeSpan.FromSeconds(1));
        _publisher.Offer(WithHistory(0.5m, peakKilowatts: 3m));
        await Pass();

        Assert.Equal([Status, Availability, State, History], _connection.PublishedTopics);
    }

    [Fact]
    public async Task WhileTheMeterIsSilent_NothingGoesToTheHistoryTopic()
    {
        _publisher.Offer(WithHistory(0.5m, peakKilowatts: 3m));
        await Pass();
        _time.Advance(TimeSpan.FromSeconds(30));
        await Pass();
        _connection.ClearPublished();

        // A reconnect while the meter is offline: status and availability only.
        _connection.Drop();
        await Pass();
        _time.Advance(TimeSpan.FromSeconds(1));
        await Pass();

        Assert.Equal([Status, Availability], _connection.PublishedTopics);
    }

    [Fact]
    public async Task SilentMeter_GoesOfflineAfterTenSeconds_Once_AndNothingMoreGoesToTheStateTopic()
    {
        await OfferAndPass(0.5m);
        _connection.ClearPublished();

        _time.Advance(TimeSpan.FromSeconds(9));
        await Pass();
        Assert.Empty(_connection.Published);

        _time.Advance(TimeSpan.FromSeconds(1));
        await Pass();
        Assert.Equal(new MqttMessage(Availability, "offline", 1, true), Assert.Single(_connection.Published));

        // Well past the heartbeat: still nothing, the retained state keeps the last values.
        for (var i = 0; i < 180; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            await Pass();
        }

        Assert.Single(_connection.Published);
    }

    [Fact]
    public async Task MeterComesBack_OnlineOnce_AndTheStateIsPublishedAtOnce_AlsoWhenUnchanged()
    {
        await OfferAndPass(0.5m);
        _time.Advance(TimeSpan.FromSeconds(30));
        await Pass();
        _connection.ClearPublished();

        await OfferAndPass(0.5m);

        Assert.Equal([Availability, State], _connection.PublishedTopics);
        Assert.Equal("online", _connection.Published[0].Payload);

        _time.Advance(TimeSpan.FromSeconds(1));
        await OfferAndPass(0.5m);
        Assert.Equal(2, _connection.Published.Count);
    }

    [Fact]
    public async Task AfterAReconnect_EverythingIsSentAgain_InOrder()
    {
        await OfferAndPass(0.5m);
        _connection.ClearPublished();

        _connection.Drop();
        await Pass();
        _time.Advance(TimeSpan.FromSeconds(1));
        await OfferAndPass(0.5m);

        Assert.Equal([Status, Availability, State], _connection.PublishedTopics);
    }

    [Fact]
    public async Task ReadingsKeepTheSourceOnline_WhileTheBrokerIsAway()
    {
        await OfferAndPass(0.5m);
        _connection.Drop();
        _connection.OnConnect = _ => throw new InvalidOperationException("connection refused");

        // 30 s without a broker, the meter keeps delivering.
        for (var i = 0; i < 30; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            await OfferAndPass(0.5m + (i * 0.001m));
        }

        _connection.OnConnect = null;
        _connection.ClearPublished();
        _time.Advance(TimeSpan.FromSeconds(30));
        await OfferAndPass(0.9m);

        Assert.Equal([Status, Availability, State], _connection.PublishedTopics);
        Assert.Equal("online", _connection.Published[1].Payload);
        Assert.Equal("900", Power(_connection.Published[2]));
    }

    [Fact]
    public async Task OnlyTheNewestOfferedReadingIsPublished()
    {
        _publisher.Offer(Reading(0.1m));
        _publisher.Offer(Reading(0.2m));
        _publisher.Offer(Reading(0.3m));
        await Pass();

        Assert.Equal("300", Power(Assert.Single(Sent(State))));
    }
}
