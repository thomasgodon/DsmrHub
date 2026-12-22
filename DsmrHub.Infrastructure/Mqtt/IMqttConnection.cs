namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>A message to publish. QoS is 0 or 1.</summary>
internal sealed record MqttMessage(string Topic, string Payload, int Qos, bool Retain);

/// <summary>
/// The seam between the hub's MQTT logic and the MQTT library: everything with logic talks to this, so
/// it can be tested without a broker.
/// </summary>
internal interface IMqttConnection : IAsyncDisposable
{
    bool IsConnected { get; }

    /// <summary>Raised for every message on a subscribed topic, on a thread of the MQTT library.</summary>
    event Action<string, string>? MessageReceived;

    /// <summary>Connects with a clean session and registers <paramref name="will"/> as the last will.</summary>
    Task ConnectAsync(MqttMessage will, CancellationToken cancellationToken);

    Task PublishAsync(MqttMessage message, CancellationToken cancellationToken);

    Task SubscribeAsync(string topic, int qos, CancellationToken cancellationToken);

    /// <summary>A clean disconnect: the broker does not send the will after it.</summary>
    Task DisconnectAsync(CancellationToken cancellationToken);
}

/// <summary>Creates the connection for a validated configuration.</summary>
internal interface IMqttConnectionFactory
{
    IMqttConnection Create(MqttConfiguration configuration);
}
