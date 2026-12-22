using System.Text;
using MQTTnet;
using MQTTnet.Protocol;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>
/// Thin adapter over the MQTTnet client. It has no unit tests (it needs a broker), so it holds no
/// logic: what to publish and when is decided in <see cref="MqttPublisher"/>, whether a certificate is
/// accepted in <see cref="BrokerCertificateValidator"/>.
/// </summary>
internal sealed class MqttNetConnection : IMqttConnection
{
    // A dead broker must not hold up the publisher loop for long: this bounds connect, publish
    // acknowledgements and the other round trips.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly MqttConfiguration _configuration;
    private readonly IMqttClient _client;
    private string? _certificateRefusal;

    public MqttNetConnection(MqttConfiguration configuration)
    {
        _configuration = configuration;
        _client = new MqttClientFactory().CreateMqttClient();
        _client.ApplicationMessageReceivedAsync += OnMessageReceived;
    }

    public bool IsConnected => _client.IsConnected;

    public event Action<string, string>? MessageReceived;

    public async Task ConnectAsync(MqttMessage will, CancellationToken cancellationToken)
    {
        var options = _configuration.Options;
        var host = _configuration.Host!;

        var builder = new MqttClientOptionsBuilder()
            .WithTcpServer(host, _configuration.Port)
            .WithClientId(_configuration.ClientId)
            .WithCleanSession()
            .WithTimeout(Timeout)
            .WithWillTopic(will.Topic)
            .WithWillPayload(will.Payload)
            .WithWillQualityOfServiceLevel((MqttQualityOfServiceLevel)will.Qos)
            .WithWillRetain(will.Retain);

        if (string.IsNullOrEmpty(options.Username) is false)
        {
            builder.WithCredentials(options.Username, options.Password);
        }

        if (options.UseTls)
        {
            var validator = _configuration.CertificateValidator!;
            builder.WithTlsOptions(tls => tls
                .UseTls()
                .WithTargetHost(host)
                .WithCertificateValidationHandler(args =>
                {
                    var verdict = validator.Validate(args.Certificate, args.Chain, args.SslPolicyErrors, host);
                    if (verdict.Accepted is false) _certificateRefusal = verdict.Reason;
                    return verdict.Accepted;
                }));
        }

        _certificateRefusal = null;
        try
        {
            var result = await _client.ConnectAsync(builder.Build(), cancellationToken);
            if (result.ResultCode != MqttClientConnectResultCode.Success)
            {
                throw new InvalidOperationException($"the broker refused the connection: {result.ResultCode}");
            }
        }
        catch (Exception ex) when (_certificateRefusal is { } reason && ex is not OperationCanceledException)
        {
            throw new InvalidOperationException($"the broker's certificate was refused: {reason}", ex);
        }
    }

    public async Task PublishAsync(MqttMessage message, CancellationToken cancellationToken)
    {
        var applicationMessage = new MqttApplicationMessageBuilder()
            .WithTopic(message.Topic)
            .WithPayload(message.Payload)
            .WithQualityOfServiceLevel((MqttQualityOfServiceLevel)message.Qos)
            .WithRetainFlag(message.Retain)
            .Build();

        var result = await _client.PublishAsync(applicationMessage, cancellationToken);
        if (result.IsSuccess is false)
        {
            throw new InvalidOperationException($"the broker refused the publish to {message.Topic}: {result.ReasonCode}");
        }
    }

    public Task SubscribeAsync(string topic, int qos, CancellationToken cancellationToken) =>
        _client.SubscribeAsync(topic, (MqttQualityOfServiceLevel)qos, cancellationToken);

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        if (_client.IsConnected is false) return;

        await _client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        _client.ApplicationMessageReceivedAsync -= OnMessageReceived;
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    private Task OnMessageReceived(MqttApplicationMessageReceivedEventArgs args)
    {
        var payload = Encoding.UTF8.GetString(args.ApplicationMessage.Payload);
        MessageReceived?.Invoke(args.ApplicationMessage.Topic, payload);
        return Task.CompletedTask;
    }
}

internal sealed class MqttNetConnectionFactory : IMqttConnectionFactory
{
    public IMqttConnection Create(MqttConfiguration configuration) => new MqttNetConnection(configuration);
}
