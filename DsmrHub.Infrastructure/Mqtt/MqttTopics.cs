namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>
/// Every topic name and the device id, derived from the topic prefix and the discovery prefix in one
/// place. These names are a public interface: renaming one is a breaking change.
/// </summary>
internal sealed class MqttTopics
{
    /// <summary>The device this hub publishes: the meter.</summary>
    public const string Device = "meter";

    public const string Online = "online";
    public const string Offline = "offline";

    public MqttTopics(string topicPrefix, string discoveryPrefix)
    {
        if (IsValidPrefix(topicPrefix) is false)
        {
            throw new ArgumentException($"Topic prefix '{topicPrefix}' is not valid: use letters, digits, '_' and '-'.", nameof(topicPrefix));
        }

        if (IsValidDiscoveryPrefix(discoveryPrefix) is false)
        {
            throw new ArgumentException($"Discovery prefix '{discoveryPrefix}' is not valid.", nameof(discoveryPrefix));
        }

        DeviceId = $"{topicPrefix}_{Device}";
        Status = $"{topicPrefix}/status";
        Availability = $"{topicPrefix}/{Device}/availability";
        State = $"{topicPrefix}/{Device}/state";
        History = $"{topicPrefix}/{Device}/history";
        Discovery = $"{discoveryPrefix}/device/{DeviceId}/config";
        DiscoveryStatus = $"{discoveryPrefix}/status";
    }

    /// <summary><c>&lt;TopicPrefix&gt;_meter</c>. No serial number, so replacing the meter keeps the entities.</summary>
    public string DeviceId { get; }

    /// <summary>The hub: <c>online</c> / <c>offline</c>; <c>offline</c> is also the last will.</summary>
    public string Status { get; }

    /// <summary>The meter: <c>online</c> while it delivers telegrams.</summary>
    public string Availability { get; }

    /// <summary>One flat JSON object with every value.</summary>
    public string State { get; }

    /// <summary>The meter's two lists: the long power-failure log and the monthly peak history.</summary>
    public string History { get; }

    /// <summary>Home Assistant device-based discovery for the meter.</summary>
    public string Discovery { get; }

    /// <summary>Home Assistant's birth message; the hub's only subscription.</summary>
    public string DiscoveryStatus { get; }

    /// <summary>
    /// The prefix becomes part of the device id and of the discovery topic, so only letters, digits,
    /// <c>_</c> and <c>-</c> are allowed.
    /// </summary>
    public static bool IsValidPrefix(string? prefix) =>
        string.IsNullOrEmpty(prefix) is false
        && prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    /// <summary>A topic path: no wildcards, no empty levels, no white space.</summary>
    public static bool IsValidDiscoveryPrefix(string? prefix) =>
        string.IsNullOrEmpty(prefix) is false
        && prefix.Any(c => c is '#' or '+' || char.IsWhiteSpace(c) || char.IsControl(c)) is false
        && prefix.Split('/').All(level => level.Length > 0);
}
