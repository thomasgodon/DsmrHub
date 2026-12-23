using DsmrHub.Application.Abstractions;
using DsmrHub.Application.Dashboard;
using DsmrHub.Application.Health;
using DsmrHub.Application.Telegrams;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DsmrHub.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the application layer: MediatR (scanning this assembly, with a notification publisher
    /// that isolates the outputs from each other), the telegram ingestion use case, and the dashboard
    /// snapshot broadcaster.
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly);
            // One failing output never stops another (MediatR's default stops at the first exception).
            cfg.NotificationPublisherType = typeof(IsolatingNotificationPublisher);
        });
        services.AddSingleton<ITelegramIngestionService, TelegramIngestionService>();
        services.AddSingleton<IMeterSnapshotBroadcaster, MeterSnapshotBroadcaster>();

        // Whether the telegram source's loop still moves (GET /health).
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<HubHeartbeat>();

        return services;
    }
}
