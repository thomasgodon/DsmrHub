using System.Reflection;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>The version the build stamped into the hub; what discovery reports as <c>o.sw</c>.</summary>
internal static class HubVersion
{
    public const string Unknown = "0.0.0-dev";

    public static string Current { get; } = Clean(
        typeof(HubVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>The informational version without the <c>+&lt;commit&gt;</c> suffix the SDK appends.</summary>
    internal static string Clean(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion)) return Unknown;

        var plus = informationalVersion.IndexOf('+');
        var version = (plus < 0 ? informationalVersion : informationalVersion[..plus]).Trim();
        return version.Length == 0 ? Unknown : version;
    }
}
