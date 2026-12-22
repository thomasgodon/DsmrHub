using System.Text.Json;
using DsmrHub.Application.Dashboard;
using DsmrHub.Domain;
using DsmrHub.Domain.ValueObjects;
using DsmrHub.Infrastructure.Mqtt;
using DsmrHub.Infrastructure.Options;
using Xunit;

namespace DsmrHub.Tests;

/// <summary>What <see cref="MqttPublisher"/> tells the dashboard, driven through the fake connection.</summary>
public class MqttPublisherStatusTests
{
    private readonly FakeMqttConnection _connection = new();
    private readonly FakeTime _time = new();

    private MqttPublisher Create(Action<MqttOptions>? configure = null)
    {
        var options = new MqttOptions { Enabled = true, Host = "mqtt.example.lan", Username = "dsmrhub", Password = "s3cret-pw" };
        configure?.Invoke(options);
        return new MqttPublisher(
            new RecordingLogger<MqttPublisher>(),
            Microsoft.Extensions.Options.Options.Create(options),
            Microsoft.Extensions.Options.Options.Create(new DsmrOptions()),
            _connection,
            _time);
    }

    private static MeterReading Reading() => new(
        "/TEST5\\1_A", 50217, null, ElectricityReading.Empty with { PowerDelivered = PowerValue.FromKilowatts(0.5m) }, GasReading.Empty);

    [Fact]
    public void Disabled()
    {
        IOutputStatusProvider publisher = Create(o => o.Enabled = false);

        var status = publisher.GetStatus();

        Assert.Equal("mqtt", status.Name);
        Assert.Equal("disabled", status.State);
        Assert.False(status.Enabled);
        Assert.False(status.Connected);
        Assert.Null(status.LastPublish);
    }

    [Fact]
    public void NotConfigured()
    {
        var status = Create(o => o.Host = null).GetStatus();

        Assert.Equal("not_configured", status.State);
        Assert.True(status.Enabled);
        Assert.False(status.Connected);
        Assert.Null(status.Host);
        Assert.Null(status.Port);
    }

    [Fact]
    public async Task Connecting_UntilTheBrokerAnswers()
    {
        _connection.OnConnect = _ => throw new InvalidOperationException("connection refused");
        var publisher = Create();

        Assert.Equal("connecting", publisher.GetStatus().State);

        await publisher.PassAsync(CancellationToken.None);

        var status = publisher.GetStatus();
        Assert.Equal("connecting", status.State);
        Assert.True(status.Enabled);
        Assert.False(status.Connected);
        Assert.Equal("mqtt.example.lan", status.Host);
        Assert.Equal(1883, status.Port);
    }

    [Fact]
    public async Task Connected_WithHostPortAndTheTimeOfTheLastStatePublish()
    {
        var publisher = Create(o =>
        {
            o.UseTls = true;
            o.AllowUntrustedCertificates = true;
        });

        await publisher.PassAsync(CancellationToken.None);

        var status = publisher.GetStatus();
        Assert.Equal("connected", status.State);
        Assert.True(status.Enabled);
        Assert.True(status.Connected);
        Assert.Equal("mqtt.example.lan", status.Host);
        Assert.Equal(8883, status.Port);
        Assert.Null(status.LastPublish);

        _time.Advance(TimeSpan.FromSeconds(5));
        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal(_time.Now, publisher.GetStatus().LastPublish);
        Assert.True(publisher.GetStatus().Connected);
    }

    [Fact]
    public async Task BrokerGoesDown_AndComesBack_WithoutAnyTelegram()
    {
        var publisher = Create();
        await publisher.PassAsync(CancellationToken.None);
        Assert.Equal("connected", publisher.GetStatus().State);

        _connection.Drop();
        _connection.OnConnect = _ => throw new InvalidOperationException("connection refused");
        _time.Advance(TimeSpan.FromSeconds(1));
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal("connecting", publisher.GetStatus().State);
        Assert.False(publisher.GetStatus().Connected);

        _connection.OnConnect = null;
        _time.Advance(TimeSpan.FromSeconds(5));
        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal("connected", publisher.GetStatus().State);
    }

    [Fact]
    public async Task FailingPublish_ShowsConnecting()
    {
        var publisher = Create();
        _connection.PublishFailure = new InvalidOperationException("not acknowledged");

        await publisher.PassAsync(CancellationToken.None);

        Assert.Equal("connecting", publisher.GetStatus().State);
    }

    [Fact]
    public async Task TheStatus_NeverCarriesTheUserNameOrThePassword()
    {
        var publisher = Create();
        publisher.Offer(Reading());
        await publisher.PassAsync(CancellationToken.None);

        var json = JsonSerializer.Serialize(new { outputs = new[] { publisher.GetStatus() } }, JsonSerializerOptions.Web);

        Assert.Contains("\"host\":\"mqtt.example.lan\"", json);
        Assert.Contains("\"port\":1883", json);
        Assert.Contains("\"state\":\"connected\"", json);
        Assert.DoesNotContain("s3cret-pw", json);
        Assert.DoesNotContain("dsmrhub\"", json); // the user name
        Assert.DoesNotContain("user", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
    }
}
