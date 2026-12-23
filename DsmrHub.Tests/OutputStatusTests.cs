using System.Text.Json;
using DsmrHub.Application;
using DsmrHub.Application.Dashboard;
using DsmrHub.Infrastructure;
using DsmrHub.Infrastructure.IotHub;
using DsmrHub.Infrastructure.Knx;
using DsmrHub.Infrastructure.Options;
using DsmrHub.Infrastructure.Udp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DsmrHub.Tests;

/// <summary>
/// What the KNX, UDP and IoT Hub outputs tell the dashboard, and in which order <c>/api/status</c> lists
/// the outputs. None of it needs a gateway, a network or a hub: an output that never got a value to send
/// has made no connection. (MQTT's status has its own tests: <see cref="MqttPublisherStatusTests"/>.)
/// </summary>
public class OutputStatusTests
{
    private static KnxBusPublisher Knx(Action<KnxOptions>? configure = null)
    {
        var options = new KnxOptions { Enabled = true, Host = "knx.example.lan", Port = 3671 };
        configure?.Invoke(options);
        return new KnxBusPublisher(new RecordingLogger<KnxBusPublisher>(), Microsoft.Extensions.Options.Options.Create(options));
    }

    private static UdpOutputStatus Udp(Action<UdpOptions>? configure = null)
    {
        var options = new UdpOptions { Enabled = true, Host = "udp.example.lan" };
        configure?.Invoke(options);
        return new UdpOutputStatus(Microsoft.Extensions.Options.Options.Create(options));
    }

    private static IotHubDevicesService IotHub(params IotDevice[] devices)
        => new(
            new RecordingLogger<IotHubDevicesService>(),
            Microsoft.Extensions.Options.Options.Create(new IotHubOptions { IotDevices = devices.ToList() }));

    private static IotDevice Device(bool enabled) => new()
    {
        Enabled = enabled,
        DeviceId = "device-id-1",
        IdScope = "scope-1",
        PrimaryKey = "primary-key-1",
        SecondaryKey = "secondary-key-1",
        ProvisioningUri = "provisioning.example.com",
    };

    // --- KNX ---

