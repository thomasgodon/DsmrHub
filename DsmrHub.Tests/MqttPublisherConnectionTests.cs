using DsmrHub.Domain;
using DsmrHub.Domain.ValueObjects;
using DsmrHub.Infrastructure.Mqtt;
using DsmrHub.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DsmrHub.Tests;

/// <summary>The connection side of <see cref="MqttPublisher"/>, driven through a fake connection.</summary>
public class MqttPublisherConnectionTests
{
    private static readonly MqttMessage OnlineStatus = new("dsmrhub/status", "online", 1, true);
    private static readonly MqttMessage OfflineStatus = new("dsmrhub/status", "offline", 1, true);

    private readonly FakeMqttConnection _connection = new();
    private readonly FakeTime _time = new();
    private readonly RecordingLogger<MqttPublisher> _logger = new();

    /// <summary>What went to the hub's status topic, in order.</summary>
    private IReadOnlyList<MqttMessage> Statuses => _connection.Published.Where(m => m.Topic == "dsmrhub/status").ToArray();

    private MqttPublisher Create(Action<MqttOptions>? configure = null)
    {
        var options = new MqttOptions { Enabled = true, Host = "localhost" };
        configure?.Invoke(options);
        return new MqttPublisher(
            _logger,
            Microsoft.Extensions.Options.Options.Create(options),
            Microsoft.Extensions.Options.Options.Create(new DsmrOptions()),
            _connection,
            _time);
    }

    private static MeterReading EmptyReading() => new(null, null, null, ElectricityReading.Empty, GasReading.Empty);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (condition() is false)
        {
            Assert.True(DateTime.UtcNow < deadline, "condition was not met in time");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task Connect_SetsTheLastWill_AndPublishesOnline()
    {
        var publisher = Create();

        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal(OfflineStatus, Assert.Single(_connection.Wills));
        Assert.Equal(OnlineStatus, Assert.Single(Statuses));
        Assert.Contains(_logger.Messages(LogLevel.Information), m => m.Contains("Connected to MQTT broker localhost:1883 as dsmrhub"));
    }

    [Fact]
    public async Task ConnectedAndNothingDue_PublishesNothingMore()
    {
        var publisher = Create();
        await publisher.PassAsync(CancellationToken.None);
        var published = _connection.Published.Count;

        _time.Advance(TimeSpan.FromSeconds(1));
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal(1, _connection.ConnectAttempts);
        Assert.Equal(published, _connection.Published.Count);
    }

    [Fact]
    public async Task FailingConnect_IsRetriedWithBackoff_AndLoggedOnce()
    {
        _connection.OnConnect = _ => throw new InvalidOperationException("connection refused");
        var publisher = Create();

        // Attempts happen at 0, then 1, 2, 4, 8, 16, 30, 30 s after the previous one.
        var attemptsAt = new List<double>();
        var start = _time.Now;
        for (var i = 0; i < 200; i++)
        {
            var before = _connection.ConnectAttempts;
            await publisher.PassAsync(CancellationToken.None);
            if (_connection.ConnectAttempts > before) attemptsAt.Add((_time.Now - start).TotalSeconds);
            _time.Advance(TimeSpan.FromMilliseconds(500));
        }

        Assert.Equal([0, 1, 3, 7, 15, 31, 61, 91], attemptsAt);
        Assert.Empty(_connection.Published);

        var warning = Assert.Single(_logger.Messages(LogLevel.Warning));
        Assert.Contains("Could not connect to MQTT broker localhost:1883: connection refused", warning);
    }

    [Fact]
    public async Task BrokerComesBack_ConnectsAndPublishesOnline_AndTheBackoffStartsOver()
    {
        _connection.OnConnect = _ => throw new InvalidOperationException("connection refused");
        var publisher = Create();
        await publisher.PassAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(1));
        await publisher.PassAsync(CancellationToken.None);
        Assert.Equal(2, _connection.ConnectAttempts);

        _connection.OnConnect = null;
        _time.Advance(TimeSpan.FromSeconds(2));
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal(3, _connection.ConnectAttempts);
        Assert.Equal(OnlineStatus, Assert.Single(Statuses));

        // Dropped again: the first retry comes after 1 s, not after 4.
        _connection.Drop();
        await publisher.PassAsync(CancellationToken.None);
        Assert.Equal(3, _connection.ConnectAttempts);

        _time.Advance(TimeSpan.FromSeconds(1));
        await publisher.PassAsync(CancellationToken.None);
        Assert.Equal(4, _connection.ConnectAttempts);
        Assert.Equal([OnlineStatus, OnlineStatus], Statuses);
    }

