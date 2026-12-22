using DsmrHub.Infrastructure.Mqtt;
using Xunit;

namespace DsmrHub.Tests;

public class MqttTopicsTests
{
    [Fact]
    public void DefaultPrefix()
    {
        var topics = new MqttTopics("dsmrhub", "homeassistant");

        Assert.Equal("dsmrhub_meter", topics.DeviceId);
        Assert.Equal("dsmrhub/status", topics.Status);
        Assert.Equal("dsmrhub/meter/availability", topics.Availability);
        Assert.Equal("dsmrhub/meter/state", topics.State);
        Assert.Equal("homeassistant/device/dsmrhub_meter/config", topics.Discovery);
        Assert.Equal("homeassistant/status", topics.DiscoveryStatus);
    }

    [Fact]
    public void CustomPrefixes()
    {
        var topics = new MqttTopics("dsmrhub_test", "ha/discovery");

        Assert.Equal("dsmrhub_test_meter", topics.DeviceId);
        Assert.Equal("dsmrhub_test/status", topics.Status);
        Assert.Equal("dsmrhub_test/meter/availability", topics.Availability);
        Assert.Equal("dsmrhub_test/meter/state", topics.State);
        Assert.Equal("ha/discovery/device/dsmrhub_test_meter/config", topics.Discovery);
        Assert.Equal("ha/discovery/status", topics.DiscoveryStatus);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("dsmr hub")]
    [InlineData("dsmr/hub")]
    [InlineData("dsmrhub#")]
    [InlineData("dsmrhub+")]
    [InlineData("dsmr.hub")]
    [InlineData("dsmrhüb")]
    public void InvalidTopicPrefix_IsRejected(string? prefix)
    {
        Assert.False(MqttTopics.IsValidPrefix(prefix));
        Assert.Throws<ArgumentException>(() => new MqttTopics(prefix!, "homeassistant"));
    }

    [Theory]
    [InlineData("dsmrhub")]
    [InlineData("dsmrhub_test")]
    [InlineData("Meter-2")]
    public void ValidTopicPrefix(string prefix)
    {
        Assert.True(MqttTopics.IsValidPrefix(prefix));
    }

    [Theory]
    [InlineData("")]
    [InlineData("home assistant")]
    [InlineData("homeassistant/#")]
    [InlineData("homeassistant/")]
    [InlineData("/homeassistant")]
    public void InvalidDiscoveryPrefix_IsRejected(string prefix)
    {
        Assert.False(MqttTopics.IsValidDiscoveryPrefix(prefix));
        Assert.Throws<ArgumentException>(() => new MqttTopics("dsmrhub", prefix));
    }
}
