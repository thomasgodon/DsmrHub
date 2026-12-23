using DsmrHub.Application;
using DsmrHub.Domain.Events;
using DsmrHub.Infrastructure;
using DsmrHub.Infrastructure.IotHub;
using DsmrHub.Infrastructure.Knx;
using DsmrHub.Infrastructure.Mqtt;
using DsmrHub.Infrastructure.Options;
using DsmrHub.Infrastructure.Udp;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DsmrHub.Tests;

/// <summary>
/// An output whose options section is missing altogether is simply off: the hub starts, takes a
/// reading and nothing throws. Built through the real registration, with an empty configuration.
/// </summary>
public class OutputsWithoutConfigurationTests
{
    private static readonly MeterReadingReceived Notification =
        new(TelegramMappingTests.Parse(TelegramMappingTests.SampleTelegram));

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
    public void EveryOutput_IsRegistered()
    {
        using var provider = Build();

        var handlers = provider.GetServices<INotificationHandler<MeterReadingReceived>>().Select(h => h.GetType()).ToList();

        Assert.Contains(typeof(MqttMeterReadingHandler), handlers);
        Assert.Contains(typeof(KnxMeterReadingHandler), handlers);
        Assert.Contains(typeof(IotHubMeterReadingHandler), handlers);
        Assert.Contains(typeof(UdpMeterReadingHandler), handlers);
    }

    [Fact]
    public async Task NoSectionAtAll_EveryHandlerTakesAReading_WithoutThrowing()
    {
        await using var provider = Build();

        foreach (var handler in provider.GetServices<INotificationHandler<MeterReadingReceived>>())
        {
            var failure = await Record.ExceptionAsync(() => handler.Handle(Notification, CancellationToken.None));

            Assert.True(failure is null, $"{handler.GetType().Name} threw without its options section: {failure}");
        }
    }

    [Fact]
    public async Task NoSectionAtAll_TheBackgroundServicesStartAndStop()
    {
        await using var provider = Build();

        foreach (var service in provider.GetServices<IHostedService>())
        {
            await service.StartAsync(CancellationToken.None);
            await provider.GetRequiredService<IPublisher>().Publish(Notification);
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("MqttOptions")]
    [InlineData("KnxOptions")]
    [InlineData("UdpOptions")]
    [InlineData("IotHubOptions")]
    public async Task OneSectionMissing_TheOthersSwitchedOff_NothingThrows(string missing)
    {
        var settings = new List<(string Key, string Value)>
        {
            ("MqttOptions:Enabled", "false"),
            ("KnxOptions:Enabled", "false"),
            ("KnxOptions:Host", "192.168.0.10"),
            ("KnxOptions:Port", "3671"),
            ("KnxOptions:GroupAddressMapping:PowerDelivered", "1/1/1"),
            ("UdpOptions:Enabled", "false"),
            ("UdpOptions:Host", "192.168.0.255"),
            ("IotHubOptions:IotDevices:0:Enabled", "false"),
        };
        settings.RemoveAll(setting => setting.Key.StartsWith(missing + ":", StringComparison.Ordinal));

        await using var provider = Build(settings.ToArray());

        foreach (var handler in provider.GetServices<INotificationHandler<MeterReadingReceived>>())
        {
            var failure = await Record.ExceptionAsync(() => handler.Handle(Notification, CancellationToken.None));

            Assert.True(failure is null, $"{handler.GetType().Name} threw without {missing}: {failure}");
        }
    }

    [Fact]
    public void IotHubOptions_WithoutASection_HasNoDevices()
    {
        using var provider = Build();

        var options = provider.GetRequiredService<IOptions<IotHubOptions>>().Value;

        Assert.NotNull(options.IotDevices);
        Assert.Empty(options.IotDevices);
    }

    [Fact]
    public void MqttOptions_WithoutASection_IsOnWithoutABroker_AndSaysSoOnTheDashboard()
    {
        using var provider = Build();

        // MQTT is the default output, so it is on; with no host there is nothing to connect to.
        Assert.True(provider.GetRequiredService<IOptions<MqttOptions>>().Value.Enabled);
        Assert.Equal("not_configured", provider.GetRequiredService<MqttPublisher>().GetStatus().State);
    }

    [Fact]
    public void MqttOptions_SwitchedOff_SaysSoOnTheDashboard()
    {
        using var provider = Build(("MqttOptions:Enabled", "false"));

        Assert.False(provider.GetRequiredService<IOptions<MqttOptions>>().Value.Enabled);
        Assert.Equal("disabled", provider.GetRequiredService<MqttPublisher>().GetStatus().State);
    }
}