    [Fact]
    public void Knx_SwitchedOff_IsDisabled()
    {
        var status = Knx(o => o.Enabled = false).GetStatus();

        Assert.Equal("knx", status.Name);
        Assert.Equal("KNX", status.Label);
        Assert.Equal("disabled", status.State);
        Assert.False(status.Enabled);
        Assert.False(status.Connected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Knx_OnWithoutAHost_IsNotConfigured(string? host)
    {
        var status = Knx(o => o.Host = host!).GetStatus();

        Assert.Equal("not_configured", status.State);
        Assert.True(status.Enabled);
        Assert.False(status.Connected);
        Assert.Null(status.Host);
        Assert.Null(status.Port);
    }

    [Fact]
    public void Knx_On_IsConnecting_UntilTheTunnelIsUp()
    {
        // The tunnel is opened for the first value: an output that never got one has not connected.
        var status = Knx().GetStatus();

        Assert.Equal("connecting", status.State);
        Assert.True(status.Enabled);
        Assert.False(status.Connected);
        Assert.Equal("knx.example.lan", status.Host);
        Assert.Equal(3671, status.Port);
        Assert.Null(status.LastPublish);
    }

    // --- UDP ---

    [Fact]
    public void Udp_SwitchedOff_IsDisabled()
    {
        var status = Udp(o => o.Enabled = false).GetStatus();

        Assert.Equal("udp", status.Name);
        Assert.Equal("UDP", status.Label);
        Assert.Equal("disabled", status.State);
        Assert.False(status.Enabled);
    }

    [Fact]
    public void Udp_On_IsOn_BecauseThereIsNoConnectionToBeUpOrDown()
    {
        var status = Udp().GetStatus();

        Assert.Equal("on", status.State);
        Assert.True(status.Enabled);
        Assert.False(status.Connected);
        Assert.Equal("udp.example.lan", status.Host);
        Assert.Null(status.Port);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Udp_OnWithoutAHost_IsNotConfigured(string? host)
    {
        var status = Udp(o => o.Host = host!).GetStatus();

        Assert.Equal("not_configured", status.State);
        Assert.True(status.Enabled);
        Assert.Null(status.Host);
    }

    // --- IoT Hub ---

    [Fact]
    public void IotHub_WithoutADevice_IsDisabled()
    {
        var status = IotHub().GetStatus();

        Assert.Equal("iothub", status.Name);
        Assert.Equal("IoT Hub", status.Label);
        Assert.Equal("disabled", status.State);
        Assert.False(status.Enabled);
        Assert.False(status.Connected);
    }

    [Fact]
    public void IotHub_WithOnlyDevicesThatAreOff_IsDisabled()
    {
        var status = IotHub(Device(enabled: false), Device(enabled: false)).GetStatus();

        Assert.Equal("disabled", status.State);
        Assert.False(status.Enabled);
    }

    [Fact]
    public void IotHub_WithADeviceThatIsOn_IsConnecting_UntilEveryDeviceHasAClient()
    {
        // Devices are provisioned on the first reading: none came in, so no device has a client.
        var status = IotHub(Device(enabled: false), Device(enabled: true)).GetStatus();

        Assert.Equal("connecting", status.State);
        Assert.True(status.Enabled);
        Assert.False(status.Connected);
    }

    [Fact]
    public void IotHub_TheStatus_NeverCarriesADeviceIdAScopeOrAKey()
    {
        var json = JsonSerializer.Serialize(IotHub(Device(enabled: true)).GetStatus(), JsonSerializerOptions.Web);

        Assert.DoesNotContain("device-id-1", json);
        Assert.DoesNotContain("scope-1", json);
        Assert.DoesNotContain("primary-key-1", json);
        Assert.DoesNotContain("secondary-key-1", json);
        Assert.DoesNotContain("provisioning.example.com", json);
    }

    // --- all of them, through the real registration ---

    private static ServiceProvider Build(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => (string?)s.Value))
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddApplication();
        services.AddInfrastructure(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void EveryOutput_SaysHowItIsDoing_InTheOrderOfThePills()
    {
        using var provider = Build();

        var outputs = provider.GetServices<IOutputStatusProvider>().Select(output => output.GetStatus()).ToList();

        Assert.Equal(["mqtt", "knx", "udp", "iothub"], outputs.Select(output => output.Name));
        Assert.Equal(["MQTT", "KNX", "UDP", "IoT Hub"], outputs.Select(output => output.Label));
    }

    [Fact]
    public void WithoutAnyConfiguration_OnlyMqttIsOn_SoOnlyMqttGetsAPill()
    {
        using var provider = Build();

        var enabled = provider.GetServices<IOutputStatusProvider>()
            .Select(output => output.GetStatus())
            .Where(status => status.Enabled)
            .ToList();

        var mqtt = Assert.Single(enabled);
        Assert.Equal("mqtt", mqtt.Name);
        Assert.Equal("not_configured", mqtt.State);
    }

    [Fact]
    public void EveryOutputSwitchedOn_EachSaysSo()
    {
        using var provider = Build(
            ("MqttOptions:Host", "mqtt.example.lan"),
            ("KnxOptions:Enabled", "true"),
            ("KnxOptions:Host", "knx.example.lan"),
            ("KnxOptions:Port", "3671"),
            ("UdpOptions:Enabled", "true"),
            ("UdpOptions:Host", "udp.example.lan"),
            ("IotHubOptions:IotDevices:0:Enabled", "true"));

        var states = provider.GetServices<IOutputStatusProvider>()
            .Select(output => output.GetStatus())
            .ToDictionary(status => status.Name, status => status.State);

        // Nothing was started and no reading came in: whatever has a connection is still making it.
        Assert.Equal("connecting", states["mqtt"]);
        Assert.Equal("connecting", states["knx"]);
        Assert.Equal("on", states["udp"]);
        Assert.Equal("connecting", states["iothub"]);
    }

    [Fact]
    public void TheStatusOfTheKnxOutput_IsThatOfThePublisherThatHoldsTheTunnel()
    {
        using var provider = Build(("KnxOptions:Enabled", "true"), ("KnxOptions:Host", "knx.example.lan"));

        var knx = provider.GetServices<IOutputStatusProvider>().OfType<KnxBusPublisher>().Single();

        Assert.Same(provider.GetRequiredService<KnxBusPublisher>(), knx);
    }
}