    [Fact]
    public async Task LostConnection_IsLoggedOnce_AndStatusIsPublishedAgainAfterTheReconnect()
    {
        var publisher = Create();
        await publisher.PassAsync(CancellationToken.None);

        _connection.Drop();
        _connection.OnConnect = _ => throw new InvalidOperationException("connection refused");
        for (var i = 0; i < 20; i++)
        {
            await publisher.PassAsync(CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        var warnings = _logger.Messages(LogLevel.Warning).ToArray();
        Assert.Equal(2, warnings.Length);
        Assert.Contains("lost", warnings[0]);
        Assert.Contains("Could not connect", warnings[1]);

        _connection.OnConnect = null;
        _time.Advance(TimeSpan.FromSeconds(30));
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal([OnlineStatus, OnlineStatus], Statuses);
    }

    [Fact]
    public async Task FailingPublish_DropsTheConnection_AndEverythingIsSentAgainAfterTheReconnect()
    {
        var publisher = Create();
        _connection.PublishFailure = new InvalidOperationException("not acknowledged");

        await publisher.PassAsync(CancellationToken.None);

        Assert.False(_connection.IsConnected);
        Assert.Contains(_logger.Messages(LogLevel.Warning), m => m.Contains("not acknowledged"));

        _connection.PublishFailure = null;
        _time.Advance(TimeSpan.FromSeconds(1));
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal(2, _connection.ConnectAttempts);
        Assert.Equal(OnlineStatus, Assert.Single(Statuses));
    }

    [Fact]
    public async Task Disabled_NeverConnects_AndOfferIsANoOp()
    {
        var publisher = Create(o => o.Enabled = false);

        publisher.Offer(EmptyReading());
        await publisher.PassAsync(CancellationToken.None);
        await publisher.StartAsync(CancellationToken.None);
        await publisher.StopAsync(CancellationToken.None);

        Assert.Equal(0, _connection.Created);
        Assert.Equal(0, _connection.ConnectAttempts);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task EnabledWithoutHost_LogsOneWarning_AndStaysOff()
    {
        var publisher = Create(o => o.Host = null);

        await publisher.StartAsync(CancellationToken.None);
        publisher.Offer(EmptyReading());
        await publisher.PassAsync(CancellationToken.None);
        await publisher.StopAsync(CancellationToken.None);

        // MQTT is on by default, so a hub that does not use it lands here: a warning that says how
        // to switch it off, not an error.
        Assert.Equal(0, _connection.Created);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("MqttOptions__Host", entry.Message);
        Assert.Contains("MqttOptions__Enabled=false", entry.Message);
    }

    [Fact]
    public async Task EnabledWithAWrongOption_LogsOneError_AndStaysOff()
    {
        var publisher = Create(o => o.TopicPrefix = "dsmr/hub");

        await publisher.StartAsync(CancellationToken.None);
        publisher.Offer(EmptyReading());
        await publisher.PassAsync(CancellationToken.None);
        await publisher.StopAsync(CancellationToken.None);

        Assert.Equal(0, _connection.Created);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("TopicPrefix", entry.Message);
    }

    [Fact]
    public async Task Offer_ReturnsAtOnce_WhileTheConnectNeverCompletes()
    {
        var connecting = new TaskCompletionSource();
        _connection.OnConnect = async token =>
        {
            connecting.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        };
        var publisher = Create();

        await publisher.StartAsync(CancellationToken.None);
        await connecting.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var offers = Task.Run(() =>
        {
            for (var i = 0; i < 1000; i++) publisher.Offer(EmptyReading());
        });
        await offers.WaitAsync(TimeSpan.FromSeconds(5));

        await publisher.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(_connection.Published);
    }

    [Fact]
    public async Task Stop_PublishesOffline_ThenDisconnects()
    {
        var publisher = Create();

        await publisher.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => Statuses.Count == 1);
        await publisher.StopAsync(CancellationToken.None);

        Assert.Equal([OnlineStatus, OfflineStatus], Statuses);
        Assert.Equal(OfflineStatus, _connection.Published[^1]);
        Assert.Equal(1, _connection.Disconnects);
        Assert.False(_connection.IsConnected);
        Assert.True(_connection.Disposed);
    }

    [Fact]
    public async Task ThePasswordAppearsInNoLogLine()
    {
        const string password = "s3cret-pw";
        _connection.OnConnect = _ => throw new InvalidOperationException("connection refused");
        var publisher = Create(o =>
        {
            o.Host = "mqtt.example.lan";
            o.Username = "dsmrhub";
            o.Password = password;
        });

        publisher.LogConfiguration();
        await publisher.PassAsync(CancellationToken.None);
        _connection.OnConnect = null;
        _time.Advance(TimeSpan.FromSeconds(1));
        await publisher.PassAsync(CancellationToken.None);

        Assert.NotEmpty(_logger.Entries);
        Assert.Contains(_logger.Messages(LogLevel.Warning), m => m.Contains("unencrypted"));
        Assert.DoesNotContain(_logger.Entries, e => e.Message.Contains(password));
    }
}
