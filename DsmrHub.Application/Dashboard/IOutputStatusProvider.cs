namespace DsmrHub.Application.Dashboard;

/// <summary>
/// What the dashboard shows about an output. Never carries a user name, a password, a key or a device id.
/// </summary>
/// <param name="Name">The output, e.g. <c>mqtt</c>.</param>
/// <param name="State">One of the <see cref="OutputStates"/>.</param>
/// <param name="Enabled">The output is switched on in the configuration.</param>
/// <param name="Connected">The output has a working connection right now.</param>
/// <param name="Host">Where it connects or sends to, when configured.</param>
/// <param name="Port">The port it connects to, when configured and when there is one.</param>
/// <param name="LastPublish">When the output last published the meter's state, for an output that keeps track.</param>
/// <param name="Label">What a person calls the output, e.g. <c>MQTT</c>: the text on its pill.</param>
public sealed record OutputStatus(
    string Name,
    string State,
    bool Enabled,
    bool Connected,
    string? Host,
    int? Port,
    DateTimeOffset? LastPublish,
    string Label);

public static class OutputStates
{
    /// <summary>Switched off.</summary>
    public const string Disabled = "disabled";

    /// <summary>Switched on, but an option is missing or wrong, so it does not run.</summary>
    public const string NotConfigured = "not_configured";

    /// <summary>Switched on and trying to reach the other side, or waiting for the first value to send.</summary>
    public const string Connecting = "connecting";

    public const string Connected = "connected";

    /// <summary>Switched on, for an output that has no connection to be up or down (UDP).</summary>
    public const string On = "on";
}

/// <summary>
/// Port for an output that can tell the dashboard how it is doing. Asked on demand, not pushed with the
/// meter snapshots: those only go out when a telegram arrives, and an output's state must stay correct
/// while the meter is silent. Called from HTTP requests, so from any thread.
/// </summary>
public interface IOutputStatusProvider
{
    OutputStatus GetStatus();
}
