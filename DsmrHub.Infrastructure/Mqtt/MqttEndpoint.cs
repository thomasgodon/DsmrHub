using System.Net;
using DsmrHub.Infrastructure.Options;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>Plain rules about where the broker is, derived from the options alone.</summary>
internal static class MqttEndpoint
{
    public const int DefaultPort = 1883;
    public const int DefaultTlsPort = 8883;

    /// <summary>The configured port; when none is configured, the default that fits <c>UseTls</c>.</summary>
    public static int EffectivePort(MqttOptions options) =>
        options.Port ?? (options.UseTls ? DefaultTlsPort : DefaultPort);

    /// <summary>
    /// True when traffic to <paramref name="host"/> never leaves the hub's own machine: a loopback
    /// address, <c>localhost</c> or <c>host.docker.internal</c>. Decided from the text alone, without a
    /// DNS lookup. Any other name counts as another machine, also a compose service name: a name without
    /// a dot can just as well be a host on the LAN, so the plaintext warning errs on the loud side.
    /// </summary>
    public static bool IsOwnMachine(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;

        var name = host.Trim().TrimEnd('.');
        if (name.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals("host.docker.internal", StringComparison.OrdinalIgnoreCase)) return true;

        // Only a literal address counts; IPAddress.TryParse alone would also take forms such as "1".
        var literal = name.Trim('[', ']');
        var looksLikeAddress = literal.Contains(':') || literal.Count(c => c == '.') == 3;
        return looksLikeAddress && IPAddress.TryParse(literal, out var address) && IPAddress.IsLoopback(address);
    }

    /// <summary>True when a password would travel unencrypted to a host that is not the hub's own machine.</summary>
    public static bool SendsPasswordUnencrypted(MqttOptions options) =>
        options.UseTls is false
        && string.IsNullOrEmpty(options.Password) is false
        && IsOwnMachine(options.Host) is false;
}
