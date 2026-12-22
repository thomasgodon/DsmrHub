using DsmrHub.Infrastructure.Mqtt;
using DsmrHub.Infrastructure.Options;
using Xunit;

namespace DsmrHub.Tests;

public class MqttEndpointTests
{
    [Theory]
    [InlineData(null, false, 1883)]
    [InlineData(null, true, 8883)]
    [InlineData(1884, false, 1884)]
    [InlineData(1884, true, 1884)]
    public void EffectivePort_FollowsUseTls_OnlyWhenNoPortIsConfigured(int? port, bool useTls, int expected)
    {
        var options = new MqttOptions { Port = port, UseTls = useTls };

        Assert.Equal(expected, MqttEndpoint.EffectivePort(options));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("LOCALHOST")]
    [InlineData("localhost.")]
    [InlineData("127.0.0.1")]
    [InlineData("127.1.2.3")]
    [InlineData("::1")]
    [InlineData("[::1]")]
    [InlineData("host.docker.internal")]
    [InlineData(" localhost ")]
    public void OwnMachine(string host)
    {
        Assert.True(MqttEndpoint.IsOwnMachine(host));
    }

    [Theory]
    [InlineData("192.168.1.10")]
    [InlineData("10.0.0.2")]
    [InlineData("mqtt.example.com")]
    [InlineData("mqtt.example.lan")]
    [InlineData("mosquitto")] // a compose service name: can also be another machine on the LAN
    [InlineData("localhost.example.com")]
    [InlineData("fe80::1")]
    [InlineData("1")]
    [InlineData("")]
    [InlineData(null)]
    public void NotOwnMachine(string? host)
    {
        Assert.False(MqttEndpoint.IsOwnMachine(host));
    }

    [Theory]
    // password, TLS, host -> warning
    [InlineData("secret", false, "mqtt.example.lan", true)]
    [InlineData("secret", false, "192.168.1.10", true)]
    [InlineData("secret", false, "mosquitto", true)]
    [InlineData("secret", true, "mqtt.example.lan", false)]
    [InlineData("secret", false, "localhost", false)]
    [InlineData("secret", false, "127.0.0.1", false)]
    [InlineData("secret", false, "host.docker.internal", false)]
    [InlineData(null, false, "mqtt.example.lan", false)]
    [InlineData("", false, "mqtt.example.lan", false)]
    public void PlaintextPasswordWarning(string? password, bool useTls, string host, bool expected)
    {
        var options = new MqttOptions { Password = password, UseTls = useTls, Host = host };

        Assert.Equal(expected, MqttEndpoint.SendsPasswordUnencrypted(options));
    }
}
