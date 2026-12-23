using System.Text.Json;
using DsmrHub.Domain;
using DsmrHub.Domain.ValueObjects;
using DsmrHub.Infrastructure.Mqtt;
using DsmrHub.Infrastructure.Options;
using Xunit;

namespace DsmrHub.Tests;

/// <summary>When <see cref="MqttPublisher"/> sends Home Assistant discovery, and what follows it.</summary>
public class MqttPublisherDiscoveryTests
{
    private const string Status = "dsmrhub/status";
    private const string Availability = "dsmrhub/meter/availability";
    private const string State = "dsmrhub/meter/state";
    private const string History = "dsmrhub/meter/history";
    private const string Discovery = "homeassistant/device/dsmrhub_meter/config";
    private const string Birth = "homeassistant/status";

    private static readonly TimeSpan BirthDelay = TimeSpan.FromSeconds(3);

    private readonly FakeMqttConnection _connection = new();
    private readonly FakeTime _time = new();

    private MqttPublisher Create(Action<MqttOptions>? configure = null)
    {
        var options = new MqttOptions { Enabled = true, Host = "localhost" };
        configure?.Invoke(options);
        return new MqttPublisher(
            new RecordingLogger<MqttPublisher>(),
            Microsoft.Extensions.Options.Options.Create(options),
            Microsoft.Extensions.Options.Options.Create(new DsmrOptions()),
            _connection,
            _time,
            version: "9.9.9",
            birthDelay: () => BirthDelay);
    }

    private static MeterReading Reading(decimal kilowatts = 0.5m, GasReading? gas = null, string? serial = "SERIAL-1") => new(
        "/TEST5\\1_A",
        50217,
        null,
        ElectricityReading.Empty with { PowerDelivered = PowerValue.FromKilowatts(kilowatts) },
        gas ?? GasReading.Empty,
        electricityEquipmentId: serial);

    private static GasReading Gas() => new(3, "gas-serial", 1, GasVolume.FromCubicMeters(10m), null);

    private IReadOnlyList<MqttMessage> Sent(string topic) => _connection.Published.Where(m => m.Topic == topic).ToArray();

    private static JsonElement Json(MqttMessage message) => JsonDocument.Parse(message.Payload).RootElement;

    [Fact]
    public async Task NothingIsAnnounced_BeforeTheFirstReading()
    {
        var publisher = Create();

        await publisher.PassAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(30));
        await publisher.PassAsync(CancellationToken.None);

