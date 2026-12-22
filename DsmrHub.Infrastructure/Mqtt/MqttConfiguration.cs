using DsmrHub.Infrastructure.Options;

namespace DsmrHub.Infrastructure.Mqtt;

internal enum MqttConfigurationState
{
    /// <summary><c>Enabled</c> is false.</summary>
    Disabled,

    /// <summary>Enabled, but an option is missing or wrong: the hub runs without MQTT.</summary>
    NotConfigured,

    /// <summary>Enabled and usable.</summary>
    Ready,
}

/// <summary>
/// The MQTT options after validation: either usable, or the one error that keeps the output off.
/// Deliberately not a record: a generated <c>ToString</c> would print the password.
/// </summary>
internal sealed class MqttConfiguration
{
    private MqttConfiguration(MqttOptions options)
    {
        Options = options;
    }

    public MqttOptions Options { get; }

    public MqttConfigurationState State { get; private init; }

    public bool IsReady => State == MqttConfigurationState.Ready;

    /// <summary>Why the output stays off; only set when <see cref="State"/> is <see cref="MqttConfigurationState.NotConfigured"/>.</summary>
    public string? Error { get; private init; }

    /// <summary>What the user should know at start-up. Never contains the password.</summary>
    public IReadOnlyList<string> Warnings { get; private init; } = [];

    public string? Host { get; private init; }

    public int Port { get; private init; }

    public string ClientId { get; private init; } = string.Empty;

    /// <summary>Only set when ready.</summary>
    public MqttTopics Topics { get; private init; } = null!;

    /// <summary>Only set when ready and <c>UseTls</c> is on.</summary>
    public BrokerCertificateValidator? CertificateValidator { get; private init; }

    public static MqttConfiguration From(MqttOptions options, bool usesSimulator = false)
    {
        var host = string.IsNullOrWhiteSpace(options.Host) ? null : options.Host.Trim();
        var port = MqttEndpoint.EffectivePort(options);

        if (options.Enabled is false)
        {
            return new MqttConfiguration(options) { State = MqttConfigurationState.Disabled, Host = host, Port = port };
        }

        MqttConfiguration Off(string error) =>
            new(options) { State = MqttConfigurationState.NotConfigured, Error = error, Host = host, Port = port };

        if (host is null)
        {
            return Off("MqttOptions:Host is not set");
        }

        if (port is < 1 or > 65535)
        {
            return Off($"MqttOptions:Port {port} is not a valid port");
        }

        if (MqttTopics.IsValidPrefix(options.TopicPrefix) is false)
        {
            return Off($"MqttOptions:TopicPrefix '{options.TopicPrefix}' is not valid: it must not be empty and may only contain letters, digits, '_' and '-'");
        }

        if (MqttTopics.IsValidDiscoveryPrefix(options.DiscoveryPrefix) is false)
        {
            return Off($"MqttOptions:DiscoveryPrefix '{options.DiscoveryPrefix}' is not valid");
        }

        BrokerCertificateValidator? validator = null;
        if (options.UseTls)
        {
            if (BrokerCertificateValidator.TryCreate(options, out var created, out var certificateError) is false)
            {
                return Off($"MqttOptions:{certificateError}");
            }

            validator = created;
        }

        var warnings = new List<string>();

        if (MqttEndpoint.SendsPasswordUnencrypted(options))
        {
            warnings.Add(
                $"The MQTT password is sent unencrypted to {host}, where anyone on the network can read it. " +
                "Run the broker on the same host as the hub, or set MqttOptions:UseTls to true.");
        }

        if (options.UseTls && options.AllowUntrustedCertificates)
        {
            warnings.Add(
                "MqttOptions:AllowUntrustedCertificates is on: the connection is encrypted, but the broker's identity is not verified." +
                (string.IsNullOrWhiteSpace(options.CaCertificatePath) ? string.Empty : " MqttOptions:CaCertificatePath is ignored."));
        }

        if (usesSimulator && options.TopicPrefix == MqttOptions.DefaultTopicPrefix)
        {
            warnings.Add(
                $"The simulator publishes made-up values under the default topic prefix '{MqttOptions.DefaultTopicPrefix}'. " +
                "On a broker that a real meter uses they end up in the real entities: give this instance its own MqttOptions:TopicPrefix and MqttOptions:ClientId.");
        }

        return new MqttConfiguration(options)
        {
            State = MqttConfigurationState.Ready,
            Warnings = warnings,
            Host = host,
            Port = port,
            ClientId = string.IsNullOrWhiteSpace(options.ClientId) ? options.TopicPrefix : options.ClientId.Trim(),
            Topics = new MqttTopics(options.TopicPrefix, options.DiscoveryPrefix),
            CertificateValidator = validator,
        };
    }
}
