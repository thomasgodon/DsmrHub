using DsmrHub.Application.Abstractions;
using DsmrHub.Application.Dashboard;
using DsmrHub.Application.Dashboard.Options;
using DsmrHub.Domain.Events;
using DsmrHub.Infrastructure.Dashboard;
using DsmrHub.Infrastructure.Dsmr;
using DsmrHub.Infrastructure.IotHub;
using DsmrHub.Infrastructure.Knx;
using DsmrHub.Infrastructure.Mqtt;
using DsmrHub.Infrastructure.Options;
using DsmrHub.Infrastructure.Udp;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace DsmrHub.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the infrastructure layer: options, the DSMR parser, the selected telegram source,
    /// and the sink handlers (MQTT, KNX, IoT Hub, UDP) that react to <see cref="MeterReadingReceived"/>.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Options
        services.Configure<DsmrOptions>(configuration.GetSection(nameof(DsmrOptions)));
        services.Configure<MqttOptions>(configuration.GetSection(nameof(MqttOptions)));
        services.Configure<UdpOptions>(configuration.GetSection(nameof(UdpOptions)));
        services.Configure<IotHubOptions>(configuration.GetSection(nameof(IotHubOptions)));
        services.Configure<KnxOptions>(configuration.GetSection(nameof(KnxOptions)));
        services.Configure<DashboardOptions>(configuration.GetSection(nameof(DashboardOptions)));

        // DSMR parsing + telegram source (serial port or simulator, chosen by configuration)
        services.AddSingleton<ITelegramParser, DsmrTelegramParser>();
        services.AddSingleton<IMeterReadingSource>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<DsmrOptions>>().Value;
            return options.UseSimulator
                ? ActivatorUtilities.CreateInstance<SimulatedMeterReadingSource>(sp)
                : ActivatorUtilities.CreateInstance<SerialMeterReadingSource>(sp);
        });
        // The source itself says whether it is connected: both sources are also the status provider.
        services.AddSingleton<ISourceStatusProvider>(sp => (ISourceStatusProvider)sp.GetRequiredService<IMeterReadingSource>());

        // Sinks
        services.AddSingleton<IotHubDevicesService>();
        services.AddSingleton<IIotHubDevicesService>(sp => sp.GetRequiredService<IotHubDevicesService>());

        // MQTT: the handler only hands over the latest reading; the publisher owns the connection to the
        // user's broker and does all MQTT work on its own background loop.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IMqttConnectionFactory, MqttNetConnectionFactory>();
        services.AddSingleton<MqttPublisher>();
        services.AddHostedService(sp => sp.GetRequiredService<MqttPublisher>());
        services.AddSingleton<INotificationHandler<MeterReadingReceived>, MqttMeterReadingHandler>();
        // KNX: the handler only queues values; the publisher writes them on its own background loop.
        services.AddSingleton<KnxBusPublisher>();
        services.AddHostedService(sp => sp.GetRequiredService<KnxBusPublisher>());
        services.AddSingleton<INotificationHandler<MeterReadingReceived>, KnxMeterReadingHandler>();

        // What each output says about itself to the dashboard (/api/status). The order here is the order
        // of the pills: MQTT, KNX, UDP, IoT Hub. The UDP handler is transient and UDP has no connection,
        // so its status is a class of its own.
        services.AddSingleton<IOutputStatusProvider>(sp => sp.GetRequiredService<MqttPublisher>());
        services.AddSingleton<IOutputStatusProvider>(sp => sp.GetRequiredService<KnxBusPublisher>());
        services.AddSingleton<IOutputStatusProvider, UdpOutputStatus>();
        services.AddSingleton<IOutputStatusProvider>(sp => sp.GetRequiredService<IotHubDevicesService>());

        services.AddSingleton<INotificationHandler<MeterReadingReceived>, IotHubMeterReadingHandler>();
        services.AddTransient<INotificationHandler<MeterReadingReceived>, UdpMeterReadingHandler>();
        services.AddSingleton<INotificationHandler<MeterReadingReceived>, MeterReadingDashboardHandler>();

        return services;
    }
}