        Assert.Empty(Sent(Discovery));
        Assert.Equal([Status, Availability], _connection.PublishedTopics);
    }

    [Fact]
    public async Task FirstReading_SendsDiscovery_FollowedByStatus_Availability_State()
    {
        var publisher = Create();
        await publisher.PassAsync(CancellationToken.None);
        _connection.ClearPublished();

        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal([Discovery, Status, Availability, State], _connection.PublishedTopics);

        var discovery = _connection.Published[0];
        Assert.Equal(1, discovery.Qos);
        Assert.False(discovery.Retain);
        Assert.Equal("9.9.9", Json(discovery).GetProperty("o").GetProperty("sw").GetString());
        Assert.Equal("SERIAL-1", Json(discovery).GetProperty("dev").GetProperty("sn").GetString());
        Assert.Equal("/TEST5\\1_A", Json(discovery).GetProperty("dev").GetProperty("mdl").GetString());
        Assert.Equal(
            ["power_delivered", "identification", "electricity_equipment_id", "dsmr_version"],
            Json(discovery).GetProperty("cmps").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task AfterADiscovery_TheHistoryIsSentAgainToo_ForTheEntitiesThatShowIt()
    {
        var publisher = Create();
        var reading = new MeterReading(
            "/TEST5\\1_A",
            50217,
            null,
            ElectricityReading.Empty with
            {
                PowerDelivered = PowerValue.FromKilowatts(0.5m),
                MaxDemandHistory = [new MonthlyPeakDemand(_time.Now, _time.Now, PowerValue.FromKilowatts(3m))],
            },
            GasReading.Empty);

        publisher.Offer(reading);
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal([Status, Discovery, Availability, State, History], _connection.PublishedTopics);
        _connection.ClearPublished();

        // Home Assistant restarts: the history is unchanged, but it goes out again after the discovery.
        _connection.Receive(Birth, "online");
        await publisher.PassAsync(CancellationToken.None);
        _time.Advance(BirthDelay);
        publisher.Offer(reading);
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal([Discovery, Status, Availability, State, History], _connection.PublishedTopics);
    }

    [Fact]
    public async Task AfterAConnect_TheOrderIs_Status_Discovery_Availability_State()
    {
        var publisher = Create();

        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal([Status, Discovery, Availability, State], _connection.PublishedTopics);
    }

    [Fact]
    public async Task AfterAReconnect_TheOrderIs_Status_Discovery_Availability_State()
    {
        var publisher = Create();
        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);
        _connection.ClearPublished();

        _connection.Drop();
        await publisher.PassAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(1));
        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal([Status, Discovery, Availability, State], _connection.PublishedTopics);
    }

    [Fact]
    public async Task SubscribesToTheBirthMessage_AfterEveryConnect()
    {
        var publisher = Create();
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal((Birth, 1), Assert.Single(_connection.Subscriptions));

        _connection.Drop();
        await publisher.PassAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(1));
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal([(Birth, 1), (Birth, 1)], _connection.Subscriptions);
    }

    [Fact]
    public async Task BirthMessage_ResendsDiscoveryAfterTheDelay_FollowedByStatus_Availability_State()
    {
        var publisher = Create();
        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);
        _connection.ClearPublished();

        _connection.Receive(Birth, "online");
        var wait = await publisher.PassAsync(CancellationToken.None);

        // Not at once: a random 1 to 5 s later (3 s in this test), and the loop is told when.
        Assert.Empty(_connection.Published);
        Assert.Equal(MqttPublisher.Tick, wait);

        _time.Advance(TimeSpan.FromSeconds(2.5));
        wait = await publisher.PassAsync(CancellationToken.None);
        Assert.Empty(_connection.Published);
        Assert.Equal(TimeSpan.FromSeconds(0.5), wait);

        _time.Advance(TimeSpan.FromSeconds(0.5));
        await publisher.PassAsync(CancellationToken.None);

        // The source went silent meanwhile (no reading for 3 s is still online): the state follows.
        Assert.Equal([Discovery, Status, Availability, State], _connection.PublishedTopics);
    }

    [Fact]
    public async Task BirthMessage_WithTheSourceOffline_ResendsDiscovery_WithoutState()
    {
        var publisher = Create();
        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(30));
        await publisher.PassAsync(CancellationToken.None);
        _connection.ClearPublished();

        _connection.Receive(Birth, "online");
        await publisher.PassAsync(CancellationToken.None);
        _time.Advance(BirthDelay);
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal([Discovery, Status, Availability], _connection.PublishedTopics);
        Assert.Equal("offline", _connection.Published[2].Payload);
    }

    [Theory]
    [InlineData("homeassistant/status", "offline")]
    [InlineData("homeassistant/status", "")]
    [InlineData("some/other/topic", "online")]
    public async Task OtherMessages_DoNothing(string topic, string payload)
    {
        var publisher = Create();
        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);
        _connection.ClearPublished();

        _connection.Receive(topic, payload);
        for (var i = 0; i < 10; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            publisher.Offer(Reading());
            await publisher.PassAsync(CancellationToken.None);
        }

        Assert.Empty(Sent(Discovery));
    }

    [Fact]
    public async Task ValueThatAppearsLater_SendsDiscoveryAgain_WithTheNewEntities()
    {
        var publisher = Create();
        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);
        _connection.ClearPublished();

        // The same values again: nothing new to announce.
        _time.Advance(TimeSpan.FromSeconds(1));
        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);
        Assert.Empty(Sent(Discovery));

        // A gas meter is added.
        _time.Advance(TimeSpan.FromSeconds(1));
        publisher.Offer(Reading(gas: Gas()));
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal([Discovery, Status, Availability, State], _connection.PublishedTopics);
        Assert.Equal(
            ["power_delivered", "gas_delivered", "gas_valve_open", "gas_equipment_id", "identification", "electricity_equipment_id", "dsmr_version"],
            Json(_connection.Published[0]).GetProperty("cmps").EnumerateObject().Select(p => p.Name));

        // The gas meter goes away again: the entities stay announced, no new discovery.
        _connection.ClearPublished();
        _time.Advance(TimeSpan.FromSeconds(1));
        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);
        Assert.Empty(Sent(Discovery));
    }

    [Fact]
    public async Task ChangedDeviceInformation_SendsDiscoveryAgain_ButAMissingFieldDoesNot()
    {
        var publisher = Create();
        publisher.Offer(Reading(serial: "SERIAL-1"));
        await publisher.PassAsync(CancellationToken.None);
        _connection.ClearPublished();

        _time.Advance(TimeSpan.FromSeconds(1));
        publisher.Offer(Reading(serial: null));
        await publisher.PassAsync(CancellationToken.None);
        Assert.Empty(Sent(Discovery));

        _time.Advance(TimeSpan.FromSeconds(1));
        publisher.Offer(Reading(serial: "SERIAL-2"));
        await publisher.PassAsync(CancellationToken.None);

        var discovery = Assert.Single(Sent(Discovery));
        Assert.Equal("SERIAL-2", Json(discovery).GetProperty("dev").GetProperty("sn").GetString());
    }

    [Fact]
    public async Task ReadingWithoutAnyValue_AnnouncesNothingYet()
    {
        var publisher = Create();
        var empty = new MeterReading(null, null, null, ElectricityReading.Empty, GasReading.Empty);

        publisher.Offer(empty);
        await publisher.PassAsync(CancellationToken.None);

        Assert.Empty(Sent(Discovery));

        _time.Advance(TimeSpan.FromSeconds(1));
        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);

        Assert.Single(Sent(Discovery));
    }

    [Fact]
    public async Task DiscoveryDisabled_NoDiscoveryAndNoSubscription_ButStatusAvailabilityAndState()
    {
        var publisher = Create(o => o.DiscoveryEnabled = false);

        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);
        _connection.Receive(Birth, "online");
        _time.Advance(TimeSpan.FromSeconds(10));
        publisher.Offer(Reading(0.6m));
        await publisher.PassAsync(CancellationToken.None);

        Assert.Empty(_connection.Subscriptions);
        Assert.Empty(Sent(Discovery));
        Assert.Equal([Status, Availability, State, State], _connection.PublishedTopics);
    }

    [Fact]
    public async Task CustomPrefixes_AreUsedForTheDiscoveryTopicAndTheSubscription()
    {
        var publisher = Create(o =>
        {
            o.TopicPrefix = "dsmrhub_test";
            o.DiscoveryPrefix = "ha";
        });

        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal(("ha/status", 1), Assert.Single(_connection.Subscriptions));
        Assert.Equal(
            ["dsmrhub_test/status", "ha/device/dsmrhub_test_meter/config", "dsmrhub_test/meter/availability", "dsmrhub_test/meter/state"],
            _connection.PublishedTopics);
    }
}
