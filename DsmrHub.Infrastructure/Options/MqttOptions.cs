namespace DsmrHub.Infrastructure.Options;

/// <summary>
/// The MQTT output: a client of the user's own broker. The keys are part of the hub's public interface
/// (see the README, "MQTT and Home Assistant").
/// </summary>
public sealed class MqttOptions
{
    public const string DefaultTopicPrefix = "dsmrhub";
    public const string DefaultDiscoveryPrefix = "homeassistant";

    /// <summary>Switch for the whole MQTT output. On by default: MQTT is the hub's main output.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Broker host. Without it the hub logs one warning and runs without MQTT.</summary>
    public string? Host { get; set; }

    /// <summary>Broker port. Not set: 1883, or 8883 when <see cref="UseTls"/> is on.</summary>
    public int? Port { get; set; }

    public string? Username { get; set; }

    /// <summary>Never logged.</summary>
    public string? Password { get; set; }

    /// <summary>Encrypt the connection. The broker's certificate is always checked.</summary>
    public bool UseTls { get; set; }

    /// <summary>PEM file with a private CA to trust, for brokers with a private or self-signed certificate.</summary>
    public string? CaCertificatePath { get; set; }

    /// <summary>Last resort: encrypts, but no longer proves who the broker is.</summary>
    public bool AllowUntrustedCertificates { get; set; }

    /// <summary>Must be unique on the broker. Not set: the topic prefix.</summary>
    public string? ClientId { get; set; }

    /// <summary>First part of every topic and of the device id. Letters, digits, <c>_</c> and <c>-</c>.</summary>
    public string TopicPrefix { get; set; } = DefaultTopicPrefix;

    /// <summary>Publish Home Assistant discovery.</summary>
    public bool DiscoveryEnabled { get; set; } = true;

    /// <summary>Must match the discovery prefix of Home Assistant's MQTT integration.</summary>
    public string DiscoveryPrefix { get; set; } = DefaultDiscoveryPrefix;

    /// <summary>Never publish state more often than this.</summary>
    public TimeSpan MinPublishInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Publish state at least this often, also when nothing changed.</summary>
    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromMinutes(1);
}
