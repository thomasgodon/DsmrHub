using DsmrHub.Domain.Events;
using MediatR;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>
/// Hands each reading to <see cref="MqttPublisher"/>, which does all MQTT work on its own background
/// loop. Never touches the network and never throws, so the MQTT output cannot delay a telegram or
/// another output.
/// </summary>
internal sealed class MqttMeterReadingHandler : INotificationHandler<MeterReadingReceived>
{
    private readonly MqttPublisher _publisher;

    public MqttMeterReadingHandler(MqttPublisher publisher)
    {
        _publisher = publisher;
    }

    public Task Handle(MeterReadingReceived notification, CancellationToken cancellationToken)
    {
        _publisher.Offer(notification.Reading);
        return Task.CompletedTask;
    }
}
